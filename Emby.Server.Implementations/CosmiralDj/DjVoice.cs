using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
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

    // One try: the longest talk (1000 steps at 9 a second) fits; an answer lost on the way leaves time for a second one
    private static readonly TimeSpan _attemptLimit = TimeSpan.FromSeconds(120);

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

        var bundled = BundledPiper();
        if (options.FallbackUrl.Length > 0 || bundled is not null)
        {
            // Piper runs next to the server, like the model: one at a time
            if (fallbackGate is not null)
            {
                await fallbackGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                if (options.FallbackUrl.Length > 0)
                {
                    try
                    {
                        return await FallbackAsync(options, text, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (Failed(ex, cancellationToken) && bundled is not null)
                    {
                        // The Piper of that address is off: the one that comes with Cosmiral reads
                    }
                }

                if (bundled is not null)
                {
                    return await BundledAsync(bundled.Value, options, text, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (Failed(ex, cancellationToken))
            {
                // Nothing read it: silence
                _logger?.LogWarning("DJ: Piper could not read a talk ({Reason})", ex.Message);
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

        // The limits are ours: the 100 seconds of the client would cut a slow talk first
        client.Timeout = Timeout.InfiniteTimeSpan;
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
            for (var attempt = 1; ; attempt++)
            {
                using var once = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                once.CancelAfter(_attemptLimit);
                try
                {
                    using var response = await client.PostAsJsonAsync(url + "/v1/audio/speech", body, once.Token).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    var audio = await response.Content.ReadAsByteArrayAsync(once.Token).ConfigureAwait(false);
                    _naturalDownUntil = DateTime.MinValue;
                    return new DjSpeech(audio, response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg", Natural);
                }
                catch (Exception ex) when (attempt == 1 && !timeout.IsCancellationRequested && Retry(ex))
                {
                    // The voice answered the look, so it is on: an answer lost on the way is asked once more
                    _logger?.LogInformation("DJ: the natural voice did not answer a talk ({Reason}), asked again", ex.GetType().Name);
                }
            }
        }
        finally
        {
            _naturalTurn.Release();
        }
    }

    /// <summary>
    /// Whether a talk the natural voice did not answer is asked again: lost on the way or a failure of the server, not
    /// a request it refused.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <returns>True to ask again.</returns>
    internal static bool Retry(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } => (int)status >= 500,
        HttpRequestException or OperationCanceledException or IOException => true,
        _ => false
    };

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

    /// <summary>
    /// Whether a voice failed by itself (did not answer, took too long, could not run), not because it was cancelled.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <param name="cancellationToken">The cancellation token of the request.</param>
    /// <returns>True when it failed by itself.</returns>
    internal static bool Failed(Exception ex, CancellationToken cancellationToken)
        => !cancellationToken.IsCancellationRequested
            && ex is HttpRequestException or OperationCanceledException or IOException or Win32Exception or InvalidOperationException;

    /// <summary>
    /// The Piper that comes with Cosmiral: its program in tools/piper next to the server (or where COSMIRAL_PIPER_DIR
    /// says) and its voices in tools/piper/voces. Null when it is not there (a server built by hand).
    /// </summary>
    /// <returns>The program and the folder of the voices.</returns>
    internal static (string Program, string Voices)? BundledPiper()
    {
        var dir = Environment.GetEnvironmentVariable("COSMIRAL_PIPER_DIR") is { Length: > 0 } set
            ? set
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "tools", "piper"));
        var program = Path.Combine(dir, OperatingSystem.IsWindows() ? "piper.exe" : "piper");
        return File.Exists(program) ? (program, Path.Combine(dir, "voces")) : null;
    }

    /// <summary>
    /// The voice of the bundled Piper to read with: the one asked for when it is there, else the one that comes with it.
    /// </summary>
    /// <param name="voices">The folder of the voices.</param>
    /// <param name="wanted">The name of the voice asked for (es_MX-claude-high).</param>
    /// <returns>The path of its model, or null when there is none.</returns>
    internal static string? BundledVoice(string voices, string wanted)
    {
        if (!Directory.Exists(voices))
        {
            return null;
        }

        var asked = Path.Combine(voices, Path.GetFileName(wanted.Trim()) + ".onnx");
        if (wanted.Trim().Length > 0 && File.Exists(asked))
        {
            return asked;
        }

        var standard = Path.Combine(voices, CosmiralDjOptions.DefaultFallbackVoice + ".onnx");
        return File.Exists(standard) ? standard : Directory.EnumerateFiles(voices, "*.onnx").Order(StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>
    /// Whether this server can read with the Piper that comes with Cosmiral.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <returns>True when its program and a voice are there.</returns>
    public static bool HasBundledPiper(CosmiralDjOptions options)
        => BundledPiper() is { } piper && BundledVoice(piper.Voices, options.FallbackVoice) is not null;

    /// <summary>
    /// Reads with the Piper that comes with Cosmiral: its program writes a WAV file, which is read and deleted.
    /// </summary>
    /// <param name="piper">The program and the folder of the voices.</param>
    /// <param name="options">The settings.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The audio.</returns>
    /// <exception cref="IOException">Piper did not read it.</exception>
    public static async Task<DjSpeech> BundledAsync((string Program, string Voices) piper, CosmiralDjOptions options, string text, CancellationToken cancellationToken)
    {
        var voice = BundledVoice(piper.Voices, options.FallbackVoice) ?? throw new IOException("Piper has no voice");
        var output = Path.Combine(Path.GetTempPath(), "cosmiral-dj-" + Guid.NewGuid().ToString("N") + ".wav");
        var folder = Path.GetDirectoryName(piper.Program)!;
        var start = new ProcessStartInfo(piper.Program)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = folder
        };
        start.ArgumentList.Add("--model");
        start.ArgumentList.Add(voice);
        start.ArgumentList.Add("--output_file");
        start.ArgumentList.Add(output);
        if (!OperatingSystem.IsWindows())
        {
            // Its libraries (onnxruntime, espeak-ng) come next to it
            start.Environment["LD_LIBRARY_PATH"] = folder;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var process = Process.Start(start) ?? throw new IOException("Piper did not start");
        try
        {
            var said = process.StandardError.ReadToEndAsync(timeout.Token);
            var printed = process.StandardOutput.ReadToEndAsync(timeout.Token);
            // One line is one sentence for Piper: the talk goes in a single line
            await process.StandardInput.WriteLineAsync(text.ReplaceLineEndings(" ").AsMemory(), timeout.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await Task.WhenAll(said, printed).ConfigureAwait(false);
            if (process.ExitCode != 0 || !File.Exists(output))
            {
                var error = (await said.ConfigureAwait(false)).Trim();
                throw new IOException("Piper failed (" + process.ExitCode.ToString(CultureInfo.InvariantCulture) + "): " + error[Math.Max(0, error.Length - 200)..]);
            }

            return new DjSpeech(await File.ReadAllBytesAsync(output, timeout.Token).ConfigureAwait(false), "audio/wav", Fallback);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }

            if (File.Exists(output))
            {
                File.Delete(output);
            }
        }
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
