using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// A song the listener played, as the summary of the year needs it.
/// </summary>
/// <param name="Id">The song.</param>
/// <param name="Plays">How many times it was played.</param>
/// <param name="Ticks">How long it lasts.</param>
/// <param name="AlbumId">Its album, if any.</param>
/// <param name="Artist">Its main artist (the first album artist, else the first artist), if any.</param>
/// <param name="Genres">Its genres.</param>
public sealed record YearSong(Guid Id, int Plays, long Ticks, Guid? AlbumId, string? Artist, IReadOnlyList<string> Genres);

/// <summary>
/// One of the most played of the year: a song, an album, an artist or a genre.
/// </summary>
/// <param name="Key">The song or album id, or the name of the artist or the genre.</param>
/// <param name="Plays">How many times.</param>
/// <param name="Minutes">How many minutes.</param>
public sealed record YearTop(string Key, int Plays, int Minutes);

/// <summary>
/// The year of a listener in music.
/// </summary>
/// <param name="Minutes">Minutes listened.</param>
/// <param name="Plays">Songs played, counting repeats.</param>
/// <param name="Songs">Different songs.</param>
/// <param name="Artists">Different artists.</param>
/// <param name="TopSongs">The most played songs (ids).</param>
/// <param name="TopAlbums">The most played albums (ids).</param>
/// <param name="TopArtists">The most played artists (names).</param>
/// <param name="TopGenres">The most played genres.</param>
public sealed record YearSummary(
    int Minutes,
    int Plays,
    int Songs,
    int Artists,
    IReadOnlyList<YearTop> TopSongs,
    IReadOnlyList<YearTop> TopAlbums,
    IReadOnlyList<YearTop> TopArtists,
    IReadOnlyList<YearTop> TopGenres);
