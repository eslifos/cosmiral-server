using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Models.MusicHubDtos;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MusicHub;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// The search of songs by their lyrics: "the song that says…".
/// </summary>
[Route("MusicHub/Lyrics")]
[Authorize]
public class MusicLyricsSearchController : BaseJellyfinApiController
{
    private const int MaxLimit = 50;

    private readonly IMusicLyricsService _lyrics;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IDtoService _dtoService;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicLyricsSearchController"/> class.
    /// </summary>
    /// <param name="lyrics">The lyrics of the music section.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="dtoService">The item writer.</param>
    public MusicLyricsSearchController(IMusicLyricsService lyrics, IUserManager userManager, ILibraryManager libraryManager, IDtoService dtoService)
    {
        _lyrics = lyrics;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _dtoService = dtoService;
    }

    /// <summary>
    /// Finds songs by a piece of their lyrics, as it is remembered: without accents or signs, and with or without "the
    /// song that says" before. The songs where the words come together come first.
    /// </summary>
    /// <param name="query">The words.</param>
    /// <param name="limit">How many.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Songs returned; none when the words are too few.</response>
    /// <response code="401">No user.</response>
    /// <returns>The songs, with the line that has the words.</returns>
    [HttpGet("Search")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<MusicLyricsFound>>> Search([FromQuery, Required] string query, [FromQuery] int limit = 12, CancellationToken cancellationToken = default)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        limit = Math.Clamp(limit, 1, MaxLimit);

        // Songs the user cannot see are left out after the search, so it asks for some more
        var matches = await _lyrics.FindAsync(query, limit * 2, cancellationToken).ConfigureAwait(false);
        var found = matches
            .Select(m => (Match: m, Song: _libraryManager.GetItemById<Audio>(m.Id, user)))
            .Where(f => f.Song is not null)
            .Take(limit)
            .ToList();
        var items = _dtoService.GetBaseItemDtos(found.Select(f => (BaseItem)f.Song!).ToList(), new DtoOptions(false) { EnableImages = true }, user);
        IReadOnlyList<MusicLyricsFound> result = found.Select((f, i) => new MusicLyricsFound(items[i], f.Match.Line, f.Match.Exact)).ToList();
        return Ok(result);
    }
}
