using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.CosmiralUpdates;

namespace MediaBrowser.Controller.CosmiralUpdates;

/// <summary>
/// New versions of Cosmiral: looks for them in the GitHub releases and installs them from the control panel
/// when the kind of installation allows it (Windows installer, .deb package).
/// </summary>
public interface ICosmiralUpdateService
{
    /// <summary>
    /// Gets what is known now (without asking GitHub).
    /// </summary>
    /// <returns>The versions and the state of the update.</returns>
    CosmiralUpdateInfo GetInfo();

    /// <summary>
    /// Looks for a new version in the GitHub releases; the administrators get a notification the first time.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The versions and the state of the update.</returns>
    Task<CosmiralUpdateInfo> CheckAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Starts installing the newest version: it is downloaded, checked against the published checksums and
    /// installed; the server restarts by itself when it is done.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state of the update.</returns>
    Task<CosmiralUpdateInfo> InstallAsync(CancellationToken cancellationToken);
}
