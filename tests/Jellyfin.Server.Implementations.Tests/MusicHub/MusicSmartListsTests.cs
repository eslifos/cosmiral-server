using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Controller.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicSmartListsTests
{
    private static readonly DateTime _now = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    // 10 artists of 10 songs: tempo 100–190, energy 0–0.9, years 1970–2015, lengths 30 s to 300 s
    private static readonly List<RadioSong> _library = Build();

    private static readonly Dictionary<Guid, DateTime> _added = _library.Select((s, i) => (s.Id, At: _now.AddDays(-i))).ToDictionary(x => x.Id, x => x.At);

    private static List<RadioSong> Build()
    {
        string[] genres = ["Pop", "Hard rock", "Hip hop", "Cumbia", "Trance"];
        string[] moods = ["party", "chill"];
        var songs = new List<RadioSong>();
        for (var a = 0; a < 10; a++)
        {
            for (var i = 0; i < 10; i++)
            {
                var sound = new MusicAudioFeatures(100 + (i * 10), 0, false, "8A", 1, i / 10.0, 0.5, 0.5, 0.5, 0.3, -8, 6, 0, 0, 200, []);
                songs.Add(new RadioSong(Guid.NewGuid(), Guid.NewGuid(), ["Artist " + a], [genres[a % 5]], 1970 + (a * 5), i / 10.0, 0.5, moods[i % 2], 30 + (i * 30), sound));
            }
        }

        return songs;
    }

    private static MixListener Listener()
    {
        // Artist 0 liked and played; artist 1 played a lot
        var counts = _library.Where(s => s.Artist == "Artist 1").Take(4).ToDictionary(s => s.Id, _ => 5);
        var favorites = _library.Where(s => s.Artist == "Artist 0").Take(2).Select(s => s.Id).ToHashSet();
        foreach (var id in favorites)
        {
            counts[id] = 1;
        }

        return new MixListener(favorites, counts, counts.Keys.ToDictionary(id => id, _ => _now));
    }

    private static List<RadioSong> Run(MusicSmartRules rules, MusicSmartOrder order = MusicSmartOrder.Random, int limit = 100)
    {
        var byId = _library.ToDictionary(s => s.Id);
        var list = new MusicSmartList(Guid.NewGuid(), "x", rules, order, limit);
        return MusicSmartLists.Choose(_library, Listener(), _added, list, _now, new Random(1)).Select(id => byId[id]).ToList();
    }

    [Fact]
    public void Rules_AllMustHold()
    {
        var songs = Run(new MusicSmartRules(Genres: ["rock"], BpmMin: 150, BpmMax: 175, EnergyMin: 0.5));

        Assert.NotEmpty(songs);
        Assert.All(songs, s =>
        {
            Assert.Equal("Hard rock", s.Genres[0]);
            Assert.InRange(s.Sound!.Bpm!.Value, 150, 175);
            Assert.True(s.Energy >= 0.5);
        });
    }

    [Fact]
    public void Rules_YearsMoodsArtistsAndLength()
    {
        Assert.All(Run(new MusicSmartRules(YearFrom: 1990, YearTo: 1999)), s => Assert.InRange(s.Year!.Value, 1990, 1999));
        Assert.All(Run(new MusicSmartRules(Moods: ["party"])), s => Assert.Equal("party", s.Mood));
        Assert.All(Run(new MusicSmartRules(Artists: ["artist 3"])), s => Assert.Equal("Artist 3", s.Artist));
        Assert.All(Run(new MusicSmartRules(SecondsMin: 60, SecondsMax: 120)), s => Assert.InRange(s.Seconds!.Value, 60, 120));
    }

    [Fact]
    public void Example_Running_IsFastAndIntense()
    {
        var running = MusicSmartLists.Examples().Single(e => e.Example == "running");
        var byId = _library.ToDictionary(s => s.Id);
        var songs = MusicSmartLists.Choose(_library, Listener(), _added, running, _now, new Random(1)).Select(id => byId[id]).ToList();

        Assert.NotEmpty(songs);
        Assert.All(songs, s => Assert.InRange(s.Sound!.Bpm!.Value, 150, 175));
    }

    [Fact]
    public void Example_AddedThisMonth_NewestFirst()
    {
        var added = MusicSmartLists.Examples().Single(e => e.Example == "added");
        var ids = MusicSmartLists.Choose(_library, Listener(), _added, added, _now, new Random(1));

        Assert.Equal(31, ids.Count);
        Assert.Equal(ids.Select(id => _added[id]).OrderDescending(), ids.Select(id => _added[id]));
    }

    [Fact]
    public void Example_MostPlayed_OnlyPlayedMostFirst()
    {
        var top = MusicSmartLists.Examples().Single(e => e.Example == "top");
        var byId = _library.ToDictionary(s => s.Id);
        var songs = MusicSmartLists.Choose(_library, Listener(), _added, top, _now, new Random(1)).Select(id => byId[id]).ToList();

        Assert.Equal(6, songs.Count);
        Assert.All(songs.Take(4), s => Assert.Equal("Artist 1", s.Artist));
    }

    [Fact]
    public void Example_NeverPlayedOfFavoriteArtists()
    {
        var unheard = MusicSmartLists.Examples().Single(e => e.Example == "unheard");
        var listener = Listener();
        var byId = _library.ToDictionary(s => s.Id);
        var songs = MusicSmartLists.Choose(_library, listener, _added, unheard, _now, new Random(1)).Select(id => byId[id]).ToList();

        Assert.Equal(14, songs.Count);
        Assert.All(songs, s =>
        {
            Assert.Contains(s.Artist, new[] { "Artist 0", "Artist 1" });
            Assert.False(listener.PlayCounts.ContainsKey(s.Id));
        });
    }

    [Fact]
    public void Limit_AndOrder()
    {
        var songs = Run(new MusicSmartRules(), MusicSmartOrder.Energy, 5);
        Assert.Equal(5, songs.Count);
        Assert.All(songs, s => Assert.Equal(0.9, s.Energy));
    }
}
