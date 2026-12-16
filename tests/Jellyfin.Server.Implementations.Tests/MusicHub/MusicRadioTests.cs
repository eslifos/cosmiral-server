using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Controller.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicRadioTests
{
    private static readonly string[] _keys = ["8A", "9A", "7A", "8B", "3A", "10B"];

    // An example library: 12 artists of 10 songs, from 1965 to 2020, calm to intense; each artist has an intro of 30 s
    private static readonly List<RadioSong> _library = Build();

    private static List<RadioSong> Build()
    {
        string[] genres = ["Pop", "Rock", "Hip hop", "Electrónica"];
        var songs = new List<RadioSong>();
        for (var a = 0; a < 12; a++)
        {
            var album = Guid.NewGuid();
            for (var i = 0; i < 10; i++)
            {
                var energy = Math.Round(((a % 6) + (i % 3)) / 8.0, 2);
                var sound = new MusicAudioFeatures(100 + (a * 5) + i, 0, false, _keys[(a + i) % _keys.Length], 1, energy, energy, 0.5, 0.5, 0.3, -8, 6, 0, 0, 200, []);
                songs.Add(new RadioSong(
                    Guid.NewGuid(),
                    album,
                    ["Artist " + a],
                    [genres[a % genres.Length]],
                    1965 + (a * 5),
                    energy,
                    0.5,
                    energy > 0.6 ? "party" : "chill",
                    i == 0 ? 30 : 200,
                    sound));
            }
        }

        return songs;
    }

    private static MusicRadioRequest Ask(MusicRadioKind kind, Guid? seed = null, int limit = 20, MusicDj dj = MusicDj.Faithful, IReadOnlyList<Guid>? exclude = null, Guid? target = null, int? decade = null, string? mood = null, string? genre = null)
        => new(kind, seed, target, decade, mood, genre, dj, exclude ?? [], limit);

    private static IReadOnlyList<RadioSong> Run(MusicRadioRequest request, RadioListener? listener = null, string? artist = null)
    {
        var byId = _library.ToDictionary(s => s.Id);
        return MusicRadio.Next(_library, listener ?? RadioListener.Nobody, request, new Random(7), artist).Select(id => byId[id]).ToList();
    }

    private static void AssertCommonRules(IReadOnlyList<RadioSong> songs, IReadOnlyList<Guid>? excluded = null)
    {
        Assert.All(songs, s => Assert.True(s.Seconds >= MusicRadio.MinSeconds, "no intros or sketches"));
        Assert.Equal(songs.Count, songs.Select(s => s.Id).Distinct().Count());
        Assert.DoesNotContain(songs, s => excluded?.Contains(s.Id) == true);
        for (var i = 0; i < songs.Count; i++)
        {
            var window = songs.Skip(Math.Max(0, i - (MusicRadio.ArtistSpacing - 1))).Take(Math.Min(i, MusicRadio.ArtistSpacing - 1));
            Assert.DoesNotContain(window, s => s.Artist == songs[i].Artist);
        }
    }

    [Fact]
    public void Track_LikeTheSeed_FollowingTheRules()
    {
        var seed = _library[13];
        var songs = Run(Ask(MusicRadioKind.Track, seed.Id));

        Assert.Equal(20, songs.Count);
        Assert.DoesNotContain(songs, s => s.Id.Equals(seed.Id));
        AssertCommonRules(songs);

        // The first ones share its genre
        Assert.True(songs.Take(5).Count(s => s.Genres[0] == seed.Genres[0]) >= 3);
    }

    [Fact]
    public void Track_TheQueueDoesNotComeBack_AndItsLastArtistsWait()
    {
        var seed = _library[13];
        var queue = _library.Where(s => s.Artist == "Artist 1").Take(3).Select(s => s.Id).ToList();
        var songs = Run(Ask(MusicRadioKind.Track, seed.Id, exclude: queue));

        AssertCommonRules(songs, queue);
        Assert.DoesNotContain(songs.Take(MusicRadio.ArtistSpacing - 1), s => s.Artist == "Artist 1");
    }

    [Fact]
    public void Track_PlayedInTheLastTwoHours_DoesNotComeBack()
    {
        var seed = _library[13];
        var first = Run(Ask(MusicRadioKind.Track, seed.Id, limit: 5));
        var listener = new RadioListener(new HashSet<Guid>(), new Dictionary<Guid, int>(), first.Select(s => s.Id).ToHashSet());

        Assert.DoesNotContain(Run(Ask(MusicRadioKind.Track, seed.Id), listener), s => first.Contains(s));
    }

    [Fact]
    public void Artist_FortyPercentOwnSixtyOthers()
    {
        var songs = Run(Ask(MusicRadioKind.Artist, limit: 10), artist: "Artist 3");

        Assert.Equal(10, songs.Count);
        Assert.Equal(4, songs.Count(s => s.Artist == "Artist 3"));
        Assert.Equal("Artist 3", songs[0].Artist);
        Assert.All(songs, s => Assert.True(s.Seconds >= MusicRadio.MinSeconds));
    }

    [Fact]
    public void Album_LikeItsSongs_NotItsSongs()
    {
        var album = _library[25].AlbumId;
        var songs = Run(Ask(MusicRadioKind.Album, album));

        Assert.NotEmpty(songs);
        Assert.DoesNotContain(songs, s => s.AlbumId.Equals(album));
        AssertCommonRules(songs);
    }

    [Fact]
    public void Library_FavoritesAndMostPlayedFirst()
    {
        // Two of each of three artists: the artists still go one every five songs
        var loved = new[] { "Artist 2", "Artist 7", "Artist 9" }
            .SelectMany(artist => _library.Where(s => s.Artist == artist && s.Seconds > 60).Take(2))
            .Select(s => s.Id)
            .ToHashSet();
        var listener = new RadioListener(loved, loved.ToDictionary(id => id, _ => 5), new HashSet<Guid>());
        var songs = Run(Ask(MusicRadioKind.Library), listener);

        Assert.Contains(songs.Take(5), s => loved.Contains(s.Id));
        AssertCommonRules(songs);
    }

    [Fact]
    public void Library_StartsDifferentEachTime_AndWhatWasPlayedTodayWaits()
    {
        var loved = _library.Where(s => s.Seconds > 60).Take(12).Select(s => s.Id).ToHashSet();
        var listener = new RadioListener(loved, loved.ToDictionary(id => id, _ => 5), new HashSet<Guid>());
        var starts = Enumerable.Range(0, 6)
            .Select(seed => string.Join(',', MusicRadio.Next(_library, listener, Ask(MusicRadioKind.Library, limit: 5), new Random(seed))))
            .ToList();
        Assert.True(starts.Distinct().Count() >= 5);

        // Every favorite played a few hours ago: the radio opens with them much less
        var today = new RadioListener(loved, loved.ToDictionary(id => id, _ => 5), new HashSet<Guid>(), loved.ToDictionary(id => id, _ => DateTime.UtcNow.AddHours(-3)));
        int LovedAtTheStart(RadioListener who) => Enumerable.Range(0, 10)
            .Sum(seed => MusicRadio.Next(_library, who, Ask(MusicRadioKind.Library, limit: 5), new Random(seed)).Count(loved.Contains));
        Assert.True(LovedAtTheStart(today) < LovedAtTheStart(listener) / 2);
    }

    [Fact]
    public void Library_GoesBeyondWhatWasPlayed()
    {
        // Played often: the songs of two artists. The radio mostly plays songs never heard, of many artists
        var played = _library.Where(s => s.Artist is "Artist 1" or "Artist 5" && s.Seconds > 60).Select(s => s.Id).ToHashSet();
        var listener = new RadioListener(new HashSet<Guid>(), played.ToDictionary(id => id, _ => 6), new HashSet<Guid>());
        var songs = Run(Ask(MusicRadioKind.Library), listener);

        Assert.Equal(20, songs.Count);
        Assert.InRange(songs.Count(s => played.Contains(s.Id)), 1, 8);
        Assert.True(songs.Select(s => s.Artist).Distinct().Count() >= 8);
        AssertCommonRules(songs);
    }

    [Fact]
    public void Library_ArtistsHeardTodayWait()
    {
        var now = DateTime.UtcNow;
        var today = _library.Where(s => s.Artist == "Artist 3").Take(3).ToDictionary(s => s.Id, _ => now.AddHours(-1));
        var listener = new RadioListener(new HashSet<Guid>(), today.ToDictionary(t => t.Key, _ => 1), new HashSet<Guid>(), today);

        var tired = MusicRadio.TiredArtists(_library, listener, now);
        Assert.Equal(0.85, tired["Artist 3"], 2);
        Assert.False(tired.ContainsKey("Artist 4"));

        int Heard(RadioListener who) => Enumerable.Range(0, 30)
            .Sum(seed => MusicRadio.Next(_library, who, Ask(MusicRadioKind.Library, limit: 5), new Random(seed)).Count(id => _library.First(s => s.Id.Equals(id)).Artist == "Artist 3"));
        var fresh = new RadioListener(new HashSet<Guid>(), today.ToDictionary(t => t.Key, _ => 1), new HashSet<Guid>());
        Assert.True(Heard(listener) < Heard(fresh), $"{Heard(listener)} vs {Heard(fresh)}");
    }

    [Fact]
    public void Library_OpensFromADifferentStyleOfTheTaste()
    {
        // Pop is most of the taste and was heard today: the radios still open from every style, Pop not the most
        var now = DateTime.UtcNow;
        var liked = _library.Where(s => s.Seconds > 60 && (s.Genres[0] == "Pop" || s.Artist is "Artist 1" or "Artist 2" or "Artist 3")).ToList();
        var today = liked.Where(s => s.Genres[0] == "Pop").Take(4).ToDictionary(s => s.Id, _ => now.AddHours(-2));
        var listener = new RadioListener(new HashSet<Guid>(), liked.ToDictionary(s => s.Id, _ => 3), new HashSet<Guid>(), today);

        var opened = Enumerable.Range(0, 60).Select(seed => MusicRadio.StyleToOpen(liked, listener, [], now, new Random(seed))).ToList();
        Assert.Equal(4, opened.Distinct().Count());
        Assert.True(opened.Count(s => s == "Pop") < 20, string.Join(", ", opened));

        // A radio that goes on keeps its style
        var going = _library.Where(s => s.Genres[0] == "Rock").Take(3).ToList();
        Assert.All(Enumerable.Range(0, 10), seed => Assert.Equal("Rock", MusicRadio.StyleToOpen(liked, listener, going, now, new Random(seed))));
    }

    [Fact]
    public void DeepCuts_LittlePlayedSongsOfLikedArtists()
    {
        var liked = _library.Where(s => s.Artist == "Artist 4" && s.Seconds > 60).Take(2).ToList();
        var counts = liked.ToDictionary(s => s.Id, _ => 10);
        var listener = new RadioListener(new HashSet<Guid>(), counts, new HashSet<Guid>());
        var songs = Run(Ask(MusicRadioKind.DeepCuts), listener);

        Assert.NotEmpty(songs);
        Assert.All(songs, s => Assert.Equal("Artist 4", s.Artist));
        Assert.DoesNotContain(songs, s => counts.ContainsKey(s.Id));
    }

    [Fact]
    public void TimeTravel_ADecade_InOrder()
    {
        var songs = Run(Ask(MusicRadioKind.TimeTravel, decade: 1980));

        Assert.NotEmpty(songs);
        Assert.All(songs, s => Assert.InRange(s.Year!.Value, 1980, 1989));
        Assert.Equal(songs.Select(s => s.Year).Order(), songs.Select(s => s.Year));
    }

    [Fact]
    public void Adventure_FromOneSongToTheOther_StepByStep()
    {
        var from = _library.Where(s => s.Seconds > 60).MinBy(s => s.Energy)!;
        var to = _library.Where(s => s.Seconds > 60).MaxBy(s => s.Energy)!;
        var songs = Run(Ask(MusicRadioKind.Adventure, from.Id, limit: 8, target: to.Id));

        Assert.Equal(8, songs.Count);
        Assert.Equal(to.Id, songs[^1].Id);
        Assert.True(songs[2].Energy < songs[5].Energy, "it climbs toward the target");
    }

    [Fact]
    public void MoodAndGenre_OnlyTheirSongs()
    {
        Assert.All(Run(Ask(MusicRadioKind.Mood, mood: "party")), s => Assert.Equal("party", s.Mood));
        Assert.All(Run(Ask(MusicRadioKind.Genre, genre: "rock")), s => Assert.Equal("Rock", s.Genres[0]));
    }

    [Fact]
    public void Dj_CalmIsCalmerThanEnergy()
    {
        var seed = _library[55];
        var calm = Run(Ask(MusicRadioKind.Track, seed.Id, dj: MusicDj.Calm)).Average(s => s.Energy);
        var energy = Run(Ask(MusicRadioKind.Track, seed.Id, dj: MusicDj.Energy)).Average(s => s.Energy);
        Assert.True(calm < energy);
    }

    [Fact]
    public void WithoutItsSeed_Nothing()
    {
        Assert.Empty(Run(Ask(MusicRadioKind.Track, Guid.NewGuid())));
        Assert.Empty(Run(Ask(MusicRadioKind.Adventure, _library[1].Id)));
    }

    [Theory]
    [InlineData("8A", "8A", true)]
    [InlineData("8A", "9A", true)]
    [InlineData("12A", "1A", true)]
    [InlineData("8A", "8B", true)]
    [InlineData("8A", "10A", false)]
    [InlineData("8A", "9B", false)]
    [InlineData("", "8A", false)]
    public void KeysMatch(string a, string b, bool expected)
        => Assert.Equal(expected, MusicRadio.KeysMatch(a, b));

    [Fact]
    public void OncePerSong_DropsOtherEditionsAndQueuedSongs()
    {
        // #333 and its deluxe edition carry the same songs; the queue already has "Vete"
        var songs = new[]
        {
            ("Paty Cantú", "#Natural"), ("Paty Cantú", "Miento"), ("Paty Cantu", "#natural "),
            ("Paty Cantú", "Vete"), ("Paty Cantú", "Miento (Remix)"), ("Otra", "Miento")
        };
        var queued = new[] { MusicRadio.SongKey("Paty Cantú", "Vete") };

        var kept = MusicRadio.OncePerSong(songs, s => MusicRadio.SongKey(s.Item1, s.Item2), queued).Select(s => s.Item2).ToList();

        Assert.Equal(["#Natural", "Miento", "Miento (Remix)", "Miento"], kept);
    }
}
