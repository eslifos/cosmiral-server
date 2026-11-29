using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// The kinds of personal mix.
/// </summary>
public enum MusicMixKind
{
    /// <summary>One of the daily mixes: some artists the listener plays and songs like theirs.</summary>
    Daily,

    /// <summary>What was played most in the last 30 days.</summary>
    OnRepeat,

    /// <summary>Liked songs not played in six months.</summary>
    Rediscover,

    /// <summary>Songs added in the last 30 days by artists the listener plays.</summary>
    NewReleases,

    /// <summary>On Mondays: songs never played, like the favorites.</summary>
    Weekly
}

/// <summary>
/// A personal mix, made every day for each user. The app names it ("Daily mix 1", with its artists).
/// </summary>
/// <param name="Id">Its id: "daily-1"…"daily-6", "onrepeat", "rediscover", "newreleases" or "weekly".</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Number">The number of a daily mix (1–6), else 0.</param>
/// <param name="Artists">Its main artists (up to three).</param>
/// <param name="SongIds">Its songs, in order.</param>
/// <param name="CoverIds">The albums of its first songs (up to four), for a collage.</param>
/// <param name="Made">When it was made.</param>
public sealed record MusicMix(
    string Id,
    MusicMixKind Kind,
    int Number,
    IReadOnlyList<string> Artists,
    IReadOnlyList<Guid> SongIds,
    IReadOnlyList<Guid> CoverIds,
    DateTime Made);
