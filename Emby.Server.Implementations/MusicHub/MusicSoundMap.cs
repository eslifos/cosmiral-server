using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// How a song sounds, as a model that listened to it says (Essentia, Discogs-EffNet): its place in a map of sounds
/// (songs close in it sound alike, whatever their tags say), its styles, whether it is sung and in what language, its
/// mood and where its intro and outro are, on its bars.
/// </summary>
/// <param name="Map">The place in the map: a direction (each value from -127 to 127).</param>
/// <param name="Styles">Its Discogs styles, the most likely first ("Electronic---House").</param>
/// <param name="Voice">How sure it is that it is sung (0–1).</param>
/// <param name="Language">The language it is sung in (ISO 639-1), when it is sung and that is clear.</param>
/// <param name="Party">How much of a party it is (0–1).</param>
/// <param name="Relaxed">How relaxed (0–1).</param>
/// <param name="Happy">How happy (0–1).</param>
/// <param name="Sad">How sad (0–1).</param>
/// <param name="Aggressive">How aggressive (0–1).</param>
/// <param name="IntroEnd">Where the body starts (a change of section in the first 45 s), if clear.</param>
/// <param name="OutroStart">Where it starts to end (a change of section in its last part), if clear.</param>
/// <param name="OutroBar">The bars of its end: where one starts and how long one lasts, when they are even.</param>
public sealed record MusicSound(
    sbyte[] Map,
    IReadOnlyList<string> Styles,
    double Voice,
    string? Language,
    double Party,
    double Relaxed,
    double Happy,
    double Sad,
    double Aggressive,
    double? IntroEnd,
    double? OutroStart,
    (double Start, double Length)? OutroBar)
{
    /// <summary>
    /// How close two songs are in the map: 1 the same sound, 0 nothing alike (the far half of the map counts as 0).
    /// </summary>
    /// <param name="other">The other song.</param>
    /// <returns>From 0 to 1.</returns>
    public double Closeness(MusicSound other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var n = Math.Min(Map.Length, other.Map.Length);
        long dot = 0, a = 0, b = 0;
        for (var i = 0; i < n; i++)
        {
            dot += Map[i] * other.Map[i];
            a += Map[i] * Map[i];
            b += other.Map[i] * other.Map[i];
        }

        if (a == 0 || b == 0)
        {
            return 0;
        }

        return Math.Max(0, dot / Math.Sqrt((double)a * b));
    }

    /// <summary>
    /// Whether two songs are sung in different languages (both clearly sung, both known): a change felt in the ambiance.
    /// </summary>
    /// <param name="other">The other song.</param>
    /// <returns>True when the language changes.</returns>
    public bool OtherLanguage(MusicSound other)
        => Language is not null && other?.Language is not null && !string.Equals(Language, other.Language, StringComparison.Ordinal);

    /// <summary>
    /// The moment to start mixing into the next song: where the outro starts if it is near where the volume says the
    /// song starts to end (a change of phrase, not the middle of one), else that moment on the nearest bar.
    /// </summary>
    /// <param name="mixOut">Where the volume says the song starts to end.</param>
    /// <returns>The moment, in seconds.</returns>
    public double MixOutAt(double mixOut)
    {
        // Up to half a minute before (an outro is mixed from its start) or a few seconds after
        if (OutroStart is double outro && outro >= mixOut - 30 && outro <= mixOut + 8)
        {
            return outro;
        }

        if (OutroBar is var (start, length) && length > 0.5 && length < 5 && mixOut >= start - (length * 16))
        {
            return Math.Max(0, start + (Math.Round((mixOut - start) / length) * length));
        }

        return mixOut;
    }
}

/// <summary>
/// The sound of every song, read from music-sound.json (written by the analysis that listens to the library, outside
/// the server) and read again when the file changes.
/// </summary>
internal sealed class MusicSoundMap
{
    private static readonly TimeSpan _lookEvery = TimeSpan.FromMinutes(5);

    private readonly string _path;
    private readonly ILogger _logger;
    private readonly object _lock = new();
    private IReadOnlyDictionary<Guid, MusicSound> _songs = new Dictionary<Guid, MusicSound>();
    private DateTime _fileTime = DateTime.MinValue;
    private DateTime _lookedAt = DateTime.MinValue;

    public MusicSoundMap(string path, ILogger logger)
    {
        _path = path;
        _logger = logger;
    }

    /// <summary>Gets the sound of every song analyzed; the same instance while the file does not change.</summary>
    /// <returns>The songs by id.</returns>
    public IReadOnlyDictionary<Guid, MusicSound> Songs()
    {
        var now = DateTime.UtcNow;
        if (now - _lookedAt < _lookEvery)
        {
            return Volatile.Read(ref _songs);
        }

        lock (_lock)
        {
            if (now - _lookedAt < _lookEvery)
            {
                return _songs;
            }

            _lookedAt = now;
            try
            {
                var time = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
                if (time != _fileTime)
                {
                    var songs = time == DateTime.MinValue ? new Dictionary<Guid, MusicSound>() : Read(_path);
                    Volatile.Write(ref _songs, songs);
                    _fileTime = time;
                    _logger.LogInformation("Music: the sound of {Count} songs was read", songs.Count);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException)
            {
                // Half written or damaged: the songs known before stay
                _logger.LogWarning(ex, "Music: the sound of the songs could not be read");
            }

            return _songs;
        }
    }

    internal static Dictionary<Guid, MusicSound> Read(string path)
    {
        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<SoundFile>(stream);
        var songs = new Dictionary<Guid, MusicSound>(file?.Songs?.Count ?? 0);
        if (file?.Version != 1 || file.Songs is null)
        {
            return songs;
        }

        foreach (var (key, s) in file.Songs)
        {
            if (!Guid.TryParse(key, out var id) || string.IsNullOrEmpty(s.M))
            {
                continue;
            }

            var bytes = Convert.FromBase64String(s.M);
            var map = new sbyte[bytes.Length];
            Buffer.BlockCopy(bytes, 0, map, 0, bytes.Length);
            songs[id] = new MusicSound(
                map,
                s.S ?? [],
                s.V,
                s.L,
                s.P,
                s.R,
                s.H,
                s.D,
                s.A,
                s.I,
                s.O,
                s.G is { Length: 2 } g ? (g[0], g[1]) : null);
        }

        return songs;
    }

    private sealed class SoundFile
    {
        public int Version { get; set; }

        public Dictionary<string, SoundEntry>? Songs { get; set; }
    }

    // The names are short: the file has one entry for each song of the library
    private sealed class SoundEntry
    {
        [JsonPropertyName("M")]
        public string? M { get; set; }

        [JsonPropertyName("S")]
        public string[]? S { get; set; }

        [JsonPropertyName("V")]
        public double V { get; set; }

        [JsonPropertyName("L")]
        public string? L { get; set; }

        [JsonPropertyName("P")]
        public double P { get; set; }

        [JsonPropertyName("R")]
        public double R { get; set; }

        [JsonPropertyName("H")]
        public double H { get; set; }

        [JsonPropertyName("D")]
        public double D { get; set; }

        [JsonPropertyName("A")]
        public double A { get; set; }

        [JsonPropertyName("I")]
        public double? I { get; set; }

        [JsonPropertyName("O")]
        public double? O { get; set; }

        [JsonPropertyName("G")]
        public double[]? G { get; set; }
    }
}
