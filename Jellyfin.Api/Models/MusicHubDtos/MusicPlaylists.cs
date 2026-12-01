using System.Collections.Generic;
using MediaBrowser.Model.Dto;

namespace Jellyfin.Api.Models.MusicHubDtos;

/// <summary>
/// The playlists of music a person sees in the music section: their own, and the ones other people share with them or
/// made public (recommended).
/// </summary>
/// <param name="Mine">Their own playlists of songs, the ones changed last first.</param>
/// <param name="Recommended">Playlists of songs of other people they can play.</param>
public sealed record MusicPlaylists(IReadOnlyList<BaseItemDto> Mine, IReadOnlyList<MusicSharedPlaylist> Recommended);

/// <summary>
/// A playlist of songs of another person.
/// </summary>
/// <param name="Item">The playlist.</param>
/// <param name="OwnerName">Who made it.</param>
public sealed record MusicSharedPlaylist(BaseItemDto Item, string OwnerName);
