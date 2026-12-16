using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Controller.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicMixesTests
{
    // A Tuesday and a Monday
    private static readonly DateTime _tuesday = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime _monday = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

    // 24 artists of 12 songs in four genres
    private static readonly List<RadioSong> _library = Build();

    private static List<RadioSong> Build()
    {
        string[] genres = ["Pop", "Rock", "Hip hop", "Electrónica"];
        var songs = new List<RadioSong>();
        for (var a = 0; a < 24; a++)
        {
            var album = Guid.NewGuid();
            for (var i = 0; i < 12; i++)
            {
                songs.Add(new RadioSong(Guid.NewGuid(), album, ["Artist " + a], [genres[a % 4]], 1990 + a, (a % 5) / 5.0, 0.5, "chill", 200, null));
            }
        }

        return songs;
    }

    private static IEnumerable<RadioSong> Of(int artist) => _library.Where(s => s.Artist == "Artist " + artist);

    /// <summary>Played: artists 0 and 4 (Pop) a lot, 1 (Rock) and 2 (Hip hop) some, all lately.</summary>
    private static MixListener Listener(IReadOnlySet<Guid>? favorites = null, DateTime? lastPlayed = null)
    {
        var counts = new Dictionary<Guid, int>();
        foreach (var (artist, plays) in new[] { (0, 9), (4, 7), (1, 4), (2, 2) })
        {
            foreach (var song in Of(artist).Take(6))
            {
                counts[song.Id] = plays;
            }
        }

        var at = lastPlayed ?? _tuesday.AddDays(-2);
        return new MixListener(favorites ?? new HashSet<Guid>(), counts, counts.Keys.ToDictionary(id => id, _ => at));
    }

    private static IReadOnlyList<MusicMix> Make(MixListener listener, DateTime? now = null, IReadOnlySet<Guid>? added = null)
        => MusicMixes.Build(_library, listener, added ?? new HashSet<Guid>(), now ?? _tuesday, new Random(3));

    [Fact]
    public void Daily_OnePerGenreTheListenerPlays_NamedByItsArtists()
    {
        var daily = Make(Listener()).Where(m => m.Kind == MusicMixKind.Daily).ToList();

        Assert.Equal(3, daily.Count);
        Assert.Equal(["daily-1", "daily-2", "daily-3"], daily.Select(m => m.Id));
        Assert.Equal(["Artist 0", "Artist 4"], daily[0].Artists);
        Assert.All(daily, m => Assert.Equal(MusicMixes.MixSize, m.SongIds.Count));
        Assert.All(daily, m => Assert.InRange(m.CoverIds.Count, 1, 4));

        // A song is in one daily mix only
        var all = daily.SelectMany(m => m.SongIds).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Daily_ChangesFromOneDayToTheNext()
    {
        var listener = Listener(lastPlayed: _tuesday.AddDays(-30));
        var today = MusicMixes.Build(_library, listener, new HashSet<Guid>(), _tuesday, new Random(3))
            .First(m => m.Kind == MusicMixKind.Daily);
        var tomorrow = MusicMixes.Build(_library, listener, new HashSet<Guid>(), _tuesday.AddDays(1), new Random(4), today.SongIds.ToHashSet())
            .First(m => m.Kind == MusicMixKind.Daily);

        // Same artists, but most of yesterday's songs rest and it does not open the same way
        Assert.Equal(today.Artists, tomorrow.Artists);
        Assert.True(tomorrow.SongIds.Intersect(today.SongIds).Count() < MusicMixes.MixSize / 2);
        Assert.NotEqual(today.SongIds.Take(5), tomorrow.SongIds.Take(5));
    }

    [Fact]
    public void Daily_KeepsTheArtistsApart()
    {
        var byId = _library.ToDictionary(s => s.Id);
        foreach (var mix in Make(Listener()).Where(m => m.Kind == MusicMixKind.Daily))
        {
            var artists = mix.SongIds.Select(id => byId[id].Artist).ToList();
            for (var i = 1; i < artists.Count; i++)
            {
                Assert.DoesNotContain(artists[i], artists.Skip(Math.Max(0, i - (MusicRadio.ArtistSpacing - 1))).Take(Math.Min(i, MusicRadio.ArtistSpacing - 1)));
            }
        }
    }

    [Fact]
    public void OnRepeat_MostPlayedOfTheLastMonth()
    {
        var onRepeat = Make(Listener()).Single(m => m.Kind == MusicMixKind.OnRepeat);
        Assert.Contains(onRepeat.SongIds[0], Of(0).Select(s => s.Id));

        Assert.DoesNotContain(Make(Listener(lastPlayed: _tuesday.AddDays(-60))), m => m.Kind == MusicMixKind.OnRepeat);
    }

    [Fact]
    public void Rediscover_FavoritesNotPlayedInSixMonths()
    {
        var old = Of(7).Take(6).Select(s => s.Id).ToHashSet();
        var listened = Of(0).Take(6).Select(s => s.Id);
        var mix = Make(Listener(old.Concat(listened).ToHashSet())).Single(m => m.Kind == MusicMixKind.Rediscover);

        Assert.All(mix.SongIds, id => Assert.Contains(id, old));
    }

    [Fact]
    public void NewReleases_OnlyOfArtistsTheListenerPlays()
    {
        var added = Of(1).Skip(6).Concat(Of(9)).Select(s => s.Id).ToHashSet();
        var mix = Make(Listener(), added: added).Single(m => m.Kind == MusicMixKind.NewReleases);

        Assert.Equal(Of(1).Skip(6).Select(s => s.Id).Order(), mix.SongIds.Order());
    }

    [Fact]
    public void Weekly_OnMondays_NeverPlayedSongs()
    {
        Assert.DoesNotContain(Make(Listener()), m => m.Kind == MusicMixKind.Weekly);

        var listener = Listener();
        var weekly = Make(listener, _monday).Single(m => m.Kind == MusicMixKind.Weekly);
        Assert.Equal(MusicMixes.WeeklySize, weekly.SongIds.Count);
        Assert.All(weekly.SongIds, id => Assert.False(listener.PlayCounts.ContainsKey(id)));
    }

    [Fact]
    public void NothingPlayed_NoMixes()
        => Assert.Empty(Make(new MixListener(new HashSet<Guid>(), new Dictionary<Guid, int>(), new Dictionary<Guid, DateTime>())));
}
