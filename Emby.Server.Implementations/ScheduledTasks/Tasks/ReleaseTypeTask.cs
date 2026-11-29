using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;
using MediaBrowser.Providers.Music;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Tells, for the albums that were in the library before releases were classified, whether each one is an album,
/// a single, an EP, a compilation, a live recording or remixes. New albums are classified when they are scanned.
/// </summary>
public class ReleaseTypeTask : IScheduledTask
{
    // Saved by small batches: what is classified stays even if the task stops, and each write is short
    private const int SaveEvery = 100;

    private readonly IItemPersistenceService _persistenceService;
    private readonly ILibraryManager _libraryManager;
    private readonly ILocalizationManager _localization;
    private readonly ILogger<ReleaseTypeTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReleaseTypeTask"/> class.
    /// </summary>
    /// <param name="persistenceService">Instance of the <see cref="IItemPersistenceService"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="localizationManager">Instance of the <see cref="ILocalizationManager"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{ReleaseTypeTask}"/> interface.</param>
    public ReleaseTypeTask(
        IItemPersistenceService persistenceService,
        ILibraryManager libraryManager,
        ILocalizationManager localizationManager,
        ILogger<ReleaseTypeTask> logger)
    {
        _persistenceService = persistenceService;
        _libraryManager = libraryManager;
        _localization = localizationManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => _localization.GetLocalizedString("TaskReleaseTypes");

    /// <inheritdoc />
    public string Description => _localization.GetLocalizedString("TaskReleaseTypesDescription");

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc />
    public string Key => "ReleaseTypes";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // The ones not classified yet are listed with the albums
        var albums = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.MusicAlbum],
                Recursive = true,
                ReleaseTypes = [ReleaseType.Album]
            })
            .OfType<MusicAlbum>()
            .Where(a => a.ReleaseType is null)
            .ToList();

        _logger.LogInformation("Classifying the kind of release of {Count} music albums", albums.Count);

        var toSave = new Dictionary<Guid, ReleaseType>();
        for (var i = 0; i < albums.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var album = albums[i];
            var songs = album.Tracks.ToList();
            if (songs.Count > 0)
            {
                // Also the album in memory, which is what the API answers with
                album.ReleaseType = ReleaseTypeTagReader.ClassifyAlbum(album, songs, _logger);
                toSave[album.Id] = album.ReleaseType.Value;
            }

            if (toSave.Count >= SaveEvery)
            {
                _persistenceService.SaveReleaseTypes(toSave);
                toSave.Clear();
            }

            progress.Report(100.0 * (i + 1) / albums.Count);
        }

        if (toSave.Count > 0)
        {
            _persistenceService.SaveReleaseTypes(toSave);
        }

        progress.Report(100);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        // Right after updating, and every day for whatever a scan left out
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(24).Ticks
        };
    }
}
