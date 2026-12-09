namespace MediaBrowser.Model.CosmiralNotifications;

/// <summary>
/// What a Cosmiral notification is about.
/// </summary>
public enum CosmiralNotificationType
{
    /// <summary>
    /// New movies, series, episodes, albums or books (for everyone who can see them).
    /// </summary>
    NewContent = 0,

    /// <summary>
    /// A user signed in for the first time (for administrators).
    /// </summary>
    FirstLogin = 1,

    /// <summary>
    /// A user signed in from a device they had not used before (for administrators).
    /// </summary>
    NewDevice = 2,

    /// <summary>
    /// A new version of Cosmiral was published (for administrators).
    /// </summary>
    NewVersion = 3
}
