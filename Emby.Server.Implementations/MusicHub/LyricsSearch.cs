using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// The lyrics of a song as the search keeps them: its different lines, written without accents, capitals or signs.
/// </summary>
/// <param name="Id">The song.</param>
/// <param name="Text">The lines, separated by line breaks.</param>
public sealed record LyricsEntry(Guid Id, string Text);

/// <summary>
/// A song found by its lyrics.
/// </summary>
/// <param name="Id">The song.</param>
/// <param name="Exact">Whether the words come together as they were written; else they are all in the song.</param>
public sealed record LyricsHit(Guid Id, bool Exact);

/// <summary>
/// Finds songs by a piece of their lyrics: "the song that says…" with the words as they are remembered, without accents
/// or signs; the songs where they come together first, then those that have them all.
/// </summary>
public static class LyricsSearch
{
    /// <summary>The fewest letters a search needs (a single short word would be in thousands of songs).</summary>
    public const int MinLetters = 5;

    // How people ask for a song by its lyrics, already written as Normalize leaves them; the longest first
    private static readonly string[] _askings =
    [
        "la cancion que dice", "cancion que dice", "la que dice", "una que dice", "que dice",
        "the song that goes", "song that goes", "the song that says", "song that says", "the one that goes",
        "letra de", "letra"
    ];

    /// <summary>
    /// Writes a text the way the search compares it: lowercase, without accents, and with only letters and numbers
    /// separated by one space ("Dime si me echas de meno' aún" → "dime si me echas de meno aun").
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text to compare.</returns>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length);
        var space = true;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '`')
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (!space)
            {
                builder.Append(' ');
                space = true;
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// What to look for: the search without "the song that says" and the like.
    /// </summary>
    /// <param name="query">The search as it was written.</param>
    /// <returns>The words to look for, normalized.</returns>
    public static string Words(string query)
    {
        var words = Normalize(query);
        foreach (var asking in _askings)
        {
            if (words.Equals(asking, StringComparison.Ordinal))
            {
                return string.Empty;
            }

            if (words.StartsWith(asking + " ", StringComparison.Ordinal))
            {
                return words[(asking.Length + 1)..];
            }
        }

        return words;
    }

    /// <summary>
    /// The beginning of a word as it is looked for among all the words of a song: a long word without its last letter,
    /// as songs drop it ("menos" is sung "meno'", "nada" is "na'").
    /// </summary>
    /// <param name="word">The word, normalized.</param>
    /// <returns>Its beginning.</returns>
    public static string Stem(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return word.Length >= 4 ? word[..^1] : word;
    }

    /// <summary>
    /// Prepares the lyrics of a song for the search: each different line once, normalized.
    /// </summary>
    /// <param name="id">The song.</param>
    /// <param name="lines">Its lines, without times.</param>
    /// <returns>What the search keeps, or null without words.</returns>
    public static LyricsEntry? Entry(Guid id, IEnumerable<string> lines)
    {
        var different = lines.Select(Normalize).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        return different.Count == 0 ? null : new LyricsEntry(id, string.Join('\n', different));
    }

    /// <summary>
    /// Finds the songs: first those where the words come together, then those that have all of them (each word as the
    /// beginning of a word of the song, so a word still being typed counts, and without the last letter of the long
    /// ones, see <see cref="Stem"/>).
    /// </summary>
    /// <param name="entries">The lyrics of the songs.</param>
    /// <param name="query">The search as it was written.</param>
    /// <param name="limit">How many.</param>
    /// <returns>The songs found.</returns>
    public static IReadOnlyList<LyricsHit> Find(IEnumerable<LyricsEntry> entries, string query, int limit)
    {
        var words = Words(query);
        if (words.Count(char.IsLetterOrDigit) < MinLetters)
        {
            return [];
        }

        var parts = words.Split(' ').Select(Stem).ToArray();
        var exact = new List<LyricsHit>();
        var all = new List<LyricsHit>();
        foreach (var entry in entries)
        {
            // Spaces around, and lines joined by spaces too, so a phrase can go on in the next line
            var text = " " + entry.Text.Replace('\n', ' ') + " ";
            if (text.Contains(" " + words, StringComparison.Ordinal))
            {
                exact.Add(new LyricsHit(entry.Id, true));
                if (exact.Count >= limit)
                {
                    break;
                }
            }
            else if (parts.Length > 1 && all.Count < limit && parts.All(p => text.Contains(" " + p, StringComparison.Ordinal)))
            {
                all.Add(new LyricsHit(entry.Id, false));
            }
        }

        return exact.Concat(all).Take(limit).ToList();
    }

    /// <summary>
    /// Chooses the line to show under a song found: the first where the words come together, else the one with most of
    /// them.
    /// </summary>
    /// <param name="lines">The lines of the song, as they are written.</param>
    /// <param name="query">The search as it was written.</param>
    /// <returns>The line, or null.</returns>
    public static string? LineOf(IEnumerable<string> lines, string query)
    {
        var words = Words(query);
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Stem).ToArray();
        string? best = null;
        var bestCount = 0;
        foreach (var line in lines)
        {
            var text = " " + Normalize(line) + " ";
            if (words.Length > 0 && text.Contains(" " + words, StringComparison.Ordinal))
            {
                return line.Trim();
            }

            var count = parts.Count(p => text.Contains(" " + p, StringComparison.Ordinal));
            if (count > bestCount)
            {
                best = line.Trim();
                bestCount = count;
            }
        }

        return best;
    }
}
