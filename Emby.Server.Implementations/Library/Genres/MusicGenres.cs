using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace Emby.Server.Implementations.Library.Genres;

/// <summary>
/// The genres of music: stores and taggers write several in one ("Dance; House; Edm", "Trance/Progressive Trance"),
/// in English or Spanish ("Pop In Spanish", "Pop En Español", "Latin Pop") and in any case ("soft rock"). This
/// separates them and unifies them in the language of the library.
/// </summary>
public static class MusicGenres
{
    private static readonly char[] _alwaysSeparators = [';', ',', '|'];

    /// <summary>
    /// Gets the built-in equivalences of music, genre as it arrives → genre in the language, by language code.
    /// They go before the general ones (<see cref="GenreDefaults"/>), which also apply ("Comedy" → "Comedia").
    /// </summary>
    public static FrozenDictionary<string, FrozenDictionary<string, string>> ByLanguage { get; } = new Dictionary<string, FrozenDictionary<string, string>>
    {
        ["es"] = Freeze(new()
        {
            ["Hip-Hop/Rap"] = "Hip hop",
            ["Rap/Hip-Hop"] = "Hip hop",
            ["Hip-Hop"] = "Hip hop",
            ["R&B/Soul"] = "R&B",
            ["Rhythm & Blues"] = "R&B",
            ["RnB"] = "R&B",
            ["Singer/Songwriter"] = "Cantautor",
            ["Singer-Songwriter"] = "Cantautor",
            ["Pop In Spanish"] = "Pop latino",
            ["Pop En Español"] = "Pop latino",
            ["Latin Pop"] = "Pop latino",
            ["Latin"] = "Música latina",
            ["Latino"] = "Música latina",
            ["Latin Music"] = "Música latina",
            ["Latin Urban"] = "Urbano latino",
            ["Urban Latin"] = "Urbano latino",
            ["Regional Mexican"] = "Regional mexicano",
            ["Música Mexicana"] = "Regional mexicano",
            ["Salsa Y Tropical"] = "Salsa y tropical",
            ["Alternativa Y Rock En Español"] = "Rock en español",
            ["Rock In Spanish"] = "Rock en español",
            ["Latin Rock"] = "Rock en español",
            ["Alternative"] = "Alternativa",
            ["Alternative Rock"] = "Rock alternativo",
            ["Indie Rock"] = "Rock indie",
            ["Indie Pop"] = "Pop indie",
            ["Classic Rock"] = "Rock clásico",
            ["Hard Rock"] = "Hard rock",
            ["Soft Rock"] = "Soft rock",
            ["Pop Rock"] = "Pop rock",
            ["Heavy Metal"] = "Heavy metal",
            ["Electronic"] = "Electrónica",
            ["Electronica"] = "Electrónica",
            ["Edm"] = "EDM",
            ["Soundtrack"] = "Banda sonora",
            ["Soundtracks"] = "Banda sonora",
            ["Original Score"] = "Banda sonora",
            ["Christmas"] = "Navideña",
            ["Christmas Music"] = "Navideña",
            ["Holiday"] = "Navideña",
            ["Navidad"] = "Navideña",
            ["Children's Music"] = "Infantil",
            ["Classical"] = "Clásica",
            ["Reggaeton"] = "Reguetón",
            ["Reggaetón"] = "Reguetón",
            ["Christian"] = "Cristiana",
            ["Christian & Gospel"] = "Cristiana",
            ["World"] = "Música del mundo",
            ["World Music"] = "Música del mundo",
            ["Easy Listening"] = "Easy listening",
            ["Ballad"] = "Balada",
            ["Norteña"] = "Norteño",
            ["Spoken Word"] = "Palabra hablada"
        })
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Separates and unifies the genres of a song, album or artist.
    /// </summary>
    /// <param name="genres">The genres as they are.</param>
    /// <param name="lookup">The lookup of the language (<see cref="GenreMapper.BuildLookup"/>), with the music equivalences first.</param>
    /// <returns>The genres, one per entry, in the language, without repeated ones.</returns>
    public static string[] Normalize(IReadOnlyList<string> genres, IReadOnlyDictionary<string, string> lookup)
        => GenreMapper.Map(Split(genres, lookup), lookup).Select(Tidy).ToArray();

    /// <summary>
    /// Separates the genres written together. ";", "," and "|" always separate; "/" only when the whole is not a genre
    /// the lookup knows ("Hip-Hop/Rap" and "R&amp;B/Soul" are one genre, "Trance/Progressive Trance" two).
    /// </summary>
    /// <param name="genres">The genres as they are.</param>
    /// <param name="lookup">The lookup of the language.</param>
    /// <returns>The separated genres.</returns>
    public static List<string> Split(IReadOnlyList<string> genres, IReadOnlyDictionary<string, string> lookup)
    {
        var result = new List<string>();
        foreach (var genre in genres)
        {
            foreach (var part in (genre ?? string.Empty).Split(_alwaysSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Contains('/', StringComparison.Ordinal) && !lookup.ContainsKey(GenreMapper.Key(part)))
                {
                    result.AddRange(part.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
                else
                {
                    result.Add(part);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Whether the music rules would change a genre: it has several together, the map knows it, or it is all in lowercase.
    /// </summary>
    /// <param name="genre">The genre.</param>
    /// <param name="lookup">The lookup of the language.</param>
    /// <returns>True when it changes.</returns>
    public static bool Changes(string genre, IReadOnlyDictionary<string, string> lookup)
    {
        var normalized = Normalize([genre], lookup);
        return normalized.Length != 1 || !string.Equals(normalized[0], genre, StringComparison.Ordinal);
    }

    /// <summary>"soft rock" → "Soft rock"; a genre with a capital letter stays as it is ("K-Pop", "R&amp;B", "EDM").</summary>
    private static string Tidy(string genre)
        => genre.Length > 0 && genre.Any(char.IsLetter) && !genre.Any(char.IsUpper)
            ? char.ToUpperInvariant(genre[0]) + genre[1..]
            : genre;

    private static FrozenDictionary<string, string> Freeze(Dictionary<string, string> entries)
        => entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}
