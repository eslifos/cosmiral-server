using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.CosmiralAssistant;

namespace Emby.Server.Implementations.CosmiralDj;

/// <summary>
/// What the DJ knows of a song: only real data, so the model has nothing to invent from.
/// </summary>
/// <param name="Title">The title.</param>
/// <param name="Artist">The artist, if known.</param>
/// <param name="Album">The album.</param>
/// <param name="Year">The year.</param>
/// <param name="Reason">Why it plays for this listener ("one of your favorites"), if any.</param>
internal sealed record DjSong(string Title, string? Artist, string? Album, int? Year, string? Reason)
{
    /// <summary>
    /// Gets how the DJ names it: "Café Tacvba, Eres", or the title alone when the artist is not known.
    /// </summary>
    public string Spoken => Artist is null ? Title : $"{Artist}, {Title}";

    /// <summary>
    /// Gets how the facts name it: "Eres, de Café Tacvba", or the title alone.
    /// </summary>
    public string Written => Artist is null ? Title : $"{Title}, de {Artist}";
}

/// <summary>
/// The moment the DJ talks about.
/// </summary>
/// <param name="Intro">Whether the radio starts.</param>
/// <param name="Listener">The name of the listener.</param>
/// <param name="RadioTitle">The name of the radio.</param>
/// <param name="Personality">The personality of the radio.</param>
/// <param name="Previous">The song that just played.</param>
/// <param name="Next">The songs that come, in order.</param>
/// <param name="Now">The local time.</param>
internal sealed record DjMoment(bool Intro, string Listener, string? RadioTitle, string? Personality, DjSong? Previous, IReadOnlyList<DjSong> Next, DateTime Now);

/// <summary>
/// Writes what the DJ says: a small local model (Ollama) or Gemini with real data of the songs, and fixed sentences
/// when it is not there or writes something unusable.
/// </summary>
internal sealed partial class DjWriter
{
    /// <summary>
    /// What goes in the address of the model to write with Gemini (with the key of the assistant) instead of Ollama.
    /// </summary>
    internal const string Gemini = "gemini";

    private const int MaxLength = 240;

    private const string Instructions = """
        Eres el DJ de Cosmiral, una radio personal. Hablas en español de México, cálido y con energía, como locutor de radio.
        Escribe SOLO lo que dirás al aire: una o dos frases cortas, menos de 35 palabras en total.
        Usa únicamente los datos de la ficha: no inventes recuerdos, sentimientos, historias ni datos del artista.
        Nombra la canción y el artista que siguen. Sin emojis, sin comillas, sin asteriscos.

        Ejemplos:
        Ficha: Momento: inicio de la radio Lo de siempre | Hora: noche | Oyente: Ana | Sigue: Ojalá, de Silvio Rodríguez (es de tus favoritas)
        DJ: Buenas noches, Ana. Esto es Lo de siempre, y arrancamos con una de tus favoritas: Silvio Rodríguez, Ojalá.
        Ficha: Momento: entre canciones | Acaba de sonar: Lamento boliviano, de Enanitos Verdes | Sigue: Rayando el sol, de Maná, 1990 (hace un año que no la pones)
        DJ: Eso fue Enanitos Verdes. Hace un año que no suena por aquí, así que va de regreso: Maná, Rayando el sol.
        Ficha: Momento: entre canciones | Sigue: Starman, de David Bowie, 1972 (todavía no la escuchas) | Después: Heroes, de David Bowie
        DJ: Algo que todavía no has escuchado: David Bowie, Starman, del setenta y dos. Y después, más Bowie.
        """;

    private static readonly JsonSerializerOptions _json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly Func<string> _geminiKey;

    public DjWriter(IHttpClientFactory httpClientFactory, Func<string> geminiKey)
    {
        _httpClientFactory = httpClientFactory;
        _geminiKey = geminiKey;
    }

    /// <summary>
    /// Whether the address of the model means Gemini.
    /// </summary>
    /// <param name="url">The address of the model.</param>
    /// <returns>Whether it is Gemini.</returns>
    internal static bool IsGemini(string url) => string.Equals(url.Trim(), Gemini, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Gemini model to ask: the one written, or the assistant's default when it is not a Gemini name (the Ollama
    /// model left from before).
    /// </summary>
    /// <param name="model">The model written in the settings.</param>
    /// <returns>The model.</returns>
    internal static string GeminiModel(string model)
        => model.Trim().StartsWith(Gemini, StringComparison.OrdinalIgnoreCase) ? model.Trim() : CosmiralAssistantOptions.DefaultGeminiModel;

    /// <summary>
    /// The facts of a moment, one line, as the model reads them.
    /// </summary>
    /// <param name="moment">The moment.</param>
    /// <returns>The line.</returns>
    internal static string Facts(DjMoment moment)
    {
        var parts = new List<string>();
        if (moment.Intro)
        {
            parts.Add(string.IsNullOrWhiteSpace(moment.RadioTitle) ? "Momento: inicio de la radio" : $"Momento: inicio de la radio {moment.RadioTitle}");
            parts.Add($"Hora: {PartOfDay(moment.Now)}");
            parts.Add($"Oyente: {moment.Listener}");
            if (PersonalityText(moment.Personality) is { } style)
            {
                parts.Add($"Estilo: {style}");
            }

            // With the natural voice the radio opens with a song, and the DJ greets after it
            if (moment.Previous is { } opened)
            {
                parts.Add($"La radio abrió con: {opened.Written}");
            }
        }
        else
        {
            parts.Add("Momento: entre canciones");
            if (moment.Previous is { } previous)
            {
                parts.Add($"Acaba de sonar: {previous.Written}");
            }
        }

        if (moment.Next.Count > 0)
        {
            parts.Add($"Sigue: {Song(moment.Next[0])}");
        }

        if (moment.Next.Count > 1)
        {
            parts.Add($"Después: {moment.Next[1].Written}");
        }

        return string.Join(" | ", parts);
    }

    /// <summary>
    /// What the model wrote, made fit to be read aloud; null when it is not usable.
    /// </summary>
    /// <param name="text">What the model wrote.</param>
    /// <returns>The text, or null.</returns>
    internal static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = ThinkRegex().Replace(text, string.Empty);
        // Only the first paragraph: a model that goes on writes another "Ficha:" or explains itself
        text = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        text = DjPrefixRegex().Replace(text, string.Empty);
        text = SymbolsRegex().Replace(text, string.Empty);
        text = SpacesRegex().Replace(text, " ").Trim();

        if (text.Length < 12 || text.Contains("Ficha", StringComparison.OrdinalIgnoreCase) || text.Contains("Momento:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (text.Length > MaxLength)
        {
            // Up to the last whole sentence that fits; a cut sentence is not read
            var cut = text[..MaxLength];
            var end = cut.LastIndexOfAny(['.', '!', '?']);
            if (end < 20)
            {
                return null;
            }

            text = cut[..(end + 1)];
        }

        return text;
    }

    /// <summary>
    /// A fixed sentence for the moment, for when the model is not there.
    /// </summary>
    /// <param name="moment">The moment.</param>
    /// <param name="random">The random numbers.</param>
    /// <returns>The sentence.</returns>
    internal static string Fixed(DjMoment moment, Random random)
    {
        var next = moment.Next.Count > 0 ? moment.Next[0] : null;
        var song = next?.Spoken ?? string.Empty;
        if (moment.Intro)
        {
            var radio = string.IsNullOrWhiteSpace(moment.RadioTitle) ? "tu radio" : moment.RadioTitle;
            var hello = $"{Greeting(moment.Now)}, {moment.Listener}. Soy tu DJ de Cosmiral y esto es {radio}.";
            if (moment.Previous is { } opened)
            {
                var first = $"{hello} Abrimos con {opened.Artist ?? opened.Title}";
                return next is null ? $"{first}." : $"{first}, y ahora va {song}.";
            }

            return next is null ? hello : $"{hello} Arrancamos con {song}.";
        }

        if (next is null)
        {
            return "Seguimos con más música.";
        }

        if (next.Reason is { } reason)
        {
            return $"{char.ToUpper(reason[0], CultureInfo.InvariantCulture)}{reason[1..]}: {song}.";
        }

        string[] options =
        [
            $"Seguimos con {song}.",
            $"Ahora va {song}.",
            $"No le bajamos: {song}.",
            $"Lo que sigue es {song}."
        ];
        var text = options[random.Next(options.Length)];
        return moment.Previous is { } previous && random.Next(2) == 0 ? $"Eso fue {previous.Artist ?? previous.Title}. {text}" : text;
    }

    /// <summary>
    /// Loads the model in Ollama without asking anything (it unloads after a few idle minutes), so the next talk does
    /// not wait for it. Errors are ignored: the talk itself says what failed.
    /// </summary>
    /// <param name="url">The address of Ollama.</param>
    /// <param name="model">The model.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task WakeAsync(string url, string model, CancellationToken cancellationToken)
    {
        // Gemini is always awake
        if (IsGemini(url))
        {
            return;
        }

        try
        {
            var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var response = await client.PostAsJsonAsync(url.TrimEnd('/') + "/api/generate", new WakeRequest { Model = model }, _json, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // Off or slow: the talk will use a fixed sentence if it still does not answer
        }
    }

    /// <summary>
    /// Asks the model what to say.
    /// </summary>
    /// <param name="url">The address of Ollama.</param>
    /// <param name="model">The model.</param>
    /// <param name="moment">The moment.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The text, or null when the model wrote nothing usable.</returns>
    /// <exception cref="HttpRequestException">Ollama or Gemini did not answer.</exception>
    public async Task<string?> WriteAsync(string url, string model, DjMoment moment, CancellationToken cancellationToken)
    {
        if (IsGemini(url))
        {
            return await WriteWithGeminiAsync(model, moment, cancellationToken).ConfigureAwait(false);
        }

        var body = new OllamaRequest
        {
            Model = model,
            System = Instructions,
            Prompt = $"Ficha: {Facts(moment)}\nDJ:",
            Think = false,
            Options = new OllamaOptions { Temperature = 0.7, NumPredict = 90, Stop = ["\nFicha", "\n\n"] }
        };

        var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // The model may have to be loaded first (a few seconds on the CPU of a NAS)
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var endpoint = url.TrimEnd('/') + "/api/generate";
        using var response = await client.PostAsJsonAsync(endpoint, body, _json, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            // Models that do not think reject the "think" field: asked again without it
            body.Think = null;
            using var again = await client.PostAsJsonAsync(endpoint, body, _json, timeout.Token).ConfigureAwait(false);
            again.EnsureSuccessStatusCode();
            return Clean((await again.Content.ReadFromJsonAsync<OllamaResponse>(timeout.Token).ConfigureAwait(false))?.Response);
        }

        response.EnsureSuccessStatusCode();
        return Clean((await response.Content.ReadFromJsonAsync<OllamaResponse>(timeout.Token).ConfigureAwait(false))?.Response);
    }

    private async Task<string?> WriteWithGeminiAsync(string model, DjMoment moment, CancellationToken cancellationToken)
    {
        var key = _geminiKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            // Read as "401" in the log and in the test of the settings: the assistant has no Gemini key
            throw new HttpRequestException("No Gemini key in the assistant settings", null, HttpStatusCode.Unauthorized);
        }

        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = Instructions }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = $"Ficha: {Facts(moment)}\nDJ:" })
            }),
            // Room for models that think before answering; Clean keeps only the first paragraph
            ["generationConfig"] = new JsonObject
            {
                ["temperature"] = 0.7,
                ["maxOutputTokens"] = 1024,
                ["stopSequences"] = new JsonArray("\nFicha")
            }
        };

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(GeminiModel(model))}:generateContent";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);
        string json;
        for (var attempt = 1; ; attempt++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            message.Headers.Add("x-goog-api-key", key.Trim());
            using var response = await client.SendAsync(message, timeout.Token).ConfigureAwait(false);
            // "High demand" (503) comes and goes in seconds: two more tries before the fixed sentence
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable && attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5 * attempt), timeout.Token).ConfigureAwait(false);
                continue;
            }

            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            break;
        }

        var parts = JsonNode.Parse(json)?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
        if (parts is null)
        {
            return null;
        }

        var text = new StringBuilder();
        foreach (var part in parts)
        {
            if (part?["text"] is { } written && part["thought"]?.GetValue<bool>() != true)
            {
                text.Append(written.GetValue<string>());
            }
        }

        return Clean(text.ToString());
    }

    private static string Song(DjSong song)
    {
        var text = new StringBuilder();
        text.Append(song.Written);
        if (song.Year is { } year)
        {
            text.Append(CultureInfo.InvariantCulture, $", {year}");
        }

        if (song.Reason is { } reason)
        {
            text.Append(CultureInfo.InvariantCulture, $" ({reason})");
        }

        return text.ToString();
    }

    private static string PartOfDay(DateTime now) => now.Hour switch
    {
        < 6 => "madrugada",
        < 12 => "mañana",
        < 19 => "tarde",
        _ => "noche"
    };

    private static string Greeting(DateTime now) => now.Hour switch
    {
        >= 6 and < 12 => "Buenos días",
        >= 12 and < 19 => "Buenas tardes",
        _ => "Buenas noches"
    };

    private static string? PersonalityText(string? personality) => personality switch
    {
        "faithful" => "lo que más le gusta al oyente",
        "explorer" => "descubrimientos que no ha escuchado",
        "energy" => "música con mucha energía",
        "decades" => "un viaje por décadas",
        "calm" => "música tranquila",
        _ => null
    };

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline)]
    private static partial Regex ThinkRegex();

    [GeneratedRegex(@"^\s*(DJ|Locutor)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex DjPrefixRegex();

    // Quotes, asterisks, hashes and emojis: read aloud they are noise
    [GeneratedRegex(@"[""“”«»*#_~`]|\p{Cs}|[☀-➿]|[️]")]
    private static partial Regex SymbolsRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();

    private sealed class WakeRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;
    }

    private sealed class OllamaRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("system")]
        public string System { get; set; } = string.Empty;

        [JsonPropertyName("prompt")]
        public string Prompt { get; set; } = string.Empty;

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }

        [JsonPropertyName("think")]
        public bool? Think { get; set; }

        [JsonPropertyName("options")]
        public OllamaOptions Options { get; set; } = new();
    }

    private sealed class OllamaOptions
    {
        [JsonPropertyName("temperature")]
        public double Temperature { get; set; }

        [JsonPropertyName("num_predict")]
        public int NumPredict { get; set; }

        [JsonPropertyName("stop")]
        public string[] Stop { get; set; } = [];
    }

    private sealed class OllamaResponse
    {
        [JsonPropertyName("response")]
        public string? Response { get; set; }
    }
}
