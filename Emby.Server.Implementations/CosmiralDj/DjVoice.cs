using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.CosmiralDj;
using Microsoft.Extensions.Logging;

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
internal sealed class DjVoice : IDisposable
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

    // A talk is asked a song or more before its turn: a slow natural voice (a CPU, about 0.6 s a character) has time
    private static readonly TimeSpan _naturalLimit = TimeSpan.FromSeconds(240);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger? _logger;

    // The natural voice reads one talk at a time (it runs on a CPU): the talks of a radio are asked together, so they
    // wait their turn here, and the limit of each counts from its turn, not from when it was asked
    private readonly SemaphoreSlim _naturalTurn = new(1, 1);
    private DateTime _naturalDownUntil = DateTime.MinValue;

    public DjVoice(IHttpClientFactory httpClientFactory, ILogger? logger = null)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Dispose() => _naturalTurn.Dispose();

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
    /// Whether the natural voice reads the talks: it is set and did not just fail. Then every talk waits for it (the
    /// voices are not mixed), and the radio starts with a song while the first talk is read.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <returns>True when the natural voice is on.</returns>
    public bool NaturalOn(CosmiralDjOptions options) => options.VoiceUrl.Length > 0 && DateTime.UtcNow >= _naturalDownUntil;

    /// <summary>
    /// Reads a text with the natural voice when it is on; Piper reads it when it is not, or when it fails.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="fallbackGate">The turn of the work on this machine, taken only while Piper reads.</param>
    /// <returns>The audio; silence when no voice answered.</returns>
    public async Task<DjSpeech> SpeakAsync(CosmiralDjOptions options, string text, CancellationToken cancellationToken, SemaphoreSlim? fallbackGate = null)
    {
        if (NaturalOn(options))
        {
            try
            {
                return await NaturalAsync(options, text, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                _naturalDownUntil = DateTime.UtcNow + _downFor;
                _logger?.LogWarning(
                    "DJ: the natural voice did not answer ({Reason}), Piper reads for the next {Minutes} minutes",
                    ex is HttpRequestException { StatusCode: { } status } ? ((int)status).ToString(CultureInfo.InvariantCulture) : ex.GetType().Name,
                    _downFor.TotalMinutes);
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

        await _naturalTurn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_naturalLimit);
            var body = new SpeechRequest { Model = options.VoiceModel, Input = text, Voice = options.VoiceName };
            using var response = await client.PostAsJsonAsync(url + "/v1/audio/speech", body, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var audio = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            _naturalDownUntil = DateTime.MinValue;
            return new DjSpeech(audio, response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg", Natural);
        }
        finally
        {
            _naturalTurn.Release();
        }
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
