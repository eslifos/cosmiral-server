using System;
using System.Collections.Generic;
using System.Linq;

namespace MediaBrowser.Controller.Library;

/// <summary>
/// An album that joins songs of different artists that are not a compilation: a folder "Greatest Hits" with the songs
/// of B.O.B and those of Bob Dylan. Its artists, by how many of its songs each one has.
/// </summary>
/// <param name="Id">The id of the album.</param>
/// <param name="Name">The name of the album.</param>
/// <param name="Artists">The album artists of its songs, the one with most songs first.</param>
/// <param name="SongCount">How many songs it has.</param>
public sealed record MixedArtistAlbum(Guid Id, string Name, IReadOnlyList<string> Artists, int SongCount);

/// <summary>
/// Finds the albums with mixed artists, for the library health page.
/// </summary>
public static class MixedArtistAlbums
{
    private static readonly string[] _variousArtists = ["various artists", "varios artistas", "artistas varios", "varios", "va", "v.a."];

    /// <summary>
    /// Finds, among albums and the album artists of each of their songs, the ones whose songs do not agree: different
    /// songs with different album artists. A collaboration (every song by the same two) and a compilation ("Various
    /// Artists") are not mixed.
    /// </summary>
    /// <param name="albums">Each album with the album artists of each song.</param>
    /// <returns>The albums with mixed artists, the ones with most songs first.</returns>
    public static IReadOnlyList<MixedArtistAlbum> Find(IEnumerable<(Guid Id, string Name, IReadOnlyList<IReadOnlyList<string>> SongArtists)> albums)
    {
        var mixed = new List<MixedArtistAlbum>();
        foreach (var (id, name, songArtists) in albums)
        {
            var songs = songArtists
                .Select(artists => artists.Select(a => a.Trim()).Where(a => a.Length > 0).ToList())
                .Where(artists => artists.Count > 0)
                .ToList();
            if (songs.Any(artists => artists.Any(a => _variousArtists.Contains(a, StringComparer.OrdinalIgnoreCase))))
            {
                continue;
            }

            var sets = songs
                .Select(artists => string.Join('|', artists.Select(a => a.ToUpperInvariant()).Order(StringComparer.Ordinal)))
                .Distinct(StringComparer.Ordinal)
                .Count();
            if (sets < 2)
            {
                continue;
            }

            var artistsBySongs = songs
                .SelectMany(artists => artists.Distinct(StringComparer.OrdinalIgnoreCase))
                .GroupBy(a => a, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Key)
                .ToList();
            mixed.Add(new MixedArtistAlbum(id, name, artistsBySongs, songArtists.Count));
        }

        return mixed.OrderByDescending(a => a.SongCount).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
