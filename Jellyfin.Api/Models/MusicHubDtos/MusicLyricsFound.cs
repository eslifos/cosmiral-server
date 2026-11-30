using MediaBrowser.Model.Dto;

namespace Jellyfin.Api.Models.MusicHubDtos;

/// <summary>
/// A song found by its lyrics, with the line that has the words.
/// </summary>
/// <param name="Item">The song.</param>
/// <param name="Line">The line of the song with the words.</param>
/// <param name="Exact">Whether the words come together as they were written; else they are all in the song.</param>
public sealed record MusicLyricsFound(BaseItemDto Item, string? Line, bool Exact);
