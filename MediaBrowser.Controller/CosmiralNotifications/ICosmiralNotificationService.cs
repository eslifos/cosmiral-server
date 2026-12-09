using System;
using System.Collections.Generic;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.CosmiralNotifications;

namespace MediaBrowser.Controller.CosmiralNotifications;

/// <summary>
/// The Cosmiral notification center: new content for everyone, first sign-ins and new devices for administrators.
/// </summary>
public interface ICosmiralNotificationService
{
    /// <summary>
    /// Records a sign-in: notifies the administrators when it is the first one of the user, or the first one
    /// from that device.
    /// </summary>
    /// <param name="userId">The user id.</param>
    /// <param name="userName">The user name.</param>
    /// <param name="deviceId">The device id.</param>
    /// <param name="deviceName">The device name.</param>
    /// <param name="client">The app.</param>
    void RegisterLogin(Guid userId, string userName, string deviceId, string? deviceName, string? client);

    /// <summary>
    /// Records new titles of the library as one notification.
    /// </summary>
    /// <param name="items">The new movies, series, episodes, albums or books.</param>
    void AddNewContent(IReadOnlyList<BaseItem> items);

    /// <summary>
    /// Tells the administrators that a new version of Cosmiral was published.
    /// </summary>
    /// <param name="version">The new version.</param>
    void AddNewVersion(string version);

    /// <summary>
    /// Gets the notifications of a user: only the titles they can see, and sign-ins only for administrators.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="limit">Maximum notifications.</param>
    /// <returns>The notifications, newest first.</returns>
    CosmiralNotificationFeed GetFeed(User user, int limit);

    /// <summary>
    /// Marks every notification of the user as seen.
    /// </summary>
    /// <param name="user">The user.</param>
    void MarkRead(User user);
}
