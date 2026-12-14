using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.CosmiralNotifications;
using MediaBrowser.Controller.CosmiralUpdates;
using MediaBrowser.Model.CosmiralUpdates;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralUpdates;

/// <summary>
/// New versions of Cosmiral, from the releases of github.com/eslifos/cosmiral. The installed version is the
/// cosmiral-version.txt file the release workflow puts next to the server. Windows downloads the installer,
/// checks it against the published SHA256SUMS and runs it from a scheduled task (outside the service, which
/// the installer stops). The .deb package only asks for the version: a root service of the package downloads,
/// checks and installs it, so nothing written by the server's user is installed as root. Docker and the portable
/// folder download the Linux package into the data folder and stop with <see cref="SelfUpdateExitCode"/>: their
/// launcher (entrypoint.sh, start.sh) starts again with the newest of its own version and the downloaded one.
/// </summary>
public sealed partial class CosmiralUpdateService : ICosmiralUpdateService, IDisposable
{
    /// <summary>The repository whose releases are the versions of Cosmiral.</summary>
    public const string Repository = "eslifos/cosmiral";

    /// <summary>Where the .deb package asks its root service for an update (see cosmiral-update.path).</summary>
    public const string DebianRequestFolder = "/var/lib/cosmiral/update";

    /// <summary>Exit code that tells the launcher of Docker and the portable folder to start the new version.</summary>
    public const int SelfUpdateExitCode = 75;

    /// <summary>Set to 1 by the launchers that can start a version downloaded from the control panel.</summary>
    public const string SelfUpdateVariable = "COSMIRAL_SELF_UPDATE";

    private const string WindowsTaskName = "CosmiralActualizar";

    /// <summary>The heading of the list of changes in the notes of a release (written by the release workflow).</summary>
    private const string ChangesHeading = "## Novedades";

    /// <summary>How long an installation may take before it is taken as failed (the server did not restart).</summary>
    private static readonly TimeSpan _installTimeout = TimeSpan.FromMinutes(15);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IApplicationPaths _paths;
    private readonly ICosmiralNotificationService _notifications;
    private readonly ILogger<CosmiralUpdateService> _logger;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _checkLock = new(1, 1);
    private readonly string? _currentVersion;
    private readonly CosmiralInstallKind _installKind;

    private Release? _latest;
    private List<CosmiralReleaseChanges> _changes = [];
    private DateTime? _checkedAt;
    private string? _checkError;
    private CosmiralUpdateState _state;
    private int _progress;
    private string? _error;
    private DateTime _installStarted;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralUpdateService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="paths">The application paths.</param>
    /// <param name="notifications">The notification center (new version, for the administrators).</param>
    /// <param name="logger">The logger.</param>
    /// <param name="lifetime">The application lifetime, to stop when the launcher must start a new version.</param>
    public CosmiralUpdateService(
        IHttpClientFactory httpClientFactory,
        IApplicationPaths paths,
        ICosmiralNotificationService notifications,
        ILogger<CosmiralUpdateService> logger,
        IHostApplicationLifetime lifetime)
    {
        _lifetime = lifetime;
        _httpClientFactory = httpClientFactory;
        _paths = paths;
        _notifications = notifications;
        _logger = logger;
        _currentVersion = ReadCurrentVersion(AppContext.BaseDirectory);
        _installKind = DetectInstallKind(AppContext.BaseDirectory);
    }

    private string LastNotifiedPath => Path.Combine(_paths.DataPath, "cosmiral-update.json");

    private string WindowsDownloadFolder => Path.Combine(_paths.DataPath, "updates");

    /// <summary>Where Docker and the portable folder keep the versions installed from the control panel.</summary>
    private string LinuxAppFolder => Path.Combine(_paths.ProgramDataPath, "cosmiral-app");

    /// <summary>
    /// Compares two versions like 12.4.0-13.
    /// </summary>
    /// <param name="candidate">The version that may be newer (with or without a leading "v").</param>
    /// <param name="current">The installed version.</param>
    /// <returns><c>true</c> when <paramref name="candidate"/> is newer.</returns>
    public static bool IsNewer(string? candidate, string? current)
    {
        if (ParseVersion(candidate) is not { } a || ParseVersion(current) is not { } b)
        {
            return false;
        }

        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return a[i] > b[i];
            }
        }

        return false;
    }

    /// <summary>
    /// Reads a version like 12.4.0-13 (or v12.4.0-13).
    /// </summary>
    /// <param name="version">The text.</param>
    /// <returns>Its four numbers, or <c>null</c> when it is not a version.</returns>
    public static int[]? ParseVersion(string? version)
    {
        var match = VersionRegex().Match(version?.Trim() ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }

        return Enumerable.Range(1, 4).Select(i => int.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>
    /// Finds the checksum of a file in a SHA256SUMS list ("hash  name" or "hash *name" lines).
    /// </summary>
    /// <param name="sums">The list.</param>
    /// <param name="fileName">The file.</param>
    /// <returns>The checksum in lowercase, or <c>null</c> when the file is not listed.</returns>
    public static string? FindChecksum(string sums, string fileName)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].Trim().TrimStart('*') == fileName && parts[0].Length == 64)
            {
                return parts[0].ToLowerInvariant();
            }
        }

        return null;
    }

    /// <summary>
    /// The changes listed in the notes of a release: the list right under "## Novedades".
    /// </summary>
    /// <param name="notes">The notes of the release.</param>
    /// <returns>The changes, without the leading "- "; empty when the notes have none.</returns>
    public static IReadOnlyList<string> ParseChanges(string? notes)
    {
        var changes = new List<string>();
        var inside = false;
        foreach (var raw in (notes ?? string.Empty).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('#'))
            {
                inside = line.Trim() == ChangesHeading;
            }
            else if (inside && line.StartsWith("- ", StringComparison.Ordinal) && line.Length > 2)
            {
                changes.Add(line[2..].Trim());
            }
            else if (line.Trim().Length > 0)
            {
                // Any other paragraph ends the list
                inside = false;
            }
        }

        return changes;
    }

    /// <summary>
    /// Installs a downloaded Linux package as a version the launcher can start: extracts it beside the others,
    /// checks it is the expected version, marks it as the one to start and removes the older copies.
    /// </summary>
    /// <param name="package">The downloaded cosmiral-VERSION-linux-ARCH.tar.gz.</param>
    /// <param name="appFolder">The folder of the versions (cosmiral-app in the data folder).</param>
    /// <param name="version">The version the package must hold.</param>
    /// <param name="runningFolder">The folder of the version running now (kept).</param>
    internal static void InstallLinuxPackage(string package, string appFolder, string version, string runningFolder)
    {
        var versions = Path.Combine(appFolder, "versiones");
        Directory.CreateDirectory(versions);
        var temp = Path.Combine(versions, "." + version + ".tmp");
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, true);
        }

        Directory.CreateDirectory(temp);
        try
        {
            using (var file = File.OpenRead(package))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            {
                TarFile.ExtractToDirectory(gzip, temp, true);
            }

            // The package holds one folder, cosmiral-VERSION-linux-ARCH
            var content = File.Exists(Path.Combine(temp, "server", "cosmiral-version.txt"))
                ? temp
                : Directory.GetDirectories(temp).SingleOrDefault() ?? temp;
            var versionFile = Path.Combine(content, "server", "cosmiral-version.txt");
            if (!File.Exists(versionFile)
                || File.ReadAllText(versionFile).Trim().TrimStart('v') != version
                || !File.Exists(Path.Combine(content, "server", "jellyfin")))
            {
                throw new UpdateException("BadPackage");
            }

            var target = Path.Combine(versions, version);
            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }

            Directory.Move(content, target);
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, true);
            }
        }

        // The version to start, written last and in one step
        var marker = Path.Combine(appFolder, "actual");
        File.WriteAllText(marker + ".tmp", version + "\n");
        File.Move(marker + ".tmp", marker, true);

        // Older copies are not needed, except the one running now (the launcher may still go back to it)
        var running = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(runningFolder, "..")));
        foreach (var folder in Directory.EnumerateDirectories(versions))
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (Path.GetFileName(full) != version && full != running)
            {
                try
                {
                    Directory.Delete(full, true);
                }
                catch (IOException)
                {
                    // Removed on the next update
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _checkLock.Dispose();

    /// <inheritdoc />
    public CosmiralUpdateInfo GetInfo()
    {
        lock (_lock)
        {
            // Installing and still running long after: the installation did not finish
            if (_state == CosmiralUpdateState.Installing && DateTime.UtcNow - _installStarted > _installTimeout)
            {
                _state = CosmiralUpdateState.Failed;
                _error = "Timeout";
            }

            var latest = _latest;
            return new CosmiralUpdateInfo
            {
                CurrentVersion = _currentVersion,
                LatestVersion = latest?.Version,
                UpdateAvailable = IsNewer(latest?.Version, _currentVersion),
                ReleaseUrl = latest?.Url,
                ReleaseNotes = latest?.Notes,
                Changes = _changes,
                PublishedAt = latest?.PublishedAt,
                CheckedAt = _checkedAt,
                CheckError = _checkError,
                InstallKind = _installKind,
                CanInstall = CanInstall(),
                // Only a file for this system: never a page to look for it
                DownloadUrl = latest is null ? null : AssetFor(latest)?.Url,
                State = _state,
                Progress = _progress,
                Error = _error
            };
        }
    }

    /// <inheritdoc />
    public async Task<CosmiralUpdateInfo> CheckAsync(CancellationToken cancellationToken)
    {
        if (_currentVersion is null)
        {
            return GetInfo();
        }

        await _checkLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var releases = await GetReleasesAsync(cancellationToken).ConfigureAwait(false);
            var release = releases.OrderByDescending(r => r.Version, Comparer<string>.Create((a, b) => IsNewer(a, b) ? 1 : IsNewer(b, a) ? -1 : 0)).First();

            // What changed in every version after the installed one, newest first
            var changes = releases
                .Where(r => IsNewer(r.Version, _currentVersion))
                .OrderByDescending(r => r.Version, Comparer<string>.Create((a, b) => IsNewer(a, b) ? 1 : IsNewer(b, a) ? -1 : 0))
                .Select(r => new CosmiralReleaseChanges { Version = r.Version, PublishedAt = r.PublishedAt, Items = ParseChanges(r.Notes).ToArray() })
                .Where(c => c.Items.Length > 0)
                .ToList();
            lock (_lock)
            {
                _latest = release;
                _changes = changes;
                _checkedAt = DateTime.UtcNow;
                _checkError = null;
            }

            if (IsNewer(release.Version, _currentVersion) && ReadLastNotified() != release.Version)
            {
                _notifications.AddNewVersion(release.Version);
                WriteLastNotified(release.Version);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not look for a new version of Cosmiral");
            lock (_lock)
            {
                _checkedAt = DateTime.UtcNow;
                _checkError = ex.Message;
            }
        }
        finally
        {
            _checkLock.Release();
        }

        return GetInfo();
    }

    /// <inheritdoc />
    public async Task<CosmiralUpdateInfo> InstallAsync(CancellationToken cancellationToken)
    {
        Release release;
        lock (_lock)
        {
            if (_state is CosmiralUpdateState.Downloading or CosmiralUpdateState.Installing)
            {
                return GetInfo();
            }

            if (_latest is null || !IsNewer(_latest.Version, _currentVersion) || !CanInstall())
            {
                _state = CosmiralUpdateState.Failed;
                _error = "NotAvailable";
                return GetInfo();
            }

            release = _latest;
            _state = CosmiralUpdateState.Downloading;
            _progress = 0;
            _error = null;
        }

        _logger.LogInformation("Installing Cosmiral {Version} from the control panel", release.Version);
        try
        {
            if (_installKind == CosmiralInstallKind.Windows)
            {
                await InstallWindowsAsync(release, cancellationToken).ConfigureAwait(false);
            }
            else if (_installKind == CosmiralInstallKind.Debian)
            {
                await RequestDebianInstallAsync(release, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await InstallLinuxAsync(release, cancellationToken).ConfigureAwait(false);
            }

            lock (_lock)
            {
                _state = CosmiralUpdateState.Installing;
                _progress = 100;
                _installStarted = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cosmiral {Version} could not be installed", release.Version);
            lock (_lock)
            {
                _state = CosmiralUpdateState.Failed;
                _error = ex is UpdateException ? ex.Message : "Unexpected";
            }
        }

        return GetInfo();
    }

    /// <summary>
    /// How this server was installed, from where it runs.
    /// </summary>
    /// <param name="serverFolder">The folder of the server program.</param>
    /// <returns>The kind of installation.</returns>
    internal static CosmiralInstallKind DetectInstallKind(string serverFolder)
    {
        var app = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(serverFolder)) ?? string.Empty;
        if (OperatingSystem.IsWindows())
        {
            return File.Exists(Path.Combine(app, "CosmiralService.exe")) ? CosmiralInstallKind.Windows : CosmiralInstallKind.Unknown;
        }

        if (File.Exists("/.dockerenv") || File.Exists(Path.Combine(app, "entrypoint.sh")))
        {
            return CosmiralInstallKind.Docker;
        }

        if (File.Exists("/var/lib/dpkg/info/cosmiral.list") && app == "/opt/cosmiral")
        {
            return CosmiralInstallKind.Debian;
        }

        return File.Exists(Path.Combine(app, "start.sh")) ? CosmiralInstallKind.Portable : CosmiralInstallKind.Unknown;
    }

    private static string? ReadCurrentVersion(string serverFolder)
    {
        try
        {
            var path = Path.Combine(serverFolder, "cosmiral-version.txt");
            var text = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            return ParseVersion(text) is null ? null : text!.TrimStart('v');
        }
        catch (IOException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^v?(\d+)\.(\d+)\.(\d+)-(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();

    private bool CanInstall() => _currentVersion is not null && _installKind switch
    {
        CosmiralInstallKind.Windows => true,
        // Packages from before the control panel could install do not have the root service yet
        CosmiralInstallKind.Debian => File.Exists("/lib/systemd/system/cosmiral-update.path") && Directory.Exists(DebianRequestFolder),
        // Launchers from before the control panel could install do not start a downloaded version
        CosmiralInstallKind.Docker or CosmiralInstallKind.Portable => Environment.GetEnvironmentVariable(SelfUpdateVariable) == "1",
        _ => false
    };

    /// <summary>The file of a release for this kind of installation.</summary>
    private Asset? AssetFor(Release release)
    {
        var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "amd64";
        var name = _installKind switch
        {
            CosmiralInstallKind.Windows => $"cosmiral-{release.Version}-windows-x64-setup.exe",
            CosmiralInstallKind.Debian => $"cosmiral_{release.Version}_{arch}.deb",
            CosmiralInstallKind.Portable or CosmiralInstallKind.Docker => $"cosmiral-{release.Version}-linux-{arch}.tar.gz",
            _ => null
        };
        return name is null ? null : release.Assets.FirstOrDefault(a => a.Name == name);
    }

    /// <summary>The published versions (the newest 30), to know the latest one and what changed since the installed one.</summary>
    private async Task<List<Release>> GetReleasesAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases?per_page=30");
        request.Headers.UserAgent.ParseAdd("Cosmiral/" + (_currentVersion ?? "0"));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _httpClientFactory.CreateClient(NamedClient.Default).SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var releases = new List<Release>();
            foreach (var root in json.RootElement.EnumerateArray())
            {
                var tag = root.TryGetProperty("tag_name", out var tagName) ? tagName.GetString() ?? string.Empty : string.Empty;
                var hidden = (root.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                    || (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean());
                if (!hidden && ParseVersion(tag) is not null)
                {
                    releases.Add(ReadRelease(root, tag));
                }
            }

            return releases.Count > 0 ? releases : throw new JsonException("No published versions");
        }
    }

    private static Release ReadRelease(JsonElement root, string tag)
    {
        var assets = new List<Asset>();
        if (root.TryGetProperty("assets", out var list))
        {
            foreach (var asset in list.EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() is { } name && asset.GetProperty("browser_download_url").GetString() is { } url)
                {
                    assets.Add(new Asset(name, url));
                }
            }
        }

        return new Release(
            tag.TrimStart('v'),
            root.TryGetProperty("html_url", out var html) ? html.GetString() : null,
            root.TryGetProperty("body", out var body) ? body.GetString() : null,
            root.TryGetProperty("published_at", out var date) && date.TryGetDateTime(out var published) ? published.ToUniversalTime() : null,
            assets);
    }

    /// <summary>Downloads a file of a release into a folder, showing the progress, and checks it against SHA256SUMS.</summary>
    private async Task<string> DownloadVerifiedAsync(Release release, Asset asset, string folder, CancellationToken cancellationToken)
    {
        var sums = release.Assets.FirstOrDefault(a => a.Name == "SHA256SUMS") ?? throw new UpdateException("NoChecksum");
        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        var expected = FindChecksum(await client.GetStringAsync(sums.Url, cancellationToken).ConfigureAwait(false), asset.Name)
            ?? throw new UpdateException("NoChecksum");

        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder))
        {
            File.Delete(old);
        }

        var path = Path.Combine(folder, asset.Name);
        using (var response = await client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                await using (output.ConfigureAwait(false))
                {
                    var buffer = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        done += read;
                        if (total > 0)
                        {
                            lock (_lock)
                            {
                                _progress = (int)(done * 99 / total);
                            }
                        }
                    }
                }
            }
        }

        string actual;
        var file = File.OpenRead(path);
        await using (file.ConfigureAwait(false))
        {
            actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
        }

        if (actual != expected)
        {
            File.Delete(path);
            throw new UpdateException("ChecksumMismatch");
        }

        return path;
    }

    private async Task InstallLinuxAsync(Release release, CancellationToken cancellationToken)
    {
        var asset = AssetFor(release) ?? throw new UpdateException("NoFile");
        var downloads = Path.Combine(LinuxAppFolder, "descargas");
        var package = await DownloadVerifiedAsync(release, asset, downloads, cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => InstallLinuxPackage(package, LinuxAppFolder, release.Version, AppContext.BaseDirectory), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(package);
        }

        // A moment for the control panel to hear that it is installing; then the launcher starts the new version
        _logger.LogInformation("Cosmiral {Version} is ready; restarting into it", release.Version);
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Environment.ExitCode = SelfUpdateExitCode;
            _lifetime.StopApplication();
        }, CancellationToken.None);
    }

    private async Task InstallWindowsAsync(Release release, CancellationToken cancellationToken)
    {
        var asset = AssetFor(release) ?? throw new UpdateException("NoFile");
        var installer = await DownloadVerifiedAsync(release, asset, WindowsDownloadFolder, cancellationToken).ConfigureAwait(false);

        // The installer stops this service: it runs from a scheduled task, outside the service's processes
        var script = Path.Combine(WindowsDownloadFolder, "instalar.cmd");
        var log = Path.Combine(WindowsDownloadFolder, "instalacion.log");
        await File.WriteAllTextAsync(
            script,
            "@echo off\r\n"
            + $"\"{installer}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG=\"{log}\"\r\n"
            + $"schtasks /Delete /TN {WindowsTaskName} /F\r\n",
            Encoding.ASCII,
            cancellationToken).ConfigureAwait(false);

        await RunAsync("schtasks", ["/Create", "/F", "/TN", WindowsTaskName, "/RU", "SYSTEM", "/RL", "HIGHEST", "/SC", "ONCE", "/ST", "23:59", "/TR", $"\"{script}\""], cancellationToken).ConfigureAwait(false);
        await RunAsync("schtasks", ["/Run", "/TN", WindowsTaskName], cancellationToken).ConfigureAwait(false);
    }

    private static async Task RequestDebianInstallAsync(Release release, CancellationToken cancellationToken)
    {
        // Only the version number: the root service downloads and checks the package itself
        await File.WriteAllTextAsync(Path.Combine(DebianRequestFolder, "solicitud"), release.Version + "\n", cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAsync(string program, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new UpdateException("TaskFailed");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false)
            + await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            _logger.LogError("{Program} failed ({Code}): {Output}", program, process.ExitCode, output);
            throw new UpdateException("TaskFailed");
        }
    }

    private string? ReadLastNotified()
    {
        try
        {
            return File.Exists(LastNotifiedPath) ? JsonSerializer.Deserialize<string>(File.ReadAllText(LastNotifiedPath)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private void WriteLastNotified(string version)
    {
        try
        {
            File.WriteAllText(LastNotifiedPath, JsonSerializer.Serialize(version));
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not remember the notified version");
        }
    }

    private sealed record Asset(string Name, string Url);

    private sealed record Release(string Version, string? Url, string? Notes, DateTime? PublishedAt, IReadOnlyList<Asset> Assets);

    /// <summary>A failure with a code the control panel explains (NoFile, NoChecksum, ChecksumMismatch, TaskFailed, BadPackage).</summary>
    internal sealed class UpdateException : Exception
    {
        public UpdateException(string code)
            : base(code)
        {
        }
    }
}
