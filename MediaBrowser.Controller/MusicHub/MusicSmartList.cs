using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// How the songs of a smart list are ordered.
/// </summary>
public enum MusicSmartOrder
{
    /// <summary>Shuffled.</summary>
    Random,

    /// <summary>The most played first.</summary>
    MostPlayed,

    /// <summary>The added last first.</summary>
    Newest,

    /// <summary>The oldest year first.</summary>
    Oldest,

    /// <summary>The most intense first.</summary>
    Energy
}

/// <summary>
/// The rules of a smart list. Every rule that is set must hold; a list of values matches any of them.
/// </summary>
/// <param name="Genres">Any of these genres (part of the name: "rock" matches "Hard rock").</param>
/// <param name="YearFrom">From this year.</param>
/// <param name="YearTo">Up to this year.</param>
/// <param name="Moods">Any of these moods (party, workout, happy, romantic, chill, focus, melancholy, intense).</param>
/// <param name="EnergyMin">At least this energy (0–1).</param>
/// <param name="EnergyMax">At most this energy (0–1).</param>
/// <param name="BpmMin">At least this tempo.</param>
/// <param name="BpmMax">At most this tempo.</param>
/// <param name="PlaysMin">Played at least this many times.</param>
/// <param name="PlaysMax">Played at most this many times (0: never played).</param>
/// <param name="AddedWithinDays">Added in the last days.</param>
/// <param name="Favorites">Only songs marked as liked.</param>
/// <param name="FavoriteArtists">Only songs of the artists the listener likes (of their liked or most played songs).</param>
/// <param name="Artists">Any of these artists.</param>
/// <param name="SecondsMin">At least this long.</param>
/// <param name="SecondsMax">At most this long.</param>
public sealed record MusicSmartRules(
    IReadOnlyList<string>? Genres = null,
    int? YearFrom = null,
    int? YearTo = null,
    IReadOnlyList<string>? Moods = null,
    double? EnergyMin = null,
    double? EnergyMax = null,
    double? BpmMin = null,
    double? BpmMax = null,
    int? PlaysMin = null,
    int? PlaysMax = null,
    int? AddedWithinDays = null,
    bool Favorites = false,
    bool FavoriteArtists = false,
    IReadOnlyList<string>? Artists = null,
    double? SecondsMin = null,
    double? SecondsMax = null);

/// <summary>
/// A smart list of songs: its rules, not its songs (they are chosen again every time it is opened).
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Rules">The rules its songs follow.</param>
/// <param name="Order">How its songs are ordered.</param>
/// <param name="Limit">How many songs at most.</param>
/// <param name="Example">Which example it is ("running", "added", "top", "unheard"), or null for one of the user.</param>
public sealed record MusicSmartList(Guid Id, string Name, MusicSmartRules Rules, MusicSmartOrder Order, int Limit, string? Example = null);

/// <summary>
/// A smart list with what its rules choose now.
/// </summary>
/// <param name="List">The list.</param>
/// <param name="SongCount">How many songs it has now.</param>
/// <param name="CoverIds">The albums of its first songs (up to four), for a collage.</param>
public sealed record MusicSmartListInfo(MusicSmartList List, int SongCount, IReadOnlyList<Guid> CoverIds);
