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
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;
using MediaBrowser.Providers.Music;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Adds to the artists of the songs already in the library the guests of their titles ("Starstrukk (feat. Katy
/// Perry)"), so the page of each guest shows the song in "Appears on", and takes out the credits written in their
/// artists ("By Giuseppe Verdi - Il Volo &amp; Plácido Domingo" are Il Volo and Plácido Domingo). New songs get both
/// when they are scanned.
/// </summary>
public class FeaturedArtistsTask : IScheduledTask
{
    // Short writes: the server keeps answering while the task saves
    private const int SaveEvery = 50;

    // What the titles say before a guest
    private static readonly string[] _markers = ["feat", "ft.", "featuring", "(con ", "[con "];

    private readonly ILibraryManager _libraryManager;
    private readonly IItemPersistenceService _persistenceService;
    private readonly ILocalizationManager _localization;
    private readonly ILogger<FeaturedArtistsTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FeaturedArtistsTask"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="persistenceService">Instance of the <see cref="IItemPersistenceService"/> interface.</param>
    /// <param name="localization">Instance of the <see cref="ILocalizationManager"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{FeaturedArtistsTask}"/> interface.</param>
    public FeaturedArtistsTask(
        ILibraryManager libraryManager,
        IItemPersistenceService persistenceService,
        ILocalizationManager localization,
        ILogger<FeaturedArtistsTask> logger)
    {
        _libraryManager = libraryManager;
        _persistenceService = persistenceService;
        _localization = localization;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => _localization.GetLocalizedString("TaskFeaturedArtists");

    /// <inheritdoc />
    public string Description => _localization.GetLocalizedString("TaskFeaturedArtistsDescription");

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc />
    public string Key => "FeaturedArtists";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromDays(7).Ticks
        };
    }

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var songs = _markers
            .SelectMany(marker => _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Audio],
                NameContains = marker,
                Recursive = true,
                IsVirtualItem = false
            }))
            .Concat(CreditedSongs())
            .OfType<Audio>()
            .DistinctBy(s => s.Id)
            .ToList();

        var toSave = new List<BaseItem>();
        var guests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < songs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var song = songs[i];
            var artists = song.Artists ?? [];
            var performing = FeaturedArtists.WithoutCredits(artists, name => IsArtist(name, known));
            var withGuests = FeaturedArtists.AddFromTitle(performing, song.Name, name => IsArtist(name, known));
            if (!ReferenceEquals(withGuests, artists) && !song.IsLocked && !song.LockedFields.Contains(MediaBrowser.Model.Entities.MetadataField.Cast))
            {
                guests.UnionWith(withGuests.Where(name => !artists.Contains(name, StringComparer.OrdinalIgnoreCase)));
                song.Artists = withGuests;
                toSave.Add(song);
            }

            if (toSave.Count >= SaveEvery)
            {
                _persistenceService.SaveItems(toSave, cancellationToken);
                toSave.Clear();
            }

            progress.Report(90.0 * (i + 1) / songs.Count);
        }

        if (toSave.Count > 0)
        {
            _persistenceService.SaveItems(toSave, cancellationToken);
        }

        // Each guest gets its page (made the same way a scan makes the artists of the songs)
        foreach (var guest in guests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _libraryManager.GetArtist(guest);
        }

        _logger.LogInformation("Guest artists added to the songs that name them: {Guests} guests", guests.Count);
        progress.Report(100);
        return Task.CompletedTask;
    }

    // The songs of the artists named "By …": their credits are taken out
    private IEnumerable<BaseItem> CreditedSongs()
    {
        var credited = _libraryManager.GetItemIds(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.MusicArtist],
            NameStartsWith = "By "
        });
        return credited.Count == 0
            ? []
            : _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Audio],
                ArtistIds = [.. credited],
                Recursive = true,
                IsVirtualItem = false
            });
    }

    private bool IsArtist(string name, Dictionary<string, bool> known)
    {
        if (!known.TryGetValue(name, out var isArtist))
        {
            isArtist = _libraryManager.GetItemIds(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.MusicArtist],
                Name = name,
                Limit = 1
            }).Count > 0;
            known[name] = isArtist;
        }

        return isArtist;
    }
}
