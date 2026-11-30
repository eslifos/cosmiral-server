using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// Live radio on the internet: the stations of radio-browser.info, the favorites of each user, and their sound and
/// logo opened by the server (the devices never reach the stations, so they play like any song of the server).
/// </summary>
public interface ILiveRadioService
{
    /// <summary>
    /// Searches the stations that work, the most listened first.
    /// </summary>
    /// <param name="countryCode">The two letters of a country, if any.</param>
    /// <param name="tag">A genre or topic, if any.</param>
    /// <param name="name">Part of the name, if any.</param>
    /// <param name="limit">How many.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stations; none when the directory cannot be reached.</returns>
    Task<IReadOnlyList<LiveStation>> SearchAsync(string? countryCode, string? tag, string? name, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a station by its id: one seen in a search, a favorite, or else asked to the directory.
    /// </summary>
    /// <param name="id">The id of the station.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The station, or null.</returns>
    Task<LiveStation?> GetAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the favorite stations of a user, the last saved first.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>The stations.</returns>
    IReadOnlyList<LiveStation> GetFavorites(Guid userId);

    /// <summary>
    /// Saves a station among the favorites of a user.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="id">The id of the station.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The station saved, or null when it does not exist.</returns>
    Task<LiveStation?> AddFavoriteAsync(Guid userId, string id, CancellationToken cancellationToken);

    /// <summary>
    /// Removes a station from the favorites of a user.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="id">The id of the station.</param>
    /// <returns>Whether it was a favorite.</returns>
    bool RemoveFavorite(Guid userId, string id);

    /// <summary>
    /// Opens an address of a station (its sound or its logo). Addresses of the home network are refused.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer, with its content still coming; the caller disposes it.</returns>
    Task<HttpResponseMessage> OpenAsync(string url, CancellationToken cancellationToken);

    /// <summary>
    /// Tells the directory that a station was played (radio-browser counts it to order the most listened).
    /// </summary>
    /// <param name="id">The id of the station.</param>
    void CountPlay(string id);
}
