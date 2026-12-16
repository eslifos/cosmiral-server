using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Model.Home;

namespace MediaBrowser.Controller.Home;

/// <summary>
/// The home page: the part that is the same for everybody is prepared by a scheduled task and kept on
/// disk, so opening the home page costs the server almost nothing.
/// </summary>
public interface IHomeSnapshotService
{
    /// <summary>
    /// Prepares the shared part of the home page (banner, library blocks, upcoming, genres) and saves it.
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    Task BuildAsync(IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>
    /// Prepares the shared part again in the background (after a change that shows on it, like the top 10).
    /// </summary>
    void RequestBuild();

    /// <summary>
    /// Gets the prepared part of the home page, with only what the user can see.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The page.</returns>
    HomePageDto GetPage(User user);

    /// <summary>
    /// Gets the rows of the user: continue watching, next up, listening, favorites, music played, books.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The rows.</returns>
    HomePersonalDto GetPersonal(User user);

    /// <summary>
    /// Gets the prepared start page of one library (banner, what to watch today, rows, genres, upcoming).
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="libraryId">The library id.</param>
    /// <returns>The page.</returns>
    HomeLibraryPageDto GetLibraryPage(User user, Guid libraryId);

    /// <summary>
    /// Gets the rows of the user inside one library: continue watching, next up, listening, favorites.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="libraryId">The library id.</param>
    /// <returns>The rows.</returns>
    HomePersonalDto GetLibraryPersonal(User user, Guid libraryId);

    /// <summary>
    /// Takes an episode out of the "next up" row of the user, or puts it back (to undo). The series comes back by
    /// itself when another of its episodes is watched.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="itemId">The episode the row showed.</param>
    /// <param name="hidden">True to take it out.</param>
    void SetNextUpHidden(User user, Guid itemId, bool hidden);

    /// <summary>
    /// Gets the recommendations of the user inside one library of movies, series or both: titles of that library
    /// like the ones they watched last ("because you watched …") or liked.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="libraryId">The library id.</param>
    /// <param name="count">How many rows at most.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows (empty for other kinds of library or when nothing was watched or liked).</returns>
    Task<List<HomeShelf>> GetLibraryRecommendationsAsync(User user, Guid libraryId, int count, CancellationToken cancellationToken);
}
