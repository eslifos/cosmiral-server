using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Refreshes, a share each night, the items whose metadata is older than their library's refresh interval
/// (for example 30 days). The library scan used to do it, which made it last hours and refreshed everything
/// added in the same week all at once. Each night takes what is past the interval first and then what is halfway
/// there, so the refreshes spread over the month, and it stops after a few hours to carry on the next night.
/// </summary>
public class RefreshStaleMetadataTask : IScheduledTask
{
    /// <summary>A night's work at most, so it never overlaps the morning.</summary>
    private static readonly TimeSpan _timeBudget = TimeSpan.FromHours(3);

    /// <summary>The kinds of items the libraries refresh on their own (not folders, people or genres).</summary>
    private static readonly BaseItemKind[] _kinds =
    [
        BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode, BaseItemKind.MusicVideo,
        BaseItemKind.Video, BaseItemKind.MusicAlbum, BaseItemKind.MusicArtist, BaseItemKind.Audio, BaseItemKind.AudioBook,
        BaseItemKind.Book
    ];

    private readonly ILibraryManager _libraryManager;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<RefreshStaleMetadataTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RefreshStaleMetadataTask"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{RefreshStaleMetadataTask}"/> interface.</param>
    public RefreshStaleMetadataTask(ILibraryManager libraryManager, IFileSystem fileSystem, ILogger<RefreshStaleMetadataTask> logger)
    {
        _libraryManager = libraryManager;
        _fileSystem = fileSystem;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Actualizar información antigua";

    /// <inheritdoc />
    public string Description => "Cada noche actualiza desde internet una parte de lo que tiene la información más vieja, según el intervalo de actualización de cada biblioteca (por ejemplo, 30 días). Así el trabajo se reparte en el mes en lugar de hacerse todo en un escaneo.";

    /// <inheritdoc />
    public string Category => "Biblioteca";

    /// <inheritdoc />
    public string Key => "RefreshStaleMetadata";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(1).Ticks
        };
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var now = DateTime.UtcNow;

        // Each library with an interval, with its share for tonight
        var work = new List<(string Library, BaseItem Item, bool Due)>();
        foreach (var info in _libraryManager.GetVirtualFolders())
        {
            var interval = info.LibraryOptions?.AutomaticRefreshIntervalDays ?? 0;
            if (interval <= 0
                || !Guid.TryParse(info.ItemId, out var libraryId)
                || _libraryManager.GetItemById(libraryId) is not Folder library)
            {
                continue;
            }

            var total = _libraryManager.GetCount(Query(library, null, null));

            // A bit more than a night's part of the interval, so a backlog shrinks
            var quota = Math.Clamp((int)Math.Ceiling(total * 1.5 / interval), 50, 5000);

            // Past the interval first, then what is halfway there
            var due = _libraryManager.GetItemList(Query(library, now.AddDays(-interval), quota));
            var taken = due.Select(i => i.Id).ToHashSet();
            var early = due.Count < quota
                ? _libraryManager.GetItemList(Query(library, now.AddDays(-interval / 2.0), quota))
                    .Where(i => !taken.Contains(i.Id))
                    .Take(quota - due.Count)
                    .ToList()
                : [];

            work.AddRange(due.Select(i => (info.Name, i, true)));
            work.AddRange(early.Select(i => (info.Name, i, false)));

            if (due.Count + early.Count > 0)
            {
                _logger.LogInformation(
                    "Old metadata in {Library}: {Due} past the {Interval}-day interval and {Early} halfway there to refresh tonight, of {Total} items",
                    info.Name,
                    due.Count,
                    interval,
                    early.Count,
                    total);
            }
        }

        if (work.Count == 0)
        {
            progress.Report(100);
            return;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_timeBudget);

        var done = 0;
        var failed = 0;
        try
        {
            // A few at a time: each one asks the metadata providers and may read its file
            await Parallel.ForEachAsync(
                work,
                new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = budget.Token },
                async (entry, token) =>
                {
                    try
                    {
                        var options = new MetadataRefreshOptions(new DirectoryService(_fileSystem))
                        {
                            MetadataRefreshMode = MetadataRefreshMode.Default,
                            ImageRefreshMode = MetadataRefreshMode.Default,
                            RefreshAsDue = true
                        };
                        await entry.Item.RefreshMetadata(options, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failed);
                        _logger.LogWarning(ex, "Could not refresh old metadata of {Name} ({Library})", entry.Item.Name, entry.Library);
                    }

                    var count = Interlocked.Increment(ref done);
                    progress.Report(100.0 * count / work.Count);
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Out of time for tonight: the rest is still old, so it comes first tomorrow
            _logger.LogInformation("Old metadata: stopped after {Hours} hours, the rest goes on tomorrow night", _timeBudget.TotalHours);
        }

        var elapsed = Stopwatch.GetElapsedTime(start);
        _logger.LogInformation(
            "Old metadata: {Done} of {Total} items refreshed ({Failed} failed) after {Minutes} minute(s) and {Seconds} seconds",
            done,
            work.Count,
            failed,
            Math.Truncate(elapsed.TotalMinutes),
            elapsed.Seconds);
        progress.Report(100);
    }

    private static InternalItemsQuery Query(Folder library, DateTime? refreshedBefore, int? limit) => new()
    {
        AncestorIds = [library.Id],
        IncludeItemTypes = _kinds,
        IsVirtualItem = false,
        MaxDateLastRefreshed = refreshedBefore,
        Limit = limit,
        // The whole item: the refresh needs its provider ids, locked fields and images
        DtoOptions = new DtoOptions(true)
    };
}
