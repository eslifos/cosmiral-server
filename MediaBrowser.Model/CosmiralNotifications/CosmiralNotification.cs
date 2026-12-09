using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.CosmiralNotifications;

/// <summary>
/// A notification of the Cosmiral notification center.
/// </summary>
public class CosmiralNotification
{
    /// <summary>
    /// Gets or sets the id (grows with time).
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets when it happened (UTC).
    /// </summary>
    public DateTime Date { get; set; }

    /// <summary>
    /// Gets or sets what happened.
    /// </summary>
    public CosmiralNotificationType Type { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user has not seen it yet.
    /// </summary>
    public bool Unread { get; set; }

    /// <summary>
    /// Gets or sets the user who signed in (sign-in notifications).
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Gets or sets the name of the user who signed in.
    /// </summary>
    public string? UserName { get; set; }

    /// <summary>
    /// Gets or sets the device used to sign in.
    /// </summary>
    public string? DeviceName { get; set; }

    /// <summary>
    /// Gets or sets the app used to sign in.
    /// </summary>
    public string? Client { get; set; }

    /// <summary>
    /// Gets or sets the new version (new version notifications).
    /// </summary>
    public string? Version { get; set; }

    /// <summary>
    /// Gets or sets the new titles (new content notifications), only those the user can see.
    /// </summary>
    public IReadOnlyList<CosmiralNotificationItem> Items { get; set; } = Array.Empty<CosmiralNotificationItem>();
}
