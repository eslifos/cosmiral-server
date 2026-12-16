using System;
using System.IO;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Controller.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicSoundTests
{
    private static readonly sbyte[] _here = [100, 50, 0, -20, 30, 10];
    private static readonly sbyte[] _near = [95, 55, 5, -25, 25, 15];
    private static readonly sbyte[] _far = [-90, 10, 80, 40, -30, -60];

    private static MusicSound Heard(sbyte[] map, string? language = "es", double voice = 0.9, double party = 0.8, string style = "Latin---Reggaeton", double? outro = null, (double, double)? bar = null)
        => new(map, [style], voice, language, party, 1 - party, 0.6, 0.2, 0.2, null, outro, bar);

    private static RadioSong Song(string artist, string genre, MusicSound heard, double energy = 0.7)
    {
        var sound = new MusicAudioFeatures(100, 0, false, "8A", 1, energy, 0.7, 0.6, 0.5, 0.3, -8, 6, 0, 180, 200, []);
        return new RadioSong(Guid.NewGuid(), Guid.NewGuid(), [artist], [genre], 2015, energy, 0.6, "party", 200, sound, heard);
    }

    [Fact]
    public void Closeness_SameNearAndFar()
    {
        var here = Heard(_here);
        Assert.Equal(1, here.Closeness(Heard(_here)), 3);
        Assert.True(here.Closeness(Heard(_near)) > 0.95);
        Assert.Equal(0, here.Closeness(Heard(_far)));
    }

    [Fact]
    public void Similarity_TheMapWeighsMoreThanTheTags()
    {
        // All three say "Pop"; only the map tells the one that sounds alike
        var seed = Song("A", "Pop", Heard(_here));
        var alike = Song("B", "Pop", Heard(_near));
        var other = Song("C", "Pop", Heard(_far, style: "Rock---Hard Rock", party: 0.1));
        Assert.True(MusicRadio.Similarity(seed, alike) > MusicRadio.Similarity(seed, other) + 3);
    }

    [Fact]
    public void Fit_AChangeOfLanguageOrToAnInstrumentalIsFelt()
    {
        var song = Song("A", "Pop", Heard(_here));
        var same = Song("B", "Pop", Heard(_near));
        var english = Song("C", "Pop", Heard(_near, language: "en"));
        var instrumental = Song("D", "Pop", Heard(_near, language: null, voice: 0.1));
        Assert.True(MusicRadio.Fit(song, same) > MusicRadio.Fit(song, english));
        Assert.True(MusicRadio.Fit(song, same) > MusicRadio.Fit(song, instrumental));
    }

    [Fact]
    public void MixOutAt_TheOutroOrTheNearestBar()
    {
        // The outro starts 12 s before the fade: the mix starts there
        Assert.Equal(168, Heard(_here, outro: 168).MixOutAt(180));
        // An outro far from the fade (a break in the middle) does not count: the bar nearest to the fade does
        Assert.Equal(180.5, Heard(_here, outro: 90, bar: (150.5, 2.0)).MixOutAt(181.2), 3);
        // Nothing clear: as it was
        Assert.Equal(181.2, Heard(_here).MixOutAt(181.2));
    }

    [Fact]
    public void Read_TheFileOfTheAnalysis()
    {
        var path = Path.GetTempFileName();
        try
        {
            var id = Guid.NewGuid();
            var map = Convert.ToBase64String([100, 206, 0]);
            File.WriteAllText(path, "{\"Version\":1,\"Dims\":3,\"Songs\":{\"" + id.ToString("N") + "\":{\"M\":\"" + map + "\",\"S\":[\"Electronic---House\"],\"V\":0.2,\"L\":null,\"P\":0.9,\"R\":0.1,\"H\":0.5,\"D\":0.1,\"A\":0.3,\"O\":200.5,\"G\":[190.1,1.9]},\"no-es-un-id\":{\"M\":\"AA==\"}}}");
            var songs = MusicSoundMap.Read(path);

            var song = Assert.Single(songs).Value;
            Assert.Equal(new sbyte[] { 100, -50, 0 }, song.Map);
            Assert.Equal("Electronic---House", Assert.Single(song.Styles));
            Assert.Null(song.Language);
            Assert.Equal(200.5, song.OutroStart);
            Assert.Equal((190.1, 1.9), song.OutroBar);
            Assert.True(songs.ContainsKey(id));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
