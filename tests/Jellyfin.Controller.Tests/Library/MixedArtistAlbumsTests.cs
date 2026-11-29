using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Library;
using Xunit;

namespace Jellyfin.Controller.Tests.Library;

public class MixedArtistAlbumsTests
{
    private static (Guid Id, string Name, IReadOnlyList<IReadOnlyList<string>> SongArtists) Album(string name, params string[][] songs)
        => (Guid.NewGuid(), name, songs);

    [Fact]
    public void Find_SongsOfDifferentArtists_Mixed()
    {
        var found = MixedArtistAlbums.Find([
            Album("Greatest Hits", ["B.O.B"], ["Bob Dylan"], ["Bob Dylan"])
        ]);

        var album = Assert.Single(found);
        Assert.Equal("Greatest Hits", album.Name);
        Assert.Equal(["Bob Dylan", "B.O.B"], album.Artists);
        Assert.Equal(3, album.SongCount);
    }

    [Fact]
    public void Find_ACollaborationOrOneArtist_NotMixed()
        => Assert.Empty(MixedArtistAlbums.Find([
            Album("Watch The Throne", ["Jay-Z", "Kanye West"], ["Kanye West", "jay-z"]),
            Album("÷", ["Ed Sheeran"], ["Ed Sheeran"])
        ]));

    [Fact]
    public void Find_ACompilation_NotMixed()
        => Assert.Empty(MixedArtistAlbums.Find([
            Album("Now 80", ["Various Artists"], ["Dua Lipa"])
        ]));

    [Fact]
    public void Find_MostSongsFirst()
    {
        var found = MixedArtistAlbums.Find([
            Album("Hits", ["A"], ["B"]),
            Album("Greatest Hits", ["C"], ["D"], ["D"])
        ]);
        Assert.Equal(["Greatest Hits", "Hits"], [found[0].Name, found[1].Name]);
    }
}
