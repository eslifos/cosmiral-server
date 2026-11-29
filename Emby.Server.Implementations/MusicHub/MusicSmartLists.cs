using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.MusicHub;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// Chooses the songs of smart lists by their rules, on the analysis of the music, and makes the examples every user
/// starts with.
/// </summary>
public static class MusicSmartLists
{
    /// <summary>The most songs a list can have.</summary>
    public const int MaxLimit = 1000;

    // Plays and favorites of these songs make the artists the listener likes
    private const int LikedArtistPlays = 3;

    /// <summary>
    /// Gets the examples every user starts with: for running, added this month, the 100 most played and the never
    /// played of the favorite artists. The app shows them with their names in its language.
    /// </summary>
    /// <returns>The examples, with new ids.</returns>
    public static IReadOnlyList<MusicSmartList> Examples() =>
    [
        new(Guid.NewGuid(), "For running", new MusicSmartRules(BpmMin: 150, BpmMax: 175, EnergyMin: 0.6), MusicSmartOrder.Random, 100, "running"),
        new(Guid.NewGuid(), "Added this month", new MusicSmartRules(AddedWithinDays: 30), MusicSmartOrder.Newest, 200, "added"),
        new(Guid.NewGuid(), "Your 100 most played", new MusicSmartRules(PlaysMin: 1), MusicSmartOrder.MostPlayed, 100, "top"),
        new(Guid.NewGuid(), "Never played of your favorite artists", new MusicSmartRules(PlaysMax: 0, FavoriteArtists: true), MusicSmartOrder.Random, 100, "unheard")
    ];

    /// <summary>
    /// Chooses the songs of a smart list now.
    /// </summary>
    /// <param name="songs">Every analyzed song the listener can see.</param>
    /// <param name="listener">What the listener played and liked.</param>
    /// <param name="added">When each song was added to the library.</param>
    /// <param name="list">The list.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="random">The randomness (fixed in tests).</param>
    /// <returns>The songs, in the order of the list.</returns>
    public static IReadOnlyList<Guid> Choose(
        IReadOnlyCollection<RadioSong> songs,
        MixListener listener,
        IReadOnlyDictionary<Guid, DateTime> added,
        MusicSmartList list,
        DateTime now,
        Random random)
    {
        var rules = list.Rules;
        var likedArtists = rules.FavoriteArtists ? LikedArtists(songs, listener) : null;
        var since = rules.AddedWithinDays is int days ? now.AddDays(-days) : (DateTime?)null;
        int Plays(RadioSong s) => listener.PlayCounts.GetValueOrDefault(s.Id);

        var chosen = songs.Where(s =>
            (rules.Genres is not { Count: > 0 } || s.Genres.Any(g => rules.Genres.Any(want => g.Contains(want, StringComparison.OrdinalIgnoreCase))))
            && (rules.YearFrom is null || s.Year >= rules.YearFrom)
            && (rules.YearTo is null || (s.Year is not null && s.Year <= rules.YearTo))
            && (rules.Moods is not { Count: > 0 } || rules.Moods.Contains(s.Mood, StringComparer.OrdinalIgnoreCase))
            && (rules.EnergyMin is null || s.Energy >= rules.EnergyMin)
            && (rules.EnergyMax is null || s.Energy <= rules.EnergyMax)
            && (rules.BpmMin is null || s.Sound?.Bpm >= rules.BpmMin)
            && (rules.BpmMax is null || s.Sound?.Bpm <= rules.BpmMax)
            && (rules.PlaysMin is null || Plays(s) >= rules.PlaysMin)
            && (rules.PlaysMax is null || Plays(s) <= rules.PlaysMax)
            && (since is null || (added.TryGetValue(s.Id, out var at) && at >= since))
            && (!rules.Favorites || listener.Favorites.Contains(s.Id))
            && (likedArtists is null || s.Artists.Any(likedArtists.Contains))
            && (rules.Artists is not { Count: > 0 } || s.Artists.Any(a => rules.Artists.Contains(a, StringComparer.OrdinalIgnoreCase)))
            && (rules.SecondsMin is null || s.Seconds >= rules.SecondsMin)
            && (rules.SecondsMax is null || s.Seconds <= rules.SecondsMax));

        IEnumerable<RadioSong> ordered = list.Order switch
        {
            MusicSmartOrder.MostPlayed => chosen.OrderByDescending(Plays),
            MusicSmartOrder.Newest => chosen.OrderByDescending(s => added.GetValueOrDefault(s.Id)),
            MusicSmartOrder.Oldest => chosen.OrderBy(s => s.Year ?? int.MaxValue),
            MusicSmartOrder.Energy => chosen.OrderByDescending(s => s.Energy),
            _ => chosen.OrderBy(_ => random.Next())
        };

        return ordered.Take(Math.Clamp(list.Limit, 1, MaxLimit)).Select(s => s.Id).ToList();
    }

    /// <summary>The artists of the songs the listener liked or played several times.</summary>
    private static HashSet<string> LikedArtists(IReadOnlyCollection<RadioSong> songs, MixListener listener)
        => songs
            .Where(s => listener.Favorites.Contains(s.Id) || listener.PlayCounts.GetValueOrDefault(s.Id) >= LikedArtistPlays)
            .SelectMany(s => s.Artists)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
