using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.CosmiralAssistant;
using MediaBrowser.Model.CosmiralDj;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralDj;

/// <summary>
/// Sets the DJ up without typing addresses: looks for Ollama, a natural voice and Piper where they usually are (this
/// machine, Docker next to it), suggests the settings, and downloads into Ollama the model it lacks.
/// </summary>
internal sealed class DjSetup
{
    /// <summary>
    /// The models of Ollama that write well in Spanish and run on a computer without a video card, the best first.
    /// </summary>
    internal static readonly string[] GoodModels = ["qwen3:1.7b", "qwen3:4b", "qwen2.5:3b", "llama3.2:3b", "gemma3:4b", "qwen3:0.6b"];

    // Where each one usually is: this machine, the computer that runs Docker, and the names of their containers
    private static readonly string[] _hosts = ["127.0.0.1", "host.docker.internal", "172.17.0.1"];
    private static readonly (string Host, int Port)[] _ollama = Places([11434], "ollama");
    private static readonly (string Host, int Port)[] _voices = Places([8880, 8881, 4123, 8000, 5002], "chatterbox", "kokoro", "tts");
    private static readonly (string Host, int Port)[] _pipers = Places([5051, 5000, 10200], "piper");
    private static readonly TimeSpan _look = TimeSpan.FromSeconds(2);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private CosmiralDjDownload? _download;

    public DjSetup(IHttpClientFactory httpClientFactory, ILogger logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Gets how the download of a model goes (null when none was asked for since the server started).
    /// </summary>
    public CosmiralDjDownload? Download
    {
        get
        {
            lock (_lock)
            {
                return _download is null ? null : Copy(_download);
            }
        }
    }

    /// <summary>
    /// The settings with what was found. The writer: an Ollama with a good model, else Gemini when the assistant has
    /// its key, else the Ollama found (its model to be downloaded). The natural voice found, when none is set or the
    /// one set does not answer. Piper: the one that comes with Cosmiral, else the one found.
    /// </summary>
    /// <param name="current">The settings saved.</param>
    /// <param name="found">What was found.</param>
    /// <param name="currentVoiceAnswers">Whether the natural voice set answers.</param>
    /// <returns>The settings suggested.</returns>
    internal static CosmiralDjOptions Suggest(CosmiralDjOptions current, CosmiralDjSetup found, bool currentVoiceAnswers)
    {
        var suggested = new CosmiralDjOptions
        {
            EnabledUserIds = current.EnabledUserIds,
            SongsPerTalk = current.SongsPerTalk,
            LlmUrl = current.LlmUrl,
            LlmModel = current.LlmModel,
            VoiceUrl = current.VoiceUrl,
            VoiceModel = current.VoiceModel,
            VoiceName = current.VoiceName,
            FallbackUrl = current.FallbackUrl,
            FallbackVoice = current.FallbackVoice
        };

        // The model saved stays when that Ollama has it
        var model = found.OllamaModels.Contains(current.LlmModel, StringComparer.OrdinalIgnoreCase) ? current.LlmModel : BestModel(found.OllamaModels);
        if (found.OllamaUrl is not null && model is not null)
        {
            suggested.LlmUrl = found.OllamaUrl;
            suggested.LlmModel = model;
        }
        else if (found.GeminiReady)
        {
            suggested.LlmUrl = DjWriter.Gemini;
            suggested.LlmModel = CosmiralAssistantOptions.DefaultGeminiModel;
        }
        else if (found.OllamaUrl is not null)
        {
            suggested.LlmUrl = found.OllamaUrl;
            suggested.LlmModel = found.ModelToDownload ?? CosmiralDjOptions.DefaultLlmModel;
        }
        else if (!DjWriter.IsGemini(current.LlmUrl))
        {
            // Nothing writes: the fixed sentences, without waiting each time for an Ollama that is not there
            suggested.LlmUrl = string.Empty;
        }

        if (found.VoiceUrl is not null && (current.VoiceUrl.Length == 0 || !currentVoiceAnswers))
        {
            suggested.VoiceUrl = found.VoiceUrl;
            suggested.VoiceName = found.Voices.Length == 0 || found.Voices.Contains(current.VoiceName, StringComparer.OrdinalIgnoreCase)
                ? current.VoiceName
                : SpanishFirst(found.Voices);
        }
        else if (current.VoiceUrl.Length > 0 && !currentVoiceAnswers && found.VoiceUrl is null)
        {
            // A natural voice that is not there: each talk would wait for it
            suggested.VoiceUrl = string.Empty;
        }

        if (found.PiperBundled)
        {
            suggested.FallbackUrl = found.PiperUrl ?? string.Empty;
        }
        else if (found.PiperUrl is not null)
        {
            suggested.FallbackUrl = found.PiperUrl;
        }

        return suggested;
    }

    /// <summary>
    /// The best model of those Ollama has to write the DJ: one of <see cref="GoodModels"/>, else none.
    /// </summary>
    /// <param name="models">The models of Ollama.</param>
    /// <returns>The model, or null.</returns>
    internal static string? BestModel(IReadOnlyCollection<string> models)
        => GoodModels.FirstOrDefault(good => models.Contains(good, StringComparer.OrdinalIgnoreCase))
            ?? models.FirstOrDefault(m => m.StartsWith("qwen3", StringComparison.OrdinalIgnoreCase) && !m.Contains("embed", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Looks for everything the DJ uses.
    /// </summary>
    /// <param name="current">The settings saved.</param>
    /// <param name="geminiReady">Whether the assistant has a Gemini key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was found, with the settings suggested.</returns>
    public async Task<CosmiralDjSetup> DetectAsync(CosmiralDjOptions current, bool geminiReady, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);

        // The addresses saved first: when they answer, they stay
        var ollama = FirstAsync(Candidates(current.LlmUrl, _ollama), u => OllamaModelsAsync(client, u, cancellationToken));
        var voice = FirstAsync(Candidates(current.VoiceUrl, _voices), u => VoicesAsync(client, u, cancellationToken));
        var piper = FirstAsync(Candidates(current.FallbackUrl, _pipers), u => PiperAsync(client, u, cancellationToken));
        var currentVoice = current.VoiceUrl.Length > 0 ? VoicesAsync(client, current.VoiceUrl.TrimEnd('/'), cancellationToken) : Task.FromResult<string[]?>(null);
        await Task.WhenAll(ollama, voice, piper, currentVoice).ConfigureAwait(false);
        var ollamaFound = await ollama.ConfigureAwait(false);
        var voiceFound = await voice.ConfigureAwait(false);
        var piperFound = await piper.ConfigureAwait(false);
        var currentAnswers = await currentVoice.ConfigureAwait(false) is not null;

        var found = new CosmiralDjSetup
        {
            OllamaUrl = ollamaFound?.Url,
            OllamaModels = ollamaFound?.Value ?? [],
            GeminiReady = geminiReady,
            VoiceUrl = voiceFound?.Url,
            Voices = voiceFound?.Value ?? [],
            PiperUrl = piperFound?.Url,
            PiperBundled = DjVoice.HasBundledPiper(current)
        };
        if (found.OllamaUrl is not null && BestModel(found.OllamaModels) is null && !found.OllamaModels.Contains(current.LlmModel, StringComparer.OrdinalIgnoreCase))
        {
            found.ModelToDownload = CosmiralDjOptions.DefaultLlmModel;
        }

        found.Suggested = Suggest(current, found, currentAnswers);
        _logger.LogInformation(
            "DJ setup: Ollama {Ollama} ({Models} models), Gemini {Gemini}, natural voice {Voice}, Piper {Piper}, bundled Piper {Bundled}",
            found.OllamaUrl ?? "-",
            found.OllamaModels.Length,
            geminiReady,
            found.VoiceUrl ?? "-",
            found.PiperUrl ?? "-",
            found.PiperBundled);
        return found;
    }

    /// <summary>
    /// Starts downloading a model into Ollama (one at a time); <see cref="Download"/> says how it goes.
    /// </summary>
    /// <param name="request">The Ollama and the model.</param>
    /// <param name="stopping">Cancelled when the server closes.</param>
    /// <returns>How it goes now.</returns>
    public CosmiralDjDownload StartDownload(CosmiralDjDownloadRequest request, CancellationToken stopping)
    {
        lock (_lock)
        {
            if (_download is { Running: true })
            {
                return _download;
            }

            _download = new CosmiralDjDownload { Model = request.Model.Trim(), Running = true, Started = DateTime.UtcNow };
        }

        var url = request.OllamaUrl.Trim().TrimEnd('/');
        _ = Task.Run(() => PullAsync(url, request.Model.Trim(), stopping), CancellationToken.None);
        return Download!;
    }

    private static CosmiralDjDownload Copy(CosmiralDjDownload d) => new()
    {
        Model = d.Model,
        Running = d.Running,
        Done = d.Done,
        Error = d.Error,
        Completed = d.Completed,
        Total = d.Total,
        Started = d.Started
    };

    private static (string Host, int Port)[] Places(int[] ports, params string[] names)
        => [.. _hosts.SelectMany(h => ports.Select(p => (h, p))), .. names.Select(n => (n, ports[0]))];

    private static IEnumerable<string> Candidates(string saved, (string Host, int Port)[] places)
    {
        var first = saved.Trim().TrimEnd('/');
        if (first.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            yield return first;
        }

        foreach (var (host, port) in places)
        {
            var url = $"http://{host}:{port}";
            if (!string.Equals(url, first, StringComparison.OrdinalIgnoreCase))
            {
                yield return url;
            }
        }
    }

    private static string SpanishFirst(string[] voices)
        => voices.FirstOrDefault(v => v.StartsWith("mx", StringComparison.OrdinalIgnoreCase) || v.StartsWith("es", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith("ef_", StringComparison.OrdinalIgnoreCase) || v.StartsWith("em_", StringComparison.OrdinalIgnoreCase))
            ?? voices[0];

    /// <summary>
    /// Asks every address at once and keeps the first in the list that answers (the saved one wins).
    /// </summary>
    private static async Task<(string Url, T Value)?> FirstAsync<T>(IEnumerable<string> urls, Func<string, Task<T?>> ask)
        where T : class
    {
        var list = urls.ToList();
        var answers = await Task.WhenAll(list.Select(async u =>
        {
            try
            {
                return await ask(u).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException or InvalidOperationException)
            {
                return null;
            }
        })).ConfigureAwait(false);
        for (var i = 0; i < list.Count; i++)
        {
            if (answers[i] is { } value)
            {
                return (list[i], value);
            }
        }

        return null;
    }

    private static async Task<string[]?> OllamaModelsAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        using var look = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        look.CancelAfter(_look);
        var tags = await client.GetFromJsonAsync<OllamaTags>(url + "/api/tags", look.Token).ConfigureAwait(false);
        return tags?.Models is { } models ? models.Select(m => m.Name).Where(n => n.Length > 0).ToArray() : null;
    }

    private static async Task<string[]?> VoicesAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        using var look = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        look.CancelAfter(_look);
        using var health = await client.GetAsync(url + "/health", look.Token).ConfigureAwait(false);
        if (!health.IsSuccessStatusCode)
        {
            return null;
        }

        // An OpenAI-style voice: it has /v1/audio/speech (a GET there says 405, or 404 when it does not have it)
        using var speech = await client.GetAsync(url + "/v1/audio/speech", look.Token).ConfigureAwait(false);
        if (speech.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        // Its speakers, when it says them (Chatterbox in /health, Kokoro in /v1/audio/voices)
        var voices = new List<string>();
        try
        {
            using var said = JsonDocument.Parse(await health.Content.ReadAsStringAsync(look.Token).ConfigureAwait(false));
            voices.AddRange(Names(said.RootElement, "voices"));
            if (voices.Count == 0)
            {
                using var list = await client.GetAsync(url + "/v1/audio/voices", look.Token).ConfigureAwait(false);
                if (list.IsSuccessStatusCode)
                {
                    using var listed = JsonDocument.Parse(await list.Content.ReadAsStringAsync(look.Token).ConfigureAwait(false));
                    voices.AddRange(Names(listed.RootElement, "voices"));
                }
            }
        }
        catch (JsonException)
        {
            // It does not say them
        }

        return [.. voices.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static IEnumerable<string> Names(JsonElement root, string property)
    {
        var list = root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var inside) ? inside : root;
        if (list.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in list.EnumerateArray())
        {
            var name = item.ValueKind == JsonValueKind.String ? item.GetString()
                : item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n) ? n.GetString()
                : item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id) ? id.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                yield return name;
            }
        }
    }

    private static async Task<string[]?> PiperAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        using var look = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        look.CancelAfter(_look);
        using var response = await client.GetAsync(url + "/voices", look.Token).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? [] : null;
    }

    private async Task PullAsync(string url, string model, CancellationToken stopping)
    {
        try
        {
            var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);
            using var request = new HttpRequestMessage(HttpMethod.Post, url + "/api/pull") { Content = JsonContent.Create(new PullRequest { Model = model }) };
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stopping).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(stopping).ConfigureAwait(false));

            // One line of JSON for each step: the bytes of the layer being downloaded, then "success"
            while (await reader.ReadLineAsync(stopping).ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                var step = JsonSerializer.Deserialize<PullStep>(line);
                if (step?.Error is { Length: > 0 } error)
                {
                    throw new HttpRequestException(error);
                }

                lock (_lock)
                {
                    if (step?.Total > 0)
                    {
                        _download!.Total = step.Total;
                        _download.Completed = step.Completed;
                    }

                    if (step?.Status == "success")
                    {
                        _download!.Done = true;
                    }
                }
            }

            lock (_lock)
            {
                _download!.Running = false;
                _download.Error = _download.Done ? null : "Incomplete";
            }

            _logger.LogInformation("DJ setup: Ollama downloaded {Model}", model);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            lock (_lock)
            {
                _download!.Running = false;
                _download.Error = ex.Message;
            }

            _logger.LogWarning("DJ setup: Ollama could not download {Model}: {Reason}", model, ex.Message);
        }
    }

    private sealed class OllamaTags
    {
        [JsonPropertyName("models")]
        public List<OllamaModel>? Models { get; set; }
    }

    private sealed class OllamaModel
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    private sealed class PullRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("stream")]
        public bool Stream { get; set; } = true;
    }

    private sealed class PullStep
    {
        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("total")]
        public long Total { get; set; }

        [JsonPropertyName("completed")]
        public long Completed { get; set; }
    }
}
