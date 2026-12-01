using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Controller.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicFlowTests
{
    // Calm acoustic songs and loud electronic ones, as an artist that plays both styles has
    private static RadioSong Song(string artist, string genre, double bpm, double energy, double acoustic, double loudness, string key = "8A")
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [artist],
            [genre],
            2010,
            energy,
            0.5,
            "chill",
            200,
            new MusicAudioFeatures(bpm, 0, false, key, 1, energy, energy, 0.5, acoustic, acoustic, loudness, 8, 0, 0, 200, []));

    private static RadioSong Ballad(string artist = "A") => Song(artist, "Pop", 80, 0.25, 0.85, -14);

    private static RadioSong Banger(string artist = "A") => Song(artist, "Pop", 128, 0.9, 0.1, -5, "3B");

    [Fact]
    public void Fit_AlikeSongsKeepTheAmbiance()
    {
        Assert.True(MusicRadio.Fit(Ballad(), Ballad("B")) > 0.8);
        // Half the tempo also follows
        Assert.True(MusicRadio.Fit(Song("A", "Pop", 140, 0.6, 0.3, -8), Song("B", "Pop", 70, 0.6, 0.3, -8)) > 0.8);
    }

    [Fact]
    public void Fit_TheSameArtistInAnotherStyleBreaksIt()
    {
        // Same artist and genre tag, but a ballad after a loud electronic song breaks the ambiance
        Assert.True(MusicRadio.Fit(Banger(), Ballad()) < 0.3);
    }

    [Fact]
    public void Flow_LooksAtTheLastSongs()
    {
        var calm = new List<RadioSong> { Ballad("B"), Ballad("C"), Ballad("D") };
        Assert.True(MusicRadio.Flow(calm, Ballad("E")) > MusicRadio.Flow(calm, Banger("E")));
        Assert.Equal(1, MusicRadio.Flow([], Banger()));
    }

    [Fact]
    public void Pick_LeavesForLaterTheSongThatBreaksTheAmbiance()
    {
        var before = new List<RadioSong> { Ballad("B"), Ballad("C") };
        var loud = Banger("D");
        var calm = Ballad("E");
        // The loud one has the best score, but after two ballads the calm one comes first
        var picked = MusicRadio.Pick([(loud, 9.0), (calm, 6.0)], before, 2);
        Assert.Equal([calm.Id, loud.Id], picked);
    }

    [Fact]
    public void Pick_WithoutSmoothSongsStillPlays()
    {
        var before = new List<RadioSong> { Ballad("B") };
        var picked = MusicRadio.Pick([(Banger("D"), 1.0), (Banger("E"), 0.5)], before, 2);
        Assert.Equal(2, picked.Count);
    }
}
