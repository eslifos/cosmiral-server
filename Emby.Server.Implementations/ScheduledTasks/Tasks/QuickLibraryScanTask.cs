using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using Emby.Server.Implementations.Library;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// The library scan of every few hours, without opening every file: the folders that changed since the last look
/// (their date and the names inside) are refreshed, which adds what is new and removes what is gone, and then the
/// post-scan tasks run (artists, genres, collections, statistics…). The full scan, which checks every file one by
/// one, runs once a week for files replaced under the same name; old metadata is refreshed a few items each night.
/// </summary>
public class QuickLibraryScanTask : IScheduledTask
{
    private readonly ILibraryManager _libraryManager;
    private readonly ScanNewFilesTask _newFiles;
    private readonly ILogger<QuickLibraryScanTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="QuickLibraryScanTask"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="appPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="newFilesLogger">The logger of the new files check.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{QuickLibraryScanTask}"/> interface.</param>
    /// <param name="namingOptions">The naming options (which file extensions are videos).</param>
    public QuickLibraryScanTask(
        ILibraryManager libraryManager,
        IFileSystem fileSystem,
        IApplicationPaths appPaths,
        ILogger<ScanNewFilesTask> newFilesLogger,
        ILogger<QuickLibraryScanTask> logger,
        NamingOptions namingOptions)
    {
        _libraryManager = libraryManager;
        _logger = logger;
        _newFiles = new ScanNewFilesTask(libraryManager, fileSystem, appPaths, newFilesLogger, namingOptions);
    }

    /// <inheritdoc />
    public string Name => "Escaneo rápido de bibliotecas";

    /// <inheritdoc />
    public string Description => "Agrega lo nuevo y quita lo borrado revisando solo las carpetas que cambiaron, y después actualiza artistas, géneros, colecciones y estadísticas. Tarda minutos; el escaneo completo, que revisa cada archivo, corre una vez por semana.";

    /// <inheritdoc />
    public string Category => "Biblioteca";

    /// <inheritdoc />
    public string Key => "QuickLibraryScan";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(12).Ticks
        };
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // The full scan does all of this and more
        if (_libraryManager.IsScanRunning)
        {
            _logger.LogInformation("Quick library scan skipped: the full library scan is running");
            progress.Report(100);
            return;
        }

        var start = Stopwatch.GetTimestamp();
        progress.Report(0);

        // Libraries added or removed in the settings
        await _libraryManager.ValidateTopLibraryFolders(cancellationToken).ConfigureAwait(false);
        progress.Report(5);

        var queued = await _newFiles
            .CheckAllLocationsAsync(new Progress<double>(p => progress.Report(5 + (p * 0.25))), cancellationToken)
            .ConfigureAwait(false);
        progress.Report(30);

        await ((LibraryManager)_libraryManager)
            .RunPostScanTasksAsync(new Progress<double>(p => progress.Report(30 + (p * 0.7))), cancellationToken)
            .ConfigureAwait(false);

        var elapsed = Stopwatch.GetElapsedTime(start);
        _logger.LogInformation(
            "Quick library scan: {Count} changed items queued for refresh, done after {Minutes} minute(s) and {Seconds} seconds",
            queued,
            Math.Truncate(elapsed.TotalMinutes),
            elapsed.Seconds);
        progress.Report(100);
    }
}
