using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// What the analysis that listens to the library (outside the server, see jellyfin-cosmic/sonido) is doing, from the
/// music-sound-status.json it writes in the data folder.
/// </summary>
/// <param name="State">Running, Paused, Pending (songs wait for it) or Idle (every song is in the map).</param>
/// <param name="Songs">The songs of the library.</param>
/// <param name="Analyzed">The songs already heard as they are now.</param>
/// <param name="Updated">When it wrote this.</param>
internal sealed record MusicSoundStatus(
    [property: JsonPropertyName("State")] string State,
    [property: JsonPropertyName("Songs")] int Songs,
    [property: JsonPropertyName("Analyzed")] int Analyzed,
    [property: JsonPropertyName("Updated")] DateTime Updated)
{
    /// <summary>Gets a value indicating whether every song is in the map.</summary>
    public bool Done => State == "Idle";

    /// <summary>Gets the share of the library heard, 0 to 100.</summary>
    public double Percent => Songs > 0 ? Math.Clamp(100.0 * Analyzed / Songs, 0, 100) : 100;
}

/// <summary>
/// The two files the server and the analysis share in the data folder: the status it writes and the request the server
/// leaves so it listens now, instead of at its next look (every ten minutes).
/// </summary>
internal static class MusicSoundListening
{
    /// <summary>The status the analysis writes.</summary>
    public const string StatusFile = "music-sound-status.json";

    /// <summary>The request the server leaves.</summary>
    public const string RequestFile = "music-sound.request";

    /// <summary>
    /// Reads the status; null when there is no analysis on this machine (the file was never written) or it cannot be read.
    /// </summary>
    /// <param name="dataPath">The data folder.</param>
    /// <returns>The status.</returns>
    public static MusicSoundStatus? Read(string dataPath)
    {
        var path = Path.Combine(dataPath, StatusFile);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<MusicSoundStatus>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks the analysis to listen now.
    /// </summary>
    /// <param name="dataPath">The data folder.</param>
    public static void Request(string dataPath)
        => File.WriteAllText(Path.Combine(dataPath, RequestFile), DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));

    /// <summary>
    /// Whether the request is still waiting (the analysis did not take it).
    /// </summary>
    /// <param name="dataPath">The data folder.</param>
    /// <returns>True while it waits.</returns>
    public static bool Requested(string dataPath) => File.Exists(Path.Combine(dataPath, RequestFile));
}
