using MediaBrowser.Model.Dto;

namespace Jellyfin.Api.Models.MusicHubDtos;

/// <summary>
/// A song that follows another without breaking its ambiance.
/// </summary>
/// <param name="Item">The song.</param>
/// <param name="Percent">How well it follows, from 0 to 100.</param>
public sealed record MusicMatch(BaseItemDto Item, int Percent);
