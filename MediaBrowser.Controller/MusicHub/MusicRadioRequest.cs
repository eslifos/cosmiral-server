using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// The kinds of endless radio.
/// </summary>
public enum MusicRadioKind
{
    /// <summary>Songs like one song.</summary>
    Track,

    /// <summary>40 % of the artist and 60 % of artists like it.</summary>
    Artist,

    /// <summary>Songs like those of an album.</summary>
    Album,

    /// <summary>Favorites, the most played and songs like them.</summary>
    Library,

    /// <summary>Songs played 0–2 times by artists the listener likes.</summary>
    DeepCuts,

    /// <summary>By year, from the oldest (or within a decade).</summary>
    TimeTravel,

    /// <summary>From one song to another, a step at a time.</summary>
    Adventure,

    /// <summary>Songs of a mood.</summary>
    Mood,

    /// <summary>Songs of a genre.</summary>
    Genre
}

/// <summary>
/// The personality of the DJ: how it chooses.
/// </summary>
public enum MusicDj
{
    /// <summary>Stays close to the seed.</summary>
    Faithful,

    /// <summary>Goes further, toward what is played less.</summary>
    Explorer,

    /// <summary>Keeps the energy up.</summary>
    Energy,

    /// <summary>Jumps between eras.</summary>
    Decades,

    /// <summary>Calm songs.</summary>
    Calm
}

/// <summary>
/// What the next songs of a radio are asked with.
/// </summary>
/// <param name="Kind">The kind of radio.</param>
/// <param name="SeedId">The song, artist or album it starts from (and the song for <see cref="MusicRadioKind.Adventure"/>).</param>
/// <param name="TargetId">The song an adventure goes to.</param>
/// <param name="Decade">The decade of a time travel (1990), or null for every year.</param>
/// <param name="Mood">The mood of a mood radio.</param>
/// <param name="Genre">The genre of a genre radio.</param>
/// <param name="Dj">The personality of the DJ.</param>
/// <param name="ExcludeIds">The songs already in the queue, in order (the last ones also keep the artists apart).</param>
/// <param name="Limit">How many songs.</param>
public sealed record MusicRadioRequest(
    MusicRadioKind Kind,
    Guid? SeedId,
    Guid? TargetId,
    int? Decade,
    string? Mood,
    string? Genre,
    MusicDj Dj,
    IReadOnlyList<Guid> ExcludeIds,
    int Limit);
