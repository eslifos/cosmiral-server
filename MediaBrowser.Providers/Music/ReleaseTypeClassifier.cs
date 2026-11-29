using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Providers.Music;

/// <summary>
/// What the files of an album say about what kind of release it is.
/// </summary>
/// <param name="ReleaseTypeTag">The RELEASETYPE or "MusicBrainz Album Type" tag ("album", "single", "album; live"…), if any.</param>
/// <param name="IsCompilation">Whether the files are marked as part of a compilation.</param>
/// <param name="TrackTotal">How many songs the release has according to the tags (the files present can be fewer).</param>
/// <param name="CopyrightSaysCompilation">Whether the label wrote "This Compilation ℗" in the copyright.</param>
public sealed record ReleaseTypeTags(string? ReleaseTypeTag, bool IsCompilation, int? TrackTotal, bool CopyrightSaysCompilation = false)
{
    /// <summary>
    /// Gets the hints of files that say nothing.
    /// </summary>
    public static ReleaseTypeTags None { get; } = new(null, false, null);
}

/// <summary>
/// Tells an album from a single, an EP, a compilation, a live recording or a release of remixes.
/// </summary>
public static partial class ReleaseTypeClassifier
{
    private static readonly string[] _variousArtists = ["various artists", "varios artistas", "artistas varios", "varios", "va", "v.a."];

    /// <summary>
    /// Classifies an album: by its tags if they say it; otherwise by its name ("- Single", " Ep", "(Remixes)",
    /// "(En Vivo)", "Greatest Hits"…) and, last, by how many songs it has (1–3 a single, 4–6 an EP).
    /// </summary>
    /// <param name="name">The name of the album.</param>
    /// <param name="albumArtists">The album artists.</param>
    /// <param name="trackCount">How many songs of the album are in the library.</param>
    /// <param name="tags">What the files say.</param>
    /// <returns>The kind of release.</returns>
    public static ReleaseType Classify(string? name, IReadOnlyList<string> albumArtists, int trackCount, ReleaseTypeTags tags)
    {
        var fromTag = FromTag(tags.ReleaseTypeTag);
        if (fromTag.HasValue && fromTag != ReleaseType.Album)
        {
            return fromTag.Value;
        }

        // The compilation mark only counts on an album without its own artist: taggers and stores put it on
        // whole libraries (an album by Blink-182, a single by Iggy Azalea)
        if ((tags.IsCompilation && albumArtists.Count == 0)
            || albumArtists.Any(a => _variousArtists.Contains(a.Trim(), StringComparer.OrdinalIgnoreCase)))
        {
            return ReleaseType.Compilation;
        }

        var fromName = FromName(name ?? string.Empty);

        // A tag that only says "album" lacks the secondary types the name can still tell ("Todo Lo Que Soy En
        // Vivo" is tagged just "Album"); it is not a single or an EP whatever its name
        if (fromTag == ReleaseType.Album)
        {
            return fromName is ReleaseType.Live or ReleaseType.Compilation or ReleaseType.Remix ? fromName.Value : ReleaseType.Album;
        }

        if (fromName.HasValue)
        {
            return fromName.Value;
        }

        // The tags know how many songs the release has; a folder may hold only one song of a whole album
        var songs = tags.TrackTotal is > 0 ? Math.Max(tags.TrackTotal.Value, trackCount) : trackCount;
        return songs switch
        {
            >= 1 and <= 3 => ReleaseType.Single,
            >= 4 and <= 6 => ReleaseType.EP,
            // The label marks its compilations in the copyright: "This Compilation ℗ 2007 Polydor" (a single taken
            // from one says it too, and stays a single)
            _ when tags.CopyrightSaysCompilation => ReleaseType.Compilation,
            _ => ReleaseType.Album
        };
    }

    /// <summary>
    /// Reads the MusicBrainz release type ("album", "single", "ep", with secondary types like "live", "compilation"
    /// or "remix", separated by ";", "/" or ",").
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>The kind of release, or null if the tag is empty or unknown.</returns>
    public static ReleaseType? FromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var parts = tag.Split([';', '/', ',', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant())
            .ToArray();

        // A live or compilation album is that whatever its primary type; a remix single is still a single
        if (parts.Contains("live"))
        {
            return ReleaseType.Live;
        }

        if (parts.Contains("compilation"))
        {
            return ReleaseType.Compilation;
        }

        if (parts.Contains("single"))
        {
            return ReleaseType.Single;
        }

        if (parts.Contains("remix"))
        {
            return ReleaseType.Remix;
        }

        if (parts.Contains("ep"))
        {
            return ReleaseType.EP;
        }

        if (parts.Any(p => p is "album" or "soundtrack" or "broadcast" or "other"))
        {
            return ReleaseType.Album;
        }

        return null;
    }

    /// <summary>
    /// Reads what the name of an album says it is.
    /// </summary>
    /// <param name="name">The name of the album.</param>
    /// <returns>The kind of release, or null if the name does not say.</returns>
    public static ReleaseType? FromName(string name)
    {
        // What it is wins over its format: "Oral Fixation Tour (Live) - Ep" is live, "Animal (Remixes) - Ep" remixes
        if (Live().IsMatch(name))
        {
            return ReleaseType.Live;
        }

        if (Remixes().IsMatch(name))
        {
            return ReleaseType.Remix;
        }

        // The stores write the format at the end: "Motor Sport - Single", "Back To You (Deluxe Pack) - Ep"
        if (SingleMarker().IsMatch(name))
        {
            return ReleaseType.Single;
        }

        if (EpMarker().IsMatch(name))
        {
            return ReleaseType.EP;
        }

        if (Compilation().IsMatch(name))
        {
            return ReleaseType.Compilation;
        }

        return null;
    }

    // "- Single", "(Single)", "[Deluxe Single]"
    [GeneratedRegex(@"\s[-–—]\s*(single|sencillo)\b|[(\[][^)\]]*\b(single|sencillo)\s*[)\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SingleMarker();

    // "- Ep", "- Ep (Essential 5)", "Brave New World Ep", "(Ep)"; not "Deep"
    [GeneratedRegex(@"\s[-–—]\s*ep\b|\sep\s*$|[(\[]ep[)\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpMarker();

    // A release of remixes ("(Remixes)", "The Remixes"), not one song remixed ("(Kygo Remix)", a single)
    [GeneratedRegex(@"\b(remixes|remixed|remixs|the\s+remix|remix\s+album)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Remixes();

    // "(Live)", "(Medley - Live At Mmva 09)", "(En Vivo)", "(Ao Vivo)", "Itunes Live From Soho", "Ribbed - Live In A Dive",
    // "Meet You There Tour Live", "The Concert In Central Park", "Concierto Virtual… Desde El Coliseo"; not "Live Your
    // Life", "Alive" or "Concierto de Aranjuez" (a piece)
    [GeneratedRegex(@"[(\[][^)\]]*\blive\b[^)\]]*[)\]]|\b(en\s+vivo|ao\s+vivo|en\s+directo|unplugged|desenchufado)\b|\blive\s+(at|from)\b|^live\s+(in|en|desde)\b|\s[-–—]\s*live\b|\btour\s+live\b|\blive\s+tour\b|\bconcert\b|\bconcierto\s+(virtual|en|desde)\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Live();

    // "Greatest Hits", "The Best Of Enya", "BTS, THE BEST", "Just The Hits", "The Essential Doors Hits", "The Ultimate Collection",
    // "Grandes Éxitos", "Complete Clapton", "The Complete Recordings"; not "Best Of You" or "Best Friend"
    [GeneratedRegex(@"\b(greatest\s+hits|grandes\s+[ée]xitos|sus\s+(mejores|[ée]xitos)|lo\s+mejor\s+de|the\s+(very\s+)?best\s+of|the\s+best\s*$|the\s+best\s+hits|(best|latest|biggest)\s+hits|just\s+the\s+hits|decade\s+of\s+hits|hits\s*$|essentials?|anthology|antolog[íi]a|collection|colecci[óo]n|the\s+singles|[ée]xitos|compilation|recopilaci[óo]n|the\s+complete)\b|^complete\s",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Compilation();
}
