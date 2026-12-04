using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.CosmiralNotifications;

/// <summary>
/// The notifications of a user, newest first.
/// </summary>
public class CosmiralNotificationFeed
{
    /// <summary>
    /// Gets or sets the notifications.
    /// </summary>
    public IReadOnlyList<CosmiralNotification> Items { get; set; } = Array.Empty<CosmiralNotification>();

    /// <summary>
    /// Gets or sets how many have not been seen.
    /// </summary>
    public int UnreadCount { get; set; }
}
