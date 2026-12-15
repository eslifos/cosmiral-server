using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.CosmiralDj;

namespace Emby.Server.Implementations.CosmiralDj;

/// <summary>
/// The audio of a talk.
/// </summary>
/// <param name="Audio">The bytes.</param>
/// <param name="ContentType">The type (audio/mpeg, audio/wav).</param>
/// <param name="Voice">The voice that read it: natural, fallback or none.</param>
internal sealed record DjSpeech(byte[] Audio, string ContentType, string Voice);

/// <summary>
/// Reads the talks aloud: the natural voice (an OpenAI-style server on a computer with a GPU, which may be off), else
/// Piper next to the server.
/// </summary>
internal sealed class DjVoice
{
    /// <summary>
    /// Natural voice.
    /// </summary>
    public const string Natural = "natural";

    /// <summary>
    /// Piper.
    /// </summary>
    public const string Fallback = "fallback";

    /// <summary>
    /// No voice answered.
    /// </summary>
    public const string None = "none";

    // A computer that is off does not answer at all: asked again only after a while, so each talk does not wait for it
    private static readonly TimeSpan _downFor = TimeSpan.FromMinutes(2);

    // A talk between songs is ready long before its turn: a slow natural voice (a CPU) has time
    private static readonly TimeSpan _naturalLimit = TimeSpan.FromSeconds(120);

    private readonly IHttpClientFactory _httpClientFactory;
    private DateTime _naturalDownUntil = DateTime.MinValue;

    // How long the natural voice took per character the last time (null: not known yet)
    private double? _secondsPerChar;

    public DjVoice(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// Half a second of silence, for when no voice can read: the queue goes on.
    /// </summary>
    /// <returns>A WAV file.</returns>
    internal static byte[] Silence()
    {
        const int Rate = 16000;
        const int Samples = Rate / 2;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, true))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + (Samples * 2));
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(Rate);
            writer.Write(Rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(Samples * 2);
            writer.Write(new byte[Samples * 2]);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Reads a text with the best voice that answers.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="naturalBudget">How long the natural voice may take; null: its usual limit. The first talk of a radio
    /// is waited for, so it gets little; a slow natural voice is then skipped for it and Piper reads it.</param>
    /// <param name="fallbackGate">The turn of the work on this machine, taken only while Piper reads.</param>
    /// <returns>The audio; silence when no voice answered.</returns>
    public async Task<DjSpeech> SpeakAsync(CosmiralDjOptions options, string text, CancellationToken cancellationToken, TimeSpan? naturalBudget = null, SemaphoreSlim? fallbackGate = null)
    {
        var budget = naturalBudget ?? _naturalLimit;
        if (options.VoiceUrl.Length > 0 && DateTime.UtcNow >= _naturalDownUntil && !TooSlow(_secondsPerChar, text.Length, budget))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(budget);
            try
            {
                return await NaturalAsync(options, text, limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Only slow for this budget: it is there, the next talks still use it
                if (!limit.IsCancellationRequested || budget >= _naturalLimit)
                {
                    _naturalDownUntil = DateTime.UtcNow + _downFor;
                }
            }
        }

        if (options.FallbackUrl.Length > 0)
        {
            // Piper runs next to the server, like the model: one at a time
            if (fallbackGate is not null)
            {
                await fallbackGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return await FallbackAsync(options, text, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Nothing read it: silence
            }
            finally
            {
                fallbackGate?.Release();
            }
        }

        return new DjSpeech(Silence(), "audio/wav", None);
    }

    /// <summary>
    /// Whether the natural voice, at the speed it showed, would not read <paramref name="chars"/> characters in
    /// <paramref name="budget"/>.
    /// </summary>
    /// <param name="secondsPerChar">Its speed the last time; null when not known. With a short budget an unknown
    /// speed counts as slow: a request given up on keeps the voice busy and delays the next talks.</param>
    /// <param name="chars">The length of the text.</param>
    /// <param name="budget">The time it has.</param>
    /// <returns>True to skip it.</returns>
    internal static bool TooSlow(double? secondsPerChar, int chars, TimeSpan budget)
        => budget < _naturalLimit
            ? secondsPerChar is not { } known || known * chars > budget.TotalSeconds
            : secondsPerChar is { } speed && speed * chars > budget.TotalSeconds;

    /// <summary>
    /// The natural voice, asked directly (for the test of the panel, which says what failed).
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The audio.</returns>
    public async Task<DjSpeech> NaturalAsync(CosmiralDjOptions options, string text, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);
        var url = options.VoiceUrl.TrimEnd('/');

        // A computer that is off makes a request wait long: first a quick look whether it is there
        using (var quick = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            quick.CancelAfter(TimeSpan.FromSeconds(3));
            using var health = await client.GetAsync(url + "/health", quick.Token).ConfigureAwait(false);
            health.EnsureSuccessStatusCode();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_naturalLimit);
        var started = DateTime.UtcNow;
        var body = new SpeechRequest { Model = options.VoiceModel, Input = text, Voice = options.VoiceName };
        using var response = await client.PostAsJsonAsync(url + "/v1/audio/speech", body, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var audio = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        _naturalDownUntil = DateTime.MinValue;
        _secondsPerChar = (DateTime.UtcNow - started).TotalSeconds / Math.Max(1, text.Length);
        return new DjSpeech(audio, response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg", Natural);
    }

    /// <summary>
    /// Piper, asked directly.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The audio.</returns>
    public async Task<DjSpeech> FallbackAsync(CosmiralDjOptions options, string text, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(MediaBrowser.Common.Net.NamedClient.Default);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var body = new PiperRequest { Text = text, Voice = options.FallbackVoice };
        using var response = await client.PostAsJsonAsync(options.FallbackUrl.TrimEnd('/') + "/synthesize", body, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var audio = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        return new DjSpeech(audio, "audio/wav", Fallback);
    }

    private sealed class SpeechRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("input")]
        public string Input { get; set; } = string.Empty;

        [JsonPropertyName("voice")]
        public string Voice { get; set; } = string.Empty;

        [JsonPropertyName("response_format")]
        public string ResponseFormat { get; set; } = "mp3";
    }

    private sealed class PiperRequest
    {
        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;

        [JsonPropertyName("voice")]
        public string Voice { get; set; } = string.Empty;
    }
}
