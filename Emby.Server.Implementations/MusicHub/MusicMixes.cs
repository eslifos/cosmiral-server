using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.MusicHub;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// What the mixes know of a listener.
/// </summary>
/// <param name="Favorites">The songs marked as liked.</param>
/// <param name="PlayCounts">How many times each played song was played.</param>
/// <param name="LastPlayed">When each played song was played last.</param>
public sealed record MixListener(IReadOnlySet<Guid> Favorites, IReadOnlyDictionary<Guid, int> PlayCounts, IReadOnlyDictionary<Guid, DateTime> LastPlayed);

/// <summary>
/// The personal mixes of a listener: six daily mixes (the artists they play grouped by genre, with songs like theirs),
/// what is on repeat, favorites to rediscover, new songs of their artists and, on Mondays, a weekly discovery.
/// </summary>
public static class MusicMixes
{
    /// <summary>How many daily mixes at most.</summary>
    public const int DailyMixes = 6;

    /// <summary>Songs in each mix.</summary>
    public const int MixSize = 50;

    /// <summary>Songs in the weekly discovery.</summary>
    public const int WeeklySize = 30;

    // Fewer songs than these do not make a mix
    private const int MinSongs = 5;

    private static readonly TimeSpan _onRepeat = TimeSpan.FromDays(30);
    private static readonly TimeSpan _forgotten = TimeSpan.FromDays(182);

    /// <summary>
    /// Makes the mixes of a listener.
    /// </summary>
    /// <param name="songs">Every analyzed song the listener can see.</param>
    /// <param name="listener">What the listener played and liked.</param>
    /// <param name="addedLately">The songs added to the library in the last 30 days.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="random">The randomness (fixed in tests).</param>
    /// <param name="lastDaily">The songs of the daily mixes before: they rest a day.</param>
    /// <returns>The mixes that have enough songs; the weekly discovery only on Mondays.</returns>
    public static IReadOnlyList<MusicMix> Build(IReadOnlyCollection<RadioSong> songs, MixListener listener, IReadOnlySet<Guid> addedLately, DateTime now, Random random, IReadOnlySet<Guid>? lastDaily = null)
    {
        var byId = songs.ToDictionary(s => s.Id);
        var played = songs.Where(s => listener.PlayCounts.GetValueOrDefault(s.Id) > 0).ToList();
        var artistPlays = played
            .GroupBy(s => s.Artist, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => g.Sum(s => listener.PlayCounts[s.Id]), StringComparer.OrdinalIgnoreCase);

        var mixes = new List<MusicMix>();
        mixes.AddRange(Daily(songs, played, listener, artistPlays, now, random, lastDaily ?? new HashSet<Guid>()));

        var onRepeat = played
            .Where(s => listener.LastPlayed.TryGetValue(s.Id, out var at) && now - at <= _onRepeat)
            .OrderByDescending(s => listener.PlayCounts[s.Id])
            .ThenByDescending(s => listener.LastPlayed[s.Id])
            .Take(MixSize)
            .ToList();
        Add(mixes, "onrepeat", MusicMixKind.OnRepeat, 0, onRepeat, now);

        var rediscover = songs
            .Where(s => listener.Favorites.Contains(s.Id) && (!listener.LastPlayed.TryGetValue(s.Id, out var at) || now - at > _forgotten))
            .OrderBy(_ => random.Next())
            .ToList();
        Add(mixes, "rediscover", MusicMixKind.Rediscover, 0, Spaced(rediscover, MixSize), now);

        var newReleases = addedLately
            .Select(id => byId.GetValueOrDefault(id))
            .OfType<RadioSong>()
            .Where(s => artistPlays.ContainsKey(s.Artist))
            .OrderByDescending(s => artistPlays[s.Artist])
            .ToList();
        Add(mixes, "newreleases", MusicMixKind.NewReleases, 0, newReleases.Take(MixSize).ToList(), now);

        if (now.DayOfWeek == DayOfWeek.Monday)
        {
            Add(mixes, "weekly", MusicMixKind.Weekly, 0, Weekly(songs, played, listener, random), now);
        }

        return mixes;
    }

    /// <summary>The artists played grouped by their genre; each group is a mix with its artists and songs like theirs.</summary>
    private static IEnumerable<MusicMix> Daily(
        IReadOnlyCollection<RadioSong> songs,
        List<RadioSong> played,
        MixListener listener,
        Dictionary<string, int> artistPlays,
        DateTime now,
        Random random,
        IReadOnlySet<Guid> lastDaily)
    {
        var genreOfArtist = played
            .GroupBy(s => s.Artist, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.SelectMany(s => s.Genres.Take(1)).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault() ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);

        var groups = artistPlays
            .GroupBy(a => genreOfArtist.GetValueOrDefault(a.Key) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Sum(a => a.Value))
            .Take(DailyMixes)
            .ToList();

        var used = new HashSet<Guid>();
        var number = 0;
        foreach (var group in groups)
        {
            var artists = group.OrderByDescending(a => a.Value).Select(a => a.Key).ToList();
            var own = new HashSet<string>(artists, StringComparer.OrdinalIgnoreCase);
            // A different handful of their most played songs each day sets the style
            var anchors = played
                .Where(s => own.Contains(s.Artist))
                .OrderByDescending(s => listener.PlayCounts[s.Id])
                .Take(25)
                .OrderBy(_ => random.Next())
                .Take(8)
                .ToList();

            // Mostly their songs, and songs like them; what was in yesterday's mixes or played these days rests, and
            // chance changes the rest every day. A song is in one daily mix only
            var ranked = songs
                .Where(s => !used.Contains(s.Id) && !(s.Seconds < MusicRadio.MinSeconds))
                .Select(s => (Song: s, Score: (own.Contains(s.Artist)
                        ? 2 + (0.4 * Math.Log(1 + listener.PlayCounts.GetValueOrDefault(s.Id))) + (random.NextDouble() * 2.5)
                        : (anchors.Max(a => MusicRadio.Similarity(a, s)) / 3) + random.NextDouble())
                    - Rest(s.Id, listener, now, lastDaily)))
                .OrderByDescending(c => c.Score);
            var ids = MusicRadio.Pick(ranked, [], MixSize);
            if (ids.Count < MinSongs)
            {
                continue;
            }

            used.UnionWith(ids);
            number++;
            var byId = songs.Where(s => ids.Contains(s.Id)).ToDictionary(s => s.Id);
            yield return Mix("daily-" + number, MusicMixKind.Daily, number, artists.Take(3).ToList(), ids.Select(id => byId[id]).ToList(), now);
        }
    }

    /// <summary>How much a song waits in today's mixes: it was in yesterday's or it was played these days.</summary>
    private static double Rest(Guid id, MixListener listener, DateTime now, IReadOnlySet<Guid> lastDaily)
        => (lastDaily.Contains(id) ? 1.5 : 0)
            + (listener.LastPlayed.TryGetValue(id, out var at) ? MusicRadio.Staleness(now - at) : 0);

    /// <summary>Songs never played, like the favorites and the most played.</summary>
    private static List<RadioSong> Weekly(IReadOnlyCollection<RadioSong> songs, List<RadioSong> played, MixListener listener, Random random)
    {
        var anchors = songs.Where(s => listener.Favorites.Contains(s.Id))
            .Concat(played.OrderByDescending(s => listener.PlayCounts[s.Id]).Take(10))
            .DistinctBy(s => s.Id)
            .OrderBy(_ => random.Next())
            .Take(12)
            .ToList();
        if (anchors.Count == 0)
        {
            return [];
        }

        var ranked = songs
            .Where(s => listener.PlayCounts.GetValueOrDefault(s.Id) == 0 && !listener.Favorites.Contains(s.Id) && !(s.Seconds < MusicRadio.MinSeconds))
            .Select(s => (Song: s, Score: anchors.Max(a => MusicRadio.Similarity(a, s)) + (random.NextDouble() * 0.6)))
            .OrderByDescending(c => c.Score);
        var byId = songs.ToDictionary(s => s.Id);
        return MusicRadio.Pick(ranked, [], WeeklySize).Select(id => byId[id]).ToList();
    }

    /// <summary>
    /// The songs keeping the artists apart as long as they can be, then the rest: liked songs of only a few artists
    /// are still a mix.
    /// </summary>
    private static List<RadioSong> Spaced(List<RadioSong> songs, int limit)
    {
        var byId = songs.ToDictionary(s => s.Id);
        var apart = MusicRadio.Pick(songs.Select((s, i) => (s, (double)-i)), [], limit);
        var taken = apart.ToHashSet();
        return apart.Select(id => byId[id])
            .Concat(songs.Where(s => !taken.Contains(s.Id)))
            .Take(limit)
            .ToList();
    }

    private static void Add(List<MusicMix> mixes, string id, MusicMixKind kind, int number, List<RadioSong> songs, DateTime now)
    {
        if (songs.Count >= MinSongs)
        {
            var artists = songs.GroupBy(s => s.Artist, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Key.Length > 0)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .Take(3)
                .ToList();
            mixes.Add(Mix(id, kind, number, artists, songs, now));
        }
    }

    private static MusicMix Mix(string id, MusicMixKind kind, int number, IReadOnlyList<string> artists, List<RadioSong> songs, DateTime now)
        => new(
            id,
            kind,
            number,
            artists,
            songs.Select(s => s.Id).ToList(),
            songs.Select(s => s.AlbumId).Where(a => !a.Equals(Guid.Empty)).Distinct().Take(4).ToList(),
            now);
}
