using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// A light copy of the titles of every library (movies, shows, albums, books), kept in memory and on disk,
/// so the assistant can search the whole server without a database query per question.
/// </summary>
internal sealed class AssistantCatalog : IDisposable
{
    private const string FileName = "cosmiral-assistant-catalog.json";
    private const int OverviewLength = 400;

    private static readonly TimeSpan _maxAge = TimeSpan.FromHours(6);
    private static readonly TimeSpan _minRebuildGap = TimeSpan.FromMinutes(15);

    private readonly ILibraryManager _libraryManager;
    private readonly IApplicationPaths _paths;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _buildLock = new(1, 1);
    private readonly object _stateLock = new();

    private Snapshot? _snapshot;
    private bool _dirty;
    private bool _loadedFromDisk;
    private Task? _background;

    /// <summary>
    /// Initializes a new instance of the <see cref="AssistantCatalog"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="paths">The application paths.</param>
    /// <param name="logger">The logger.</param>
    public AssistantCatalog(ILibraryManager libraryManager, IApplicationPaths paths, ILogger logger)
    {
        _libraryManager = libraryManager;
        _paths = paths;
        _logger = logger;
        _libraryManager.ItemAdded += OnLibraryChanged;
        _libraryManager.ItemRemoved += OnLibraryChanged;
    }

    /// <summary>
    /// Gets the titles: the saved copy right away, rebuilt in the background when it is old or the libraries changed.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The titles.</returns>
    public async Task<IReadOnlyList<CatalogEntry>> GetAsync(CancellationToken cancellationToken)
    {
        LoadFromDisk();
        var snapshot = _snapshot;
        if (snapshot is null)
        {
            // Nothing saved yet: the first question waits for the first build
            await RebuildAsync(cancellationToken).ConfigureAwait(false);
            return _snapshot?.Entries ?? [];
        }

        var age = DateTime.UtcNow - snapshot.Built;
        if (age > _maxAge || (_dirty && age > _minRebuildGap))
        {
            lock (_stateLock)
            {
                if (_background is null || _background.IsCompleted)
                {
                    _background = Task.Run(() => RebuildAsync(CancellationToken.None), CancellationToken.None);
                }
            }
        }

        return snapshot.Entries;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _libraryManager.ItemAdded -= OnLibraryChanged;
        _libraryManager.ItemRemoved -= OnLibraryChanged;
        _buildLock.Dispose();
    }

    /// <summary>
    /// Lowercase and without accents, to compare what the user wrote with the titles.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text to compare.</returns>
    internal static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    internal static BaseItemKind[] KindsFor(CollectionType? type) => type switch
    {
        CollectionType.movies => [BaseItemKind.Movie],
        CollectionType.tvshows => [BaseItemKind.Series],
        CollectionType.music => [BaseItemKind.MusicAlbum],
        CollectionType.books => [BaseItemKind.Book, BaseItemKind.AudioBook],
        CollectionType.musicvideos => [BaseItemKind.MusicVideo],
        CollectionType.homevideos or CollectionType.photos => [],
        _ => [BaseItemKind.Movie, BaseItemKind.Series]
    };

    internal static CatalogEntry ToEntry(BaseItem item, Folder library)
    {
        var overview = item.Overview ?? string.Empty;
        if (overview.Length > OverviewLength)
        {
            overview = string.Concat(overview.AsSpan(0, OverviewLength), "…");
        }

        var entry = new CatalogEntry
        {
            Id = item.Id,
            Name = item.Name ?? string.Empty,
            OriginalTitle = string.Equals(item.OriginalTitle, item.Name, StringComparison.OrdinalIgnoreCase) ? null : item.OriginalTitle,
            Kind = item.GetBaseItemKind().ToString(),
            Year = item.ProductionYear,
            Genres = item.Genres ?? [],
            Tags = (item.Tags ?? []).Take(12).ToArray(),
            Studios = (item.Studios ?? []).Take(3).ToArray(),
            Rating = item.CommunityRating is { } r ? MathF.Round(r, 1) : null,
            OfficialRating = item.OfficialRating,
            Minutes = item.RunTimeTicks is { } ticks && ticks > 0 ? (int)Math.Round(TimeSpan.FromTicks(ticks).TotalMinutes) : null,
            Overview = overview,
            LibraryId = library.Id,
            LibraryName = library.Name ?? string.Empty,
            Added = item.DateCreated,
            Status = (item as Series)?.Status?.ToString()
        };
        entry.Prepare();
        return entry;
    }

    private static IEnumerable<CollectionFolder> Libraries(ILibraryManager libraryManager)
        => libraryManager.GetUserRootFolder().Children.OfType<CollectionFolder>()
            .Where(f => f.CollectionType is not (CollectionType.boxsets or CollectionType.playlists or CollectionType.livetv));

    private void OnLibraryChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is MediaBrowser.Controller.Entities.Movies.Movie or Series or MediaBrowser.Controller.Entities.Audio.MusicAlbum or Book or MusicVideo)
        {
            _dirty = true;
        }
    }

    private void LoadFromDisk()
    {
        if (_loadedFromDisk)
        {
            return;
        }

        lock (_stateLock)
        {
            if (_loadedFromDisk)
            {
                return;
            }

            _loadedFromDisk = true;
            var path = Path.Combine(_paths.DataPath, FileName);
            try
            {
                if (File.Exists(path))
                {
                    using var stream = File.OpenRead(path);
                    var saved = JsonSerializer.Deserialize<Snapshot>(stream);
                    if (saved is not null)
                    {
                        foreach (var entry in saved.Entries)
                        {
                            entry.Prepare();
                        }

                        _snapshot = saved;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "The saved assistant catalog could not be read; it will be built again");
            }
        }
    }

    private async Task RebuildAsync(CancellationToken cancellationToken)
    {
        await _buildLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_snapshot is { } current && !_dirty && DateTime.UtcNow - current.Built < _minRebuildGap)
            {
                return;
            }

            _dirty = false;
            var started = DateTime.UtcNow;
            var entries = new List<CatalogEntry>();
            foreach (var library in Libraries(_libraryManager))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var kinds = KindsFor(library.CollectionType);
                if (kinds.Length == 0)
                {
                    continue;
                }

                try
                {
                    var items = _libraryManager.GetItemList(new InternalItemsQuery
                    {
                        AncestorIds = [library.Id],
                        IncludeItemTypes = kinds,
                        Recursive = true,
                        IsVirtualItem = false,
                        DtoOptions = new DtoOptions(false)
                    });
                    entries.AddRange(items.Select(i => ToEntry(i, library)));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "The titles of {Library} could not be read for the assistant", library.Name);
                }
            }

            // A show that lives in two folders of the same library is one title
            var snapshot = new Snapshot { Built = DateTime.UtcNow, Entries = entries.DistinctBy(e => e.Id).ToList() };
            _snapshot = snapshot;
            _logger.LogInformation("Assistant catalog: {Count} titles in {Seconds:0.0} s", snapshot.Entries.Count, (DateTime.UtcNow - started).TotalSeconds);
            Save(snapshot);
        }
        finally
        {
            _buildLock.Release();
        }
    }

    private void Save(Snapshot snapshot)
    {
        var path = Path.Combine(_paths.DataPath, FileName);
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(_paths.DataPath);
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, snapshot);
            }

            File.Move(temp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The assistant catalog could not be saved");
        }
    }

    private sealed class Snapshot
    {
        public DateTime Built { get; set; }

        public List<CatalogEntry> Entries { get; set; } = [];
    }
}

/// <summary>
/// One title of the catalog.
/// </summary>
internal sealed class CatalogEntry
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? OriginalTitle { get; set; }

    public string Kind { get; set; } = string.Empty;

    public int? Year { get; set; }

    public string[] Genres { get; set; } = [];

    public string[] Tags { get; set; } = [];

    public string[] Studios { get; set; } = [];

    public float? Rating { get; set; }

    public string? OfficialRating { get; set; }

    public int? Minutes { get; set; }

    public string Overview { get; set; } = string.Empty;

    public Guid LibraryId { get; set; }

    public string LibraryName { get; set; } = string.Empty;

    public DateTime Added { get; set; }

    public string? Status { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string FoldedName { get; private set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public string FoldedLabels { get; private set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public string FoldedOverview { get; private set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    public HashSet<string> FoldedGenres { get; private set; } = [];

    /// <summary>
    /// Prepares the text used to search.
    /// </summary>
    public void Prepare()
    {
        FoldedName = AssistantCatalog.Fold(Name + " " + OriginalTitle);
        FoldedLabels = AssistantCatalog.Fold(string.Join(' ', Genres.Concat(Tags).Concat(Studios)));
        FoldedOverview = AssistantCatalog.Fold(Overview);
        FoldedGenres = Genres.Select(AssistantCatalog.Fold).ToHashSet();
    }
}
