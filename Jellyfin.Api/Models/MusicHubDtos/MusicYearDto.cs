using System.Collections.Generic;
using MediaBrowser.Model.Dto;

namespace Jellyfin.Api.Models.MusicHubDtos;

/// <summary>
/// One of the most played of the year, with how many times and minutes.
/// </summary>
/// <param name="Item">The song, album or artist; none for a genre.</param>
/// <param name="Name">Its name.</param>
/// <param name="Plays">How many times it was played.</param>
/// <param name="Minutes">How many minutes.</param>
public sealed record MusicYearTop(BaseItemDto? Item, string Name, int Plays, int Minutes);

/// <summary>
/// The year of a listener in music.
/// </summary>
/// <param name="Year">The year.</param>
/// <param name="Minutes">Minutes listened.</param>
/// <param name="Plays">Songs played, counting repeats.</param>
/// <param name="Songs">Different songs.</param>
/// <param name="Artists">Different artists.</param>
/// <param name="TopSongs">The most played songs.</param>
/// <param name="TopAlbums">The most played albums.</param>
/// <param name="TopArtists">The most played artists.</param>
/// <param name="TopGenres">The most played genres.</param>
public sealed record MusicYearDto(
    int Year,
    int Minutes,
    int Plays,
    int Songs,
    int Artists,
    IReadOnlyList<MusicYearTop> TopSongs,
    IReadOnlyList<MusicYearTop> TopAlbums,
    IReadOnlyList<MusicYearTop> TopArtists,
    IReadOnlyList<MusicYearTop> TopGenres);
