using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Playlists;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// The playlists of music of a person and the ones of others they can play.
/// </summary>
public static class MusicPlaylistsOf
{
    /// <summary>
    /// Splits the playlists a person can see: theirs (changed last first) and those of other people that are public
    /// or shared with them (the ones with more songs and changed last first).
    /// </summary>
    /// <param name="lists">The playlists of songs the person can see.</param>
    /// <param name="userId">The person.</param>
    /// <param name="limit">How many of each.</param>
    /// <returns>Theirs and the ones of others.</returns>
    public static (List<BaseItem> Mine, List<BaseItem> Others) Split(IEnumerable<Playlist> lists, Guid userId, int limit)
    {
        ArgumentNullException.ThrowIfNull(lists);
        var all = lists.ToList();
        var mine = all.Where(p => p.OwnerUserId.Equals(userId))
            .OrderByDescending(p => p.DateLastMediaAdded ?? p.DateModified)
            .Take(limit)
            .Cast<BaseItem>()
            .ToList();
        var others = all.Where(p => !p.OwnerUserId.Equals(userId) && (p.OpenAccess || p.Shares.Any(s => s.UserId.Equals(userId))))
            .OrderByDescending(p => p.DateLastMediaAdded ?? p.DateModified)
            .Take(limit)
            .Cast<BaseItem>()
            .ToList();
        return (mine, others);
    }
}
