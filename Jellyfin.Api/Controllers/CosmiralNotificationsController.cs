using Jellyfin.Api.Extensions;
using MediaBrowser.Controller.CosmiralNotifications;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.CosmiralNotifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// The Cosmiral notification center of the signed-in user.
/// </summary>
[Route("Cosmiral/Notifications")]
[Authorize]
public class CosmiralNotificationsController : BaseJellyfinApiController
{
    private readonly ICosmiralNotificationService _notifications;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralNotificationsController"/> class.
    /// </summary>
    /// <param name="notifications">The notification center.</param>
    /// <param name="userManager">The user manager.</param>
    public CosmiralNotificationsController(ICosmiralNotificationService notifications, IUserManager userManager)
    {
        _notifications = notifications;
        _userManager = userManager;
    }

    /// <summary>
    /// Gets the notifications of the signed-in user, newest first.
    /// </summary>
    /// <param name="limit">Maximum notifications (1-100).</param>
    /// <response code="200">The notifications.</response>
    /// <returns>The notifications and how many are unread.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<CosmiralNotificationFeed> GetNotifications([FromQuery] int limit = 30)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        return _notifications.GetFeed(user, limit);
    }

    /// <summary>
    /// Marks every notification of the signed-in user as seen.
    /// </summary>
    /// <response code="204">Marked.</response>
    /// <returns>No content.</returns>
    [HttpPost("Read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult MarkRead()
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        _notifications.MarkRead(user);
        return NoContent();
    }
}
