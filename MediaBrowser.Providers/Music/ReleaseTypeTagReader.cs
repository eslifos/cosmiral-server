using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ATL;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.Providers.Music;

/// <summary>
/// Reads from a song file what it says about the release it belongs to.
/// </summary>
public static class ReleaseTypeTagReader
{
    // RELEASETYPE (Vorbis, APE), "MusicBrainz Album Type" (ID3 TXXX, MP4 freeform), as Picard writes them
    private static readonly string[] _releaseTypeKeys = ["releasetype", "release type", "musicbrainz album type", "musicbrainz_albumtype"];

    // iTunes "cpil" (MP4), "TCMP" (ID3), COMPILATION (Vorbis)
    private static readonly string[] _compilationKeys = ["cpil", "tcmp", "compilation"];

    /// <summary>
    /// Classifies an album, reading the tags of one of its songs (they describe the whole release).
    /// </summary>
    /// <param name="album">The album.</param>
    /// <param name="songs">Its songs.</param>
    /// <param name="logger">Where to say that a song could not be read.</param>
    /// <returns>The kind of release.</returns>
    public static ReleaseType ClassifyAlbum(MusicAlbum album, IReadOnlyList<Audio> songs, ILogger logger)
    {
        var tags = ReleaseTypeTags.None;
        var song = songs.FirstOrDefault(s => !string.IsNullOrEmpty(s.Path) && !s.IsVirtualItem);
        if (song is not null)
        {
            try
            {
                tags = Read(song.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            {
                // Without its tags the name and the number of songs still say what it is
                logger.LogDebug(ex, "Could not read the tags of {Path} to tell what kind of release its album is", song.Path);
            }
        }

        return ReleaseTypeClassifier.Classify(album.Name, album.AlbumArtists, songs.Count, tags);
    }

    /// <summary>
    /// Reads the tags of a song.
    /// </summary>
    /// <param name="path">The path of the song.</param>
    /// <returns>What the tags say.</returns>
    public static ReleaseTypeTags Read(string path)
    {
        var track = new Track(path);
        return FromFields(track.AdditionalFields, track.TrackTotal, track.Copyright);
    }

    /// <summary>
    /// Takes the hints out of the additional fields of a song.
    /// </summary>
    /// <param name="fields">The additional fields, as ATL reads them (the key can have a prefix, like "----:com.apple.iTunes:").</param>
    /// <param name="trackTotal">The total of songs of the release, 0 if unknown.</param>
    /// <param name="copyright">The copyright of the song, where labels write "This Compilation ℗".</param>
    /// <returns>What the tags say.</returns>
    public static ReleaseTypeTags FromFields(IDictionary<string, string> fields, int? trackTotal, string? copyright = null)
    {
        string? releaseType = null;
        var isCompilation = false;

        foreach (var (key, value) in fields)
        {
            var name = BareKey(key);
            if (releaseType is null && Array.IndexOf(_releaseTypeKeys, name) >= 0 && !string.IsNullOrWhiteSpace(value))
            {
                releaseType = value.Trim();
            }
            else if (Array.IndexOf(_compilationKeys, name) >= 0)
            {
                isCompilation |= value.Trim() is "1" or "true" or "True" or "TRUE" or "yes";
            }
        }

        var copyrightSaysCompilation = copyright is not null
            && (copyright.Contains("this compilation", StringComparison.OrdinalIgnoreCase)
                || copyright.Contains("esta compilación", StringComparison.OrdinalIgnoreCase));

        return new ReleaseTypeTags(releaseType, isCompilation, trackTotal is > 0 ? trackTotal : null, copyrightSaysCompilation);
    }

    // "----:com.apple.iTunes:MusicBrainz Album Type" → "musicbrainz album type"; "track.releasetype" (MKA) → "releasetype"
    private static string BareKey(string key)
    {
        var start = Math.Max(key.LastIndexOf(':'), key.LastIndexOf('.')) + 1;
        return key[start..].Trim().ToLowerInvariant();
    }
}
