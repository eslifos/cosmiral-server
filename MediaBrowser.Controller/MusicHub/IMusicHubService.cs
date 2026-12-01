using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// The music section: the analysis of the songs (energy, mood, similar songs) and the videos that go with them.
/// </summary>
public interface IMusicHubService
{
    /// <summary>
    /// Analyzes the songs of the libraries and keeps the result on disk.
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    Task BuildAsync(IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the moods that have enough songs.
    /// </summary>
    /// <returns>The moods.</returns>
    IReadOnlyList<MusicMood> GetMoods();

    /// <summary>
    /// Gets songs of a mood that the user can see.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="mood">The key of the mood.</param>
    /// <param name="parentId">The library, if only one.</param>
    /// <param name="limit">How many songs.</param>
    /// <returns>The songs, mixed.</returns>
    IReadOnlyList<BaseItem> GetMoodTracks(User user, string mood, Guid? parentId, int limit);

    /// <summary>
    /// Gets the songs most similar to one that the user can see.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="itemId">The song.</param>
    /// <param name="limit">How many songs.</param>
    /// <returns>The songs, most similar first.</returns>
    IReadOnlyList<BaseItem> GetSimilar(User user, Guid itemId, int limit);

    /// <summary>
    /// Gets the songs that follow one without breaking its ambiance (tempo, sound, key and genres), to mix or queue
    /// after it; only songs that were analyzed.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="itemId">The song.</param>
    /// <param name="limit">How many songs.</param>
    /// <returns>The songs and how well each one follows it (0–1), the best first.</returns>
    IReadOnlyList<(BaseItem Item, double Fit)> GetMatches(User user, Guid itemId, int limit);

    /// <summary>
    /// Gets the next songs of an endless radio that the user can see.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="request">The radio and what is already in the queue.</param>
    /// <returns>The songs, in the order to play them.</returns>
    IReadOnlyList<BaseItem> GetRadio(User user, MusicRadioRequest request);

    /// <summary>
    /// Makes again the personal mixes of every user (daily mixes, on repeat, rediscover, new releases and, on
    /// Mondays, the weekly discovery) and saves them.
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    Task BuildMixesAsync(IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the personal mixes of a user, as they were made last.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The mixes.</returns>
    IReadOnlyList<MusicMix> GetMixes(User user);

    /// <summary>
    /// Gets the songs of a personal mix that the user can see.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="mixId">The mix ("daily-1", "onrepeat"…).</param>
    /// <returns>The songs, in order; none when the mix does not exist.</returns>
    IReadOnlyList<BaseItem> GetMixSongs(User user, string mixId);

    /// <summary>
    /// Gets the smart lists of a user with what their rules choose now; the first time, four examples.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The lists.</returns>
    IReadOnlyList<MusicSmartListInfo> GetSmartLists(User user);

    /// <summary>
    /// Saves a smart list of a user: a new one when its id is not one of theirs.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="list">The list.</param>
    /// <returns>The list saved.</returns>
    MusicSmartList SaveSmartList(User user, MusicSmartList list);

    /// <summary>
    /// Deletes a smart list of a user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="listId">The list.</param>
    /// <returns>Whether it existed.</returns>
    bool DeleteSmartList(User user, Guid listId);

    /// <summary>
    /// Gets the songs a smart list of a user chooses now, that the user can see.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="listId">The list.</param>
    /// <returns>The songs, in order; null when the list does not exist.</returns>
    IReadOnlyList<BaseItem>? GetSmartListSongs(User user, Guid listId);

    /// <summary>
    /// Gets the most played songs of an artist on the server (the plays of every user added up) that the user can
    /// see; when nobody played the artist yet, the songs of their newest releases.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="artistId">The artist.</param>
    /// <param name="limit">How many songs.</param>
    /// <returns>The songs with their plays, the most played first.</returns>
    IReadOnlyList<(BaseItem Song, int Plays)> GetPopular(User user, Guid artistId, int limit);

    /// <summary>
    /// Gets the year of a listener in music: the songs they played last that year, with how many times they played
    /// each (Jellyfin keeps one count per song, from the first time it was played).
    /// </summary>
    /// <param name="user">The listener.</param>
    /// <param name="year">The year.</param>
    /// <param name="top">How many in each list of the most played.</param>
    /// <returns>The summary of the year.</returns>
    YearSummary GetYear(User user, int year, int top);

    /// <summary>
    /// Gets the analysis of a song.
    /// </summary>
    /// <param name="itemId">The song.</param>
    /// <returns>The analysis, or null if it was not analyzed yet.</returns>
    MusicAnalysis? GetAnalysis(Guid itemId);

    /// <summary>
    /// Finds the video file that goes with a song, in the same folder.
    /// </summary>
    /// <param name="song">The song.</param>
    /// <returns>The path of the video, or null.</returns>
    string? FindVideo(Audio song);
}

/// <summary>
/// A mood with songs.
/// </summary>
/// <param name="Key">The key of the mood.</param>
/// <param name="Count">How many songs fit it.</param>
public sealed record MusicMood(string Key, int Count);

/// <summary>
/// What the analyzer knows of a song.
/// </summary>
/// <param name="Energy">From 0 (calm) to 1 (intense).</param>
/// <param name="Positivity">From 0 (sad) to 1 (happy).</param>
/// <param name="Mood">The key of its closest mood.</param>
/// <param name="Genres">Its genres.</param>
/// <param name="Year">Its year.</param>
/// <param name="Audio">What was measured in its sound, if it was listened to.</param>
public sealed record MusicAnalysis(double Energy, double Positivity, string Mood, IReadOnlyList<string> Genres, int? Year, MusicAudioFeatures? Audio = null);
