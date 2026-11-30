using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.MusicHub;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// Adds up the songs a listener played in a year: minutes, the most played songs, albums, artists and genres.
/// </summary>
public static class MusicYear
{
    private const double TicksPerMinute = TimeSpan.TicksPerMinute;

    /// <summary>
    /// Makes the summary of the year.
    /// </summary>
    /// <param name="songs">The songs played that year.</param>
    /// <param name="top">How many in each list.</param>
    /// <returns>The summary.</returns>
    public static YearSummary Build(IReadOnlyList<YearSong> songs, int top)
    {
        var played = songs.Where(s => s.Plays > 0).ToList();
        static int MinutesOf(YearSong s) => (int)Math.Round(s.Plays * s.Ticks / TicksPerMinute);

        IReadOnlyList<YearTop> Rank(IEnumerable<(string Key, YearSong Song)> rows) => rows
            .GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new YearTop(g.First().Key, g.Sum(r => r.Song.Plays), g.Sum(r => MinutesOf(r.Song))))
            .OrderByDescending(t => t.Plays)
            .ThenByDescending(t => t.Minutes)
            .ThenBy(t => t.Key, StringComparer.OrdinalIgnoreCase)
            .Take(top)
            .ToList();

        return new YearSummary(
            played.Sum(MinutesOf),
            played.Sum(s => s.Plays),
            played.Count,
            played.Select(s => s.Artist).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            Rank(played.Select(s => (s.Id.ToString("N"), s))),
            Rank(played.Where(s => s.AlbumId.HasValue).Select(s => (s.AlbumId!.Value.ToString("N"), s))),
            Rank(played.Where(s => !string.IsNullOrWhiteSpace(s.Artist)).Select(s => (s.Artist!, s))),
            Rank(played.SelectMany(s => s.Genres.Distinct(StringComparer.OrdinalIgnoreCase).Select(g => (g, s)))));
    }
}
