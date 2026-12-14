using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.CosmiralUpdates;

/// <summary>
/// How this server was installed, which says whether it can update itself from the control panel.
/// </summary>
public enum CosmiralInstallKind
{
    /// <summary>
    /// Not one of the Cosmiral packages (a build of the source code): no updates.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The Windows installer: the new installer is downloaded and run by the server.
    /// </summary>
    Windows = 1,

    /// <summary>
    /// The .deb package (Debian, Ubuntu): the new package is installed by the cosmiral-update service.
    /// </summary>
    Debian = 2,

    /// <summary>
    /// The Docker image: the container is updated from outside (docker compose pull, Watchtower).
    /// </summary>
    Docker = 3,

    /// <summary>
    /// The portable Linux folder: the new folder is downloaded by hand.
    /// </summary>
    Portable = 4
}

/// <summary>
/// Where an update is.
/// </summary>
public enum CosmiralUpdateState
{
    /// <summary>
    /// Nothing is being installed.
    /// </summary>
    Idle = 0,

    /// <summary>
    /// The new version is being downloaded.
    /// </summary>
    Downloading = 1,

    /// <summary>
    /// The new version is being installed: the server restarts by itself.
    /// </summary>
    Installing = 2,

    /// <summary>
    /// The last attempt failed (see <see cref="CosmiralUpdateInfo.Error"/>).
    /// </summary>
    Failed = 3
}

/// <summary>
/// The installed version of Cosmiral, the newest one published and how to install it.
/// </summary>
public class CosmiralUpdateInfo
{
    /// <summary>
    /// Gets or sets the installed version (12.4.0-13), or <c>null</c> when it is not known.
    /// </summary>
    public string? CurrentVersion { get; set; }

    /// <summary>
    /// Gets or sets the newest published version.
    /// </summary>
    public string? LatestVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the newest version is newer than the installed one.
    /// </summary>
    public bool UpdateAvailable { get; set; }

    /// <summary>
    /// Gets or sets the page of the newest version (notes and downloads).
    /// </summary>
    public string? ReleaseUrl { get; set; }

    /// <summary>
    /// Gets or sets the notes of the newest version (Markdown).
    /// </summary>
    public string? ReleaseNotes { get; set; }

    /// <summary>
    /// Gets or sets what changed in each version after the installed one, newest first.
    /// </summary>
    public IReadOnlyList<CosmiralReleaseChanges> Changes { get; set; } = [];

    /// <summary>
    /// Gets or sets when the newest version was published.
    /// </summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>
    /// Gets or sets when the server last looked for a new version.
    /// </summary>
    public DateTime? CheckedAt { get; set; }

    /// <summary>
    /// Gets or sets the reason the last look failed (no connection, GitHub not answering).
    /// </summary>
    public string? CheckError { get; set; }

    /// <summary>
    /// Gets or sets how this server was installed.
    /// </summary>
    public CosmiralInstallKind InstallKind { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the new version can be installed from the control panel.
    /// </summary>
    public bool CanInstall { get; set; }

    /// <summary>
    /// Gets or sets the file of the newest version for this kind of installation, to download it by hand.
    /// </summary>
    public string? DownloadUrl { get; set; }

    /// <summary>
    /// Gets or sets where the update is.
    /// </summary>
    public CosmiralUpdateState State { get; set; }

    /// <summary>
    /// Gets or sets how much was downloaded (0 to 100).
    /// </summary>
    public int Progress { get; set; }

    /// <summary>
    /// Gets or sets why the last attempt failed.
    /// </summary>
    public string? Error { get; set; }
}

/// <summary>
/// What changed in one version of Cosmiral.
/// </summary>
public class CosmiralReleaseChanges
{
    /// <summary>
    /// Gets or sets the version.
    /// </summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when it was published.
    /// </summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>
    /// Gets or sets the changes, one sentence each.
    /// </summary>
    public string[] Items { get; set; } = [];
}
