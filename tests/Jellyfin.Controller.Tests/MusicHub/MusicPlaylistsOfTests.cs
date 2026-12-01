using System;
using System.Linq;
using MediaBrowser.Controller.MusicHub;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Controller.Tests.MusicHub;

public class MusicPlaylistsOfTests
{
    private static readonly Guid _me = Guid.NewGuid();
    private static readonly Guid _other = Guid.NewGuid();

    private static Playlist List(string name, Guid owner, bool open = false, Guid? sharedWith = null, int daysAgo = 0) => new()
    {
        Name = name,
        OwnerUserId = owner,
        OpenAccess = open,
        Shares = sharedWith is Guid id ? [new PlaylistUserPermissions(id)] : [],
        DateModified = DateTime.UtcNow.AddDays(-daysAgo)
    };

    [Fact]
    public void Split_MineAndTheOnesOfOthersICanPlay()
    {
        var (mine, others) = MusicPlaylistsOf.Split(
            [
                List("Mine old", _me, daysAgo: 5),
                List("Mine new", _me),
                List("Public of other", _other, open: true, daysAgo: 1),
                List("Shared with me", _other, sharedWith: _me, daysAgo: 2),
                List("Private of other", _other)
            ],
            _me,
            10);

        Assert.Equal(["Mine new", "Mine old"], mine.Select(p => p.Name));
        Assert.Equal(["Public of other", "Shared with me"], others.Select(p => p.Name));
    }

    [Fact]
    public void Split_KeepsTheLimit()
    {
        var lists = Enumerable.Range(0, 5).Select(i => List($"Mine {i}", _me, daysAgo: i)).ToList();
        var (mine, others) = MusicPlaylistsOf.Split(lists, _me, 2);
        Assert.Equal(["Mine 0", "Mine 1"], mine.Select(p => p.Name));
        Assert.Empty(others);
    }
}
