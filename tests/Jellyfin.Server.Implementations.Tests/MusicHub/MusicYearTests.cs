using System;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Controller.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicYearTests
{
    private static readonly Guid _albumA = Guid.NewGuid();
    private static readonly Guid _albumB = Guid.NewGuid();

    // 3 minutes
    private static YearSong Song(int plays, Guid album, string artist, params string[] genres)
        => new(Guid.NewGuid(), plays, TimeSpan.FromMinutes(3).Ticks, album, artist, genres);

    [Fact]
    public void Build_AddsUpMinutesPlaysAndDifferentOnes()
    {
        var summary = MusicYear.Build([Song(10, _albumA, "Paty Cantú", "Pop"), Song(2, _albumA, "paty cantú", "Pop"), Song(1, _albumB, "Il Volo", "Clásica")], 5);

        Assert.Equal(39, summary.Minutes);
        Assert.Equal(13, summary.Plays);
        Assert.Equal(3, summary.Songs);
        Assert.Equal(2, summary.Artists);
    }

    [Fact]
    public void Build_RanksByPlays_TheSameArtistWrittenTwoWaysIsOne()
    {
        var summary = MusicYear.Build([Song(1, _albumB, "Il Volo", "Clásica"), Song(10, _albumA, "Paty Cantú", "Pop", "Latino"), Song(2, _albumA, "paty cantú", "Pop")], 5);

        Assert.Equal("Paty Cantú", summary.TopArtists[0].Key);
        Assert.Equal(12, summary.TopArtists[0].Plays);
        Assert.Equal(_albumA.ToString("N"), summary.TopAlbums[0].Key);
        Assert.Equal("Pop", summary.TopGenres[0].Key);
        Assert.Equal(12, summary.TopGenres[0].Plays);
        Assert.Equal(10, summary.TopSongs[0].Plays);
    }

    [Fact]
    public void Build_KeepsOnlyTheTop()
    {
        var summary = MusicYear.Build([Song(5, _albumA, "A"), Song(4, _albumA, "B"), Song(3, _albumA, "C")], 2);

        Assert.Equal(2, summary.TopSongs.Count);
        Assert.Equal(2, summary.TopArtists.Count);
    }

    [Fact]
    public void Build_NothingPlayed_IsEmpty()
    {
        var summary = MusicYear.Build([], 5);

        Assert.Equal(0, summary.Minutes);
        Assert.Empty(summary.TopSongs);
    }
}
