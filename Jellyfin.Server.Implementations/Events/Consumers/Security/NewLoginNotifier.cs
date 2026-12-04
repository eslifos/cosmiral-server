using System;
using System.Threading.Tasks;
using MediaBrowser.Controller.CosmiralNotifications;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Events.Authentication;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Server.Implementations.Events.Consumers.Security
{
    /// <summary>
    /// Tells the administrators when a user signs in for the first time, or from a device they had not used before.
    /// </summary>
    public class NewLoginNotifier : IEventConsumer<AuthenticationResultEventArgs>
    {
        private readonly ICosmiralNotificationService _notifications;
        private readonly ILogger<NewLoginNotifier> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="NewLoginNotifier"/> class.
        /// </summary>
        /// <param name="notifications">The notification center.</param>
        /// <param name="logger">The logger.</param>
        public NewLoginNotifier(ICosmiralNotificationService notifications, ILogger<NewLoginNotifier> logger)
        {
            _notifications = notifications;
            _logger = logger;
        }

        /// <inheritdoc />
        public Task OnEvent(AuthenticationResultEventArgs eventArgs)
        {
            var user = eventArgs.User;
            var session = eventArgs.SessionInfo;
            if (user is null || session?.DeviceId is null)
            {
                return Task.CompletedTask;
            }

            try
            {
                _notifications.RegisterLogin(user.Id, user.Name ?? string.Empty, session.DeviceId, session.DeviceName, session.Client);
            }
            catch (Exception ex)
            {
                // A sign-in must never fail because of the notifications
                _logger.LogError(ex, "Could not record the sign-in notification");
            }

            return Task.CompletedTask;
        }
    }
}
