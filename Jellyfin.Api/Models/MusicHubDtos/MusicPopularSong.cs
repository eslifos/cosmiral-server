using MediaBrowser.Model.Dto;

namespace Jellyfin.Api.Models.MusicHubDtos;

/// <summary>
/// A popular song of an artist and how many times it was played on the server.
/// </summary>
/// <param name="Item">The song.</param>
/// <param name="Plays">The plays of every user added up.</param>
public sealed record MusicPopularSong(BaseItemDto Item, int Plays);
