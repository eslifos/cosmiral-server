using System;
using System.ComponentModel.DataAnnotations;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Attributes;
using Jellyfin.Api.Extensions;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.CosmiralDj;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.CosmiralDj;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// The DJ that talks between the songs of a radio (local language model and voice).
/// </summary>
[Route("Cosmiral/Dj")]
[Authorize]
public class CosmiralDjController : BaseJellyfinApiController
{
    private readonly ICosmiralDjService _dj;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralDjController"/> class.
    /// </summary>
    /// <param name="dj">The DJ.</param>
    /// <param name="userManager">The user manager.</param>
    public CosmiralDjController(ICosmiralDjService dj, IUserManager userManager)
    {
        _dj = dj;
        _userManager = userManager;
    }

    /// <summary>
    /// Gets whether the current user hears the DJ.
    /// </summary>
    /// <response code="200">The status.</response>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralDjStatus> GetStatus()
    {
        var user = _userManager.GetUserById(User.GetUserId());
        return user is null ? Unauthorized() : _dj.GetStatus(user);
    }

    /// <summary>
    /// Asks for a talk of the DJ: it is written and read while the songs before it play.
    /// </summary>
    /// <param name="request">What comes before and after it.</param>
    /// <response code="200">The talk.</response>
    /// <response code="403">The user does not hear the DJ.</response>
    /// <response code="429">Too many talks asked at once.</response>
    /// <returns>The talk.</returns>
    [HttpPost("Talks")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public ActionResult<CosmiralDjTalk> CreateTalk([FromBody, Required] CosmiralDjTalkRequest request)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        if (!_dj.GetStatus(user).Enabled)
        {
            return Forbid();
        }

        return _dj.CreateTalk(user, request) is { } talk ? talk : StatusCode(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Gets a talk: what the DJ says, once written.
    /// </summary>
    /// <param name="talkId">The id of the talk.</param>
    /// <response code="200">The talk.</response>
    /// <response code="404">Not a talk of the user.</response>
    /// <returns>The talk.</returns>
    [HttpGet("Talks/{talkId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<CosmiralDjTalk> GetTalk([FromRoute, Required] string talkId)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        return _dj.GetTalk(user, talkId) is { } talk ? talk : NotFound();
    }

    /// <summary>
    /// Gets the audio of a talk (the queue plays it like a song); waits for it a while, silence when no voice read it.
    /// </summary>
    /// <param name="talkId">The id of the talk.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The audio.</response>
    /// <response code="404">Not a talk of the user.</response>
    /// <returns>The audio.</returns>
    [HttpGet("Talks/{talkId}/Audio")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesFile("audio/*")]
    public async Task<ActionResult> GetAudio([FromRoute, Required] string talkId, CancellationToken cancellationToken)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        var audio = await _dj.GetAudioAsync(user, talkId, cancellationToken).ConfigureAwait(false);
        if (audio is not { } found)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=3600";
        return File(found.Audio, found.ContentType, enableRangeProcessing: true);
    }

    /// <summary>
    /// Gets the DJ settings.
    /// </summary>
    /// <response code="200">The settings.</response>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralDjOptions> GetSettings() => _dj.GetSettings();

    /// <summary>
    /// Saves the DJ settings.
    /// </summary>
    /// <param name="settings">The new settings.</param>
    /// <response code="200">The saved settings.</response>
    /// <returns>The saved settings.</returns>
    [HttpPost("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralDjOptions> SaveSettings([FromBody, Required] CosmiralDjOptions settings) => _dj.SaveSettings(settings);

    /// <summary>
    /// Writes and reads a talk now with the saved settings, saying what worked.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The result, with a talk to listen to.</response>
    /// <returns>The result.</returns>
    [HttpPost("Test")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<CosmiralDjTestResult>> Test(CancellationToken cancellationToken)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        return await _dj.TestAsync(user, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Looks for what the DJ uses (Ollama, a natural voice, Piper) and suggests the settings, without saving them.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">What was found.</response>
    /// <returns>What was found, with the settings suggested.</returns>
    [HttpPost("Setup/Detect")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public Task<CosmiralDjSetup> DetectSetup(CancellationToken cancellationToken) => _dj.DetectAsync(cancellationToken);

    /// <summary>
    /// Starts downloading a model into Ollama.
    /// </summary>
    /// <param name="request">The Ollama and the model.</param>
    /// <response code="200">The download started (or one was already going).</response>
    /// <returns>How the download goes.</returns>
    [HttpPost("Setup/Download")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<CosmiralDjDownload> StartDownload([FromBody, Required] CosmiralDjDownloadRequest request)
    {
        if (!Uri.TryCreate(request.OllamaUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(request.Model))
        {
            return BadRequest();
        }

        return _dj.StartDownload(request);
    }

    /// <summary>
    /// Gets how the download of a model into Ollama goes.
    /// </summary>
    /// <response code="200">How it goes.</response>
    /// <response code="204">None was asked for.</response>
    /// <returns>How it goes.</returns>
    [HttpGet("Setup/Download")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult<CosmiralDjDownload> GetDownload() => _dj.GetDownload() is { } download ? download : NoContent();
}
