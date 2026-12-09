using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.CosmiralUpdates;
using MediaBrowser.Model.CosmiralUpdates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// New versions of Cosmiral for the control panel: what is installed, what was published and installing it.
/// </summary>
[Route("Cosmiral/Update")]
[Authorize(Policy = Policies.RequiresElevation)]
public class CosmiralUpdateController : BaseJellyfinApiController
{
    private readonly ICosmiralUpdateService _updates;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralUpdateController"/> class.
    /// </summary>
    /// <param name="updates">The update service.</param>
    public CosmiralUpdateController(ICosmiralUpdateService updates)
    {
        _updates = updates;
    }

    /// <summary>
    /// Gets the installed version, the newest one published and the state of the update.
    /// </summary>
    /// <response code="200">The versions.</response>
    /// <returns>The versions and the state of the update.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CosmiralUpdateInfo> GetUpdate() => _updates.GetInfo();

    /// <summary>
    /// Looks for a new version now.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <response code="200">The versions.</response>
    /// <returns>The versions and the state of the update.</returns>
    [HttpPost("Check")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<CosmiralUpdateInfo>> CheckUpdate(CancellationToken cancellationToken)
        => await _updates.CheckAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Downloads and installs the newest version; the server restarts by itself when it is done.
    /// </summary>
    /// <response code="200">The state of the update.</response>
    /// <returns>The state of the update.</returns>
    [HttpPost("Install")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<CosmiralUpdateInfo>> InstallUpdate()
        // Not cancelled when the page that asked closes: the download goes on
        => await _updates.InstallAsync(CancellationToken.None).ConfigureAwait(false);
}
