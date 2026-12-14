using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.CosmiralAssistant;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.CosmiralAssistant;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// The assistant that recommends titles of the server (Claude, Gemini or ChatGPT).
/// </summary>
[Route("Cosmiral/Assistant")]
[Authorize]
public class CosmiralAssistantController : BaseJellyfinApiController
{
    private readonly ICosmiralAssistantService _assistant;
    private readonly IUserManager _userManager;
    private readonly ILogger<CosmiralAssistantController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralAssistantController"/> class.
    /// </summary>
    /// <param name="assistant">The assistant.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="logger">The logger.</param>
    public CosmiralAssistantController(ICosmiralAssistantService assistant, IUserManager userManager, ILogger<CosmiralAssistantController> logger)
    {
        _assistant = assistant;
        _userManager = userManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets whether the current user can use the assistant.
    /// </summary>
    /// <response code="200">The status.</response>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralAssistantStatus> GetStatus()
    {
        var user = _userManager.GetUserById(User.GetUserId());
        return user is null ? Unauthorized() : _assistant.GetStatus(user);
    }

    /// <summary>
    /// Asks the assistant.
    /// </summary>
    /// <param name="request">The conversation and the library the user is in.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The answer.</response>
    /// <response code="403">The assistant is not enabled for the user.</response>
    /// <response code="429">The questions for today are used up, or the provider is busy.</response>
    /// <response code="424">The provider failed (key, model, refusal or not reachable).</response>
    /// <returns>The answer, or the error code.</returns>
    [HttpPost("Chat")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status424FailedDependency)]
    public async Task<ActionResult<CosmiralAssistantChatResponse>> Chat([FromBody] CosmiralAssistantChatRequest request, CancellationToken cancellationToken)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        try
        {
            return await _assistant.ChatAsync(user, request, cancellationToken).ConfigureAwait(false);
        }
        catch (CosmiralAssistantException ex)
        {
            var code = ex.Code;
            _logger.LogWarning("Assistant could not answer {User}: {Code} {Message}", user.Username, code, ex.Message);
            var status = code switch
            {
                "Disabled" => StatusCodes.Status403Forbidden,
                "Empty" => StatusCodes.Status400BadRequest,
                "DailyLimit" or "Limit" => StatusCodes.Status429TooManyRequests,
                // Not 502: the apps take 502 as "the server is down" (a proxy in front of it)
                _ => StatusCodes.Status424FailedDependency
            };
            return StatusCode(status, new { Code = code });
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Assistant could not reach the provider");
            return StatusCode(StatusCodes.Status424FailedDependency, new { Code = "Provider" });
        }
    }

    /// <summary>
    /// Gets the assistant settings (without the keys).
    /// </summary>
    /// <response code="200">The settings.</response>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralAssistantSettings> GetSettings() => _assistant.GetSettings();

    /// <summary>
    /// Saves the assistant settings.
    /// </summary>
    /// <param name="settings">The new settings; a null key keeps the saved one.</param>
    /// <response code="200">The saved settings.</response>
    /// <returns>The saved settings.</returns>
    [HttpPost("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralAssistantSettings> SaveSettings([FromBody] CosmiralAssistantSettings settings) => _assistant.SaveSettings(settings);

    /// <summary>
    /// Checks the saved key and model with a short question.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">Null code when it works, otherwise what failed.</response>
    /// <returns>The result.</returns>
    [HttpPost("Test")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> Test(CancellationToken cancellationToken)
    {
        var code = await _assistant.TestAsync(cancellationToken).ConfigureAwait(false);
        return new OkObjectResult(new { Code = code });
    }
}
