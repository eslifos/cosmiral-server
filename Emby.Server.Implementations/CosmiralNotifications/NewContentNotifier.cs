using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.CosmiralNotifications;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralNotifications;

/// <summary>
/// Turns what a library scan adds into one "new content" notification: it waits until the scan stops adding titles
/// (or at most a few minutes), and an episode of a series that is new in the same batch is not listed on its own.
/// </summary>
public sealed class NewContentNotifier : IHostedService, IDisposable
{
    /// <summary>Quiet time after the last new title before notifying.</summary>
    public static readonly TimeSpan QuietTime = TimeSpan.FromMinutes(2);

    /// <summary>Longest wait since the first title of a batch.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly ICosmiralNotificationService _notifications;
    private readonly ILogger<NewContentNotifier> _logger;
    private readonly Lock _lock = new();
    private readonly List<BaseItem> _pending = new();
    private readonly Timer _timer;
    private DateTime? _firstPending;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewContentNotifier"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="notifications">The notification center.</param>
    /// <param name="logger">The logger.</param>
    public NewContentNotifier(ILibraryManager libraryManager, ICosmiralNotificationService notifications, ILogger<NewContentNotifier> logger)
    {
        _libraryManager = libraryManager;
        _notifications = notifications;
        _logger = logger;
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// Whether a new item is worth a notification: movies, series, episodes, albums and books that are real files
    /// (not missing episodes, trailers or extras).
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>True when it is notified.</returns>
    public static bool Qualifies(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsVirtualItem || item.ExtraType is not null)
        {
            return false;
        }

        return item is Movie or Series or Episode or MusicAlbum or Book or AudioBook;
    }

    /// <summary>
    /// The titles of a batch as notified: a new series hides its own new episodes.
    /// </summary>
    /// <param name="items">The new items, in the order they were added.</param>
    /// <returns>The titles to notify.</returns>
    public static IReadOnlyList<BaseItem> Group(IEnumerable<BaseItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.DistinctBy(i => i.Id).ToList();
        var newSeries = list.OfType<Series>().Select(s => s.Id).ToHashSet();
        return list
            .Where(i => i is not Episode episode || !newSeries.Contains(episode.SeriesId))
            .OrderBy(Order)
            .ThenBy(i => i is Episode e ? e.SeriesName : i.SortName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.ParentIndexNumber ?? 0)
            .ThenBy(i => i.IndexNumber ?? 0)
            .ToList();
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemAdded;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemAdded;
        Flush();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer.Dispose();
    }

    private static int Order(BaseItem item) => item switch
    {
        Movie => 0,
        Series => 1,
        Episode => 2,
        MusicAlbum => 3,
        _ => 4
    };

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is null || !Qualifies(e.Item))
        {
            return;
        }

        lock (_lock)
        {
            _pending.Add(e.Item);
            var now = DateTime.UtcNow;
            _firstPending ??= now;
            var due = _firstPending.Value + MaxWait - now;
            _timer.Change(due < QuietTime ? (due < TimeSpan.Zero ? TimeSpan.Zero : due) : QuietTime, Timeout.InfiniteTimeSpan);
        }
    }

    private void Flush()
    {
        List<BaseItem> batch;
        lock (_lock)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            batch = _pending.ToList();
            _pending.Clear();
            _firstPending = null;
        }

        try
        {
            _notifications.AddNewContent(Group(batch));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not record the new content notification");
        }
    }
}
