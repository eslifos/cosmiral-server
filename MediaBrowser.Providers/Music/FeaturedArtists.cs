using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MediaBrowser.Providers.Music;

/// <summary>
/// The guest artists that stores write in the title of a song instead of in its artists: "Starstrukk (feat. Katy
/// Perry)", "Hoy [ft. Florencia Arenas]", "Doing It (Featuring Rita Ora)", "Mi Héroe (con Alejandro Sanz)".
/// </summary>
public static partial class FeaturedArtists
{
    /// <summary>
    /// Gets the guest artists named in a title.
    /// </summary>
    /// <param name="title">The title of the song.</param>
    /// <param name="isArtist">Whether a name is an artist of the library: "Wisin &amp; Yandel" is a duo, "J Balvin &amp; Ozuna" two guests.</param>
    /// <returns>Their names, in order, without repeated ones.</returns>
    public static IReadOnlyList<string> FromTitle(string? title, Func<string, bool>? isArtist = null)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return [];
        }

        var names = new List<string>();
        foreach (Match match in Featuring().Matches(title))
        {
            foreach (var name in SplitNames(match.Groups["names"].Value, isArtist))
            {
                if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    /// <summary>
    /// Adds to the artists of a song the guests of its title that are not there yet.
    /// </summary>
    /// <param name="artists">The artists of the song.</param>
    /// <param name="title">The title of the song.</param>
    /// <param name="isArtist">Whether a name is an artist of the library.</param>
    /// <returns>The artists with the guests at the end, or the same list when nothing is missing.</returns>
    public static IReadOnlyList<string> AddFromTitle(IReadOnlyList<string> artists, string? title, Func<string, bool>? isArtist = null)
    {
        var missing = FromTitle(title, isArtist)
            .Where(guest => !artists.Any(a => string.Equals(a.Trim(), guest, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return missing.Count == 0 ? artists : [.. artists, .. missing];
    }

    /// <summary>
    /// Takes out the credit some stores write before the performers in the artists of a song: "By Giuseppe Verdi -
    /// Il Volo &amp; Plácido Domingo" are Il Volo and Plácido Domingo (Verdi is the composer).
    /// </summary>
    /// <param name="artists">The artists of the song.</param>
    /// <param name="isArtist">Whether a name is an artist of the library.</param>
    /// <returns>The performers, or the same list when no artist has a credit.</returns>
    public static IReadOnlyList<string> WithoutCredits(IReadOnlyList<string> artists, Func<string, bool>? isArtist = null)
    {
        if (!artists.Any(a => Credit().IsMatch(a)))
        {
            return artists;
        }

        var names = new List<string>();
        foreach (var artist in artists)
        {
            var credit = Credit().Match(artist);
            IEnumerable<string> performers = credit.Success ? SplitNames(credit.Groups["names"].Value, isArtist) : [artist];
            foreach (var name in performers)
            {
                if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    // "A, B & C" → A, B, C. "&", "y" and "and" join two guests ("J Balvin & Ozuna") unless the whole is an artist of the
    // library ("Wisin & Yandel") or the second part is a band ("Emily Haines & The Soft Skeleton")
    private static IEnumerable<string> SplitNames(string text, Func<string, bool>? isArtist)
    {
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = part.TrimEnd('.').Trim();
            var and = Ampersand().Match(name);
            var second = and.Success ? name[(and.Index + and.Length)..].Trim() : string.Empty;
            var together = !and.Success
                || second.StartsWith("the ", StringComparison.OrdinalIgnoreCase)
                || isArtist?.Invoke(name) == true;
            var names = together ? new[] { name } : new[] { name[..and.Index].Trim(), second };
            foreach (var each in names)
            {
                if (each.Length > 1 && !Version().IsMatch(each))
                {
                    yield return each;
                }
            }
        }
    }

    // Inside brackets ("(feat. X)", "[ft. X]", "(con X)") or after a dash or at the end without them ("- feat. X").
    // "con" only between brackets: "Bailando con lobos" is a title, not a guest.
    [GeneratedRegex(@"[(\[]\s*(?:feat\.?|ft\.?|featuring|con)\s+(?<names>[^)\]]+?)\s*[)\]]|\s(?:feat\.|ft\.|featuring)\s+(?<names>[^()\[\]]+?)\s*(?=$|[(\[])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"\s&\s|\s+y\s+|\s+and\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ampersand();

    // "By <composer> - <performers>"
    [GeneratedRegex(@"^\s*by\s+\S.*?\s+-\s+(?<names>\S.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Credit();

    // What a bracket after a guest can hold that is not a name: "[Remix]", "Radio Edit"
    [GeneratedRegex(@"\b(remix|edit|version|versi[oó]n|mix|live|en vivo|acoustic|ac[uú]stico)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Version();
}
