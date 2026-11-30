using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Attributes;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.MusicHubDtos;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MusicHub;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Live radio on the internet: stations of radio-browser.info by country, genre or name, the favorites of the user,
/// and their sound and logo through the server.
/// </summary>
[Route("MusicHub/LiveRadio")]
[Authorize]
public class LiveRadioController : BaseJellyfinApiController
{
    private const long MaxImageBytes = 2 * 1024 * 1024;

    private readonly ILiveRadioService _radio;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveRadioController"/> class.
    /// </summary>
    /// <param name="radio">The live radio.</param>
    /// <param name="userManager">The user manager.</param>
    public LiveRadioController(ILiveRadioService radio, IUserManager userManager)
    {
        _radio = radio;
        _userManager = userManager;
    }

    /// <summary>
    /// Searches the stations that work, the most listened first.
    /// </summary>
    /// <param name="countryCode">The two letters of a country.</param>
    /// <param name="tag">A genre or topic, in English as the directory writes it (rock, news).</param>
    /// <param name="name">Part of the name.</param>
    /// <param name="limit">How many.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Stations returned; none when the directory cannot be reached.</response>
    /// <returns>The stations.</returns>
    [HttpGet("Stations")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<LiveStationDto>>> Search(
        [FromQuery] string? countryCode,
        [FromQuery] string? tag,
        [FromQuery] string? name,
        [FromQuery] int limit = 40,
        CancellationToken cancellationToken = default)
    {
        var stations = await _radio.SearchAsync(countryCode, tag, name, limit, cancellationToken).ConfigureAwait(false);
        return Ok(Write(stations));
    }

    /// <summary>
    /// Gets the favorite stations of the user, the last saved first.
    /// </summary>
    /// <response code="200">Stations returned.</response>
    /// <returns>The stations.</returns>
    [HttpGet("Favorites")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<LiveStationDto>> GetFavorites()
        => Ok(Write(_radio.GetFavorites(User.GetUserId())));

    /// <summary>
    /// Saves a station among the favorites of the user.
    /// </summary>
    /// <param name="stationId">The station.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The station saved.</response>
    /// <response code="404">No such station.</response>
    /// <returns>The station.</returns>
    [HttpPost("Favorites/{stationId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LiveStationDto>> AddFavorite([FromRoute] string stationId, CancellationToken cancellationToken)
    {
        var station = await _radio.AddFavoriteAsync(User.GetUserId(), stationId, cancellationToken).ConfigureAwait(false);
        return station is null ? NotFound() : Ok(Write([station])[0]);
    }

    /// <summary>
    /// Removes a station from the favorites of the user.
    /// </summary>
    /// <param name="stationId">The station.</param>
    /// <response code="204">Removed.</response>
    /// <response code="404">It was not a favorite.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("Favorites/{stationId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult RemoveFavorite([FromRoute] string stationId)
        => _radio.RemoveFavorite(User.GetUserId(), stationId) ? NoContent() : NotFound();

    /// <summary>
    /// Gets the sound of a station, live, through the server.
    /// </summary>
    /// <param name="stationId">The station.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The sound, while the device listens.</response>
    /// <response code="403">The user may not play.</response>
    /// <response code="404">No such station.</response>
    /// <response code="502">The station does not answer.</response>
    /// <returns>The sound.</returns>
    [HttpGet("Stations/{stationId}/Stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesAudioFile]
    public async Task<ActionResult> GetStream([FromRoute] string stationId, CancellationToken cancellationToken)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null || !user.HasPermission(PermissionKind.EnableMediaPlayback))
        {
            return Forbid();
        }

        var station = await _radio.GetAsync(stationId, cancellationToken).ConfigureAwait(false);
        if (station is null)
        {
            return NotFound();
        }

        var response = await OpenAsync(station.StreamUrl, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        var type = response.Content.Headers.ContentType?.MediaType;
        if (type is null || !type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
        {
            type = station.Codec == "MP3" ? "audio/mpeg" : "audio/aac";
        }

        _radio.CountPlay(station.Id);
        Response.Headers.CacheControl = "no-store";
        var sound = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return new FileStreamResult(sound, type) { EnableRangeProcessing = false };
    }

    /// <summary>
    /// Gets the logo of a station through the server.
    /// </summary>
    /// <param name="stationId">The station.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The logo.</response>
    /// <response code="404">No such station, or it has no logo that works.</response>
    /// <returns>The logo.</returns>
    [HttpGet("Stations/{stationId}/Image")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesImageFile]
    public async Task<ActionResult> GetImage([FromRoute] string stationId, CancellationToken cancellationToken)
    {
        var station = await _radio.GetAsync(stationId, cancellationToken).ConfigureAwait(false);
        if (station?.ImageUrl is null)
        {
            return NotFound();
        }

        var response = await OpenAsync(station.ImageUrl, cancellationToken).ConfigureAwait(false);
        var type = response?.Content.Headers.ContentType?.MediaType;
        if (response is null || type is null || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            || response.Content.Headers.ContentLength > MaxImageBytes)
        {
            return NotFound();
        }

        var image = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (image.Length > MaxImageBytes)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=86400";
        return File(image, type);
    }

    /// <summary>Opens an address of a station; null when it does not answer well. The answer lives as long as the request.</summary>
    private async Task<HttpResponseMessage?> OpenAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _radio.OpenAsync(url, cancellationToken).ConfigureAwait(false);
            HttpContext.Response.RegisterForDispose(response);
            return response.IsSuccessStatusCode ? response : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    private IReadOnlyList<LiveStationDto> Write(IReadOnlyList<LiveStation> stations)
    {
        var favorites = _radio.GetFavorites(User.GetUserId()).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return stations
            .Select(s => new LiveStationDto(s.Id, s.Name, s.Country, s.CountryCode, s.Tags, s.Codec, s.Bitrate, s.ImageUrl is not null, favorites.Contains(s.Id)))
            .ToList();
    }
}
