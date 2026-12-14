using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Imdb;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.CosmiralAssistant;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// The tools of one question: they search only what this user is allowed to see.
/// </summary>
internal sealed class AssistantSession
{
    private const int MaxResults = 25;
    private const int MaxRecommendations = 12;

    private static readonly JsonSerializerOptions _json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private readonly User _user;
    private readonly IReadOnlyList<CatalogEntry> _catalog;
    private readonly Dictionary<Guid, CatalogEntry> _byId;
    private readonly HashSet<Guid> _libraries;
    private readonly Guid? _scope;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userData;
    private readonly ISimilarItemsManager _similar;
    private readonly IImdbRatingsService _imdb;
    private readonly ILogger _logger;
    private readonly Dictionary<Guid, bool> _visible = [];
    private readonly List<CosmiralAssistantRecommendation> _recommended = [];
    private Dictionary<Guid, int>? _watchedEpisodes;

    public AssistantSession(
        User user,
        IReadOnlyList<CatalogEntry> catalog,
        IEnumerable<Guid> libraries,
        Guid? scope,
        ILibraryManager libraryManager,
        IUserDataManager userData,
        ISimilarItemsManager similar,
        IImdbRatingsService imdb,
        ILogger logger)
    {
        _user = user;
        _libraries = libraries.ToHashSet();
        _catalog = catalog.Where(e => _libraries.Contains(e.LibraryId)).ToList();
        _byId = _catalog.ToDictionary(e => e.Id);
        _scope = scope is { } s && _libraries.Contains(s) ? s : null;
        _libraryManager = libraryManager;
        _userData = userData;
        _similar = similar;
        _imdb = imdb;
        _logger = logger;
    }

    /// <summary>
    /// Gets the titles the model chose to show, in order.
    /// </summary>
    public IReadOnlyList<CosmiralAssistantRecommendation> Recommended => _recommended;

    public static IReadOnlyList<AssistantTool> Tools { get; } =
    [
        new(
            "search_library",
            "Searches the titles of this server that the user can watch. Combine filters freely. Returns at most 25 titles with their id, "
                + "type, year, library, genres, rating, age rating, length, a short synopsis and whether the user already watched it. "
                + "Search several times with different filters when the first results do not fit.",
            new Dictionary<string, JsonElement>
            {
                ["text"] = Schema(new { type = "string", description = "Words to look for in the title, original title, genres, tags, studios and synopsis. Leave out to browse with the other filters." }),
                ["types"] = Schema(new { type = "array", items = new { type = "string", @enum = new[] { "Movie", "Series", "MusicAlbum", "Book", "AudioBook", "MusicVideo" } }, description = "Only these kinds of titles." }),
                ["libraries"] = Schema(new { type = "array", items = new { type = "string" }, description = "Only these libraries, by name. By default the library the user is in, or every library." }),
                ["genres"] = Schema(new { type = "array", items = new { type = "string" }, description = "At least one of these genres (as the server names them, e.g. Comedia, Drama, Animación, Science Fiction)." }),
                ["exclude_genres"] = Schema(new { type = "array", items = new { type = "string" }, description = "None of these genres." }),
                ["year_from"] = Schema(new { type = "integer" }),
                ["year_to"] = Schema(new { type = "integer" }),
                ["min_rating"] = Schema(new { type = "number", description = "Minimum community rating, 0 to 10." }),
                ["max_minutes"] = Schema(new { type = "integer", description = "Maximum length in minutes (movies) or per episode (shows)." }),
                ["unwatched_only"] = Schema(new { type = "boolean", description = "Only titles the user has not started." }),
                ["sort"] = Schema(new { type = "string", @enum = new[] { "relevance", "rating", "newest", "oldest", "recently_added", "random" }, description = "Order of the results. Default: relevance when there is text, otherwise rating." }),
                ["limit"] = Schema(new { type = "integer", description = "How many titles, 1 to 25 (default 12)." })
            },
            []),
        new(
            "get_viewing_history",
            "What the user watched lately, what is in progress, their favorites and the genres they watch most. Use it for personal recommendations.",
            new Dictionary<string, JsonElement>(),
            []),
        new(
            "get_title_details",
            "Full details of one title: synopsis, cast, directors, studios, tags, ratings (also IMDb), and what the user already watched of it.",
            new Dictionary<string, JsonElement> { ["id"] = Schema(new { type = "string", description = "The id of the title." }) },
            ["id"]),
        new(
            "find_similar",
            "Titles of this server similar to one title (by genres, cast, studios and tags).",
            new Dictionary<string, JsonElement>
            {
                ["id"] = Schema(new { type = "string", description = "The id of the title." }),
                ["limit"] = Schema(new { type = "integer", description = "How many, 1 to 25 (default 12)." })
            },
            ["id"]),
        new(
            "show_recommendations",
            "Shows the chosen titles to the user as cards they can open and play. Call it once, before your final answer, with the titles you recommend "
                + "in order of preference. Only ids returned by the other tools are valid.",
            new Dictionary<string, JsonElement>
            {
                ["items"] = Schema(new
                {
                    type = "array",
                    description = "1 to 12 titles.",
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            id = new { type = "string" },
                            reason = new { type = "string", description = "One short sentence, in the user's language, on why it fits what they asked." }
                        },
                        required = new[] { "id", "reason" }
                    }
                })
            },
            ["items"])
    ];

    /// <summary>
    /// Runs a tool the model asked for.
    /// </summary>
    /// <param name="name">The tool.</param>
    /// <param name="input">Its parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result as JSON.</returns>
    public async Task<string> RunAsync(string name, JsonElement input, CancellationToken cancellationToken)
    {
        try
        {
            object result = name switch
            {
                "search_library" => Search(input),
                "get_viewing_history" => History(),
                "get_title_details" => Details(input),
                "find_similar" => await SimilarAsync(input, cancellationToken).ConfigureAwait(false),
                "show_recommendations" => Show(input),
                _ => new { error = $"There is no tool called {name}." }
            };
            return JsonSerializer.Serialize(result, _json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Assistant tool {Tool} failed", name);
            return JsonSerializer.Serialize(new { error = "The tool failed; try other parameters." });
        }
    }

    /// <summary>
    /// The libraries the user can see, for the instructions.
    /// </summary>
    /// <returns>Name, kind of titles and how many.</returns>
    public IEnumerable<(Guid Id, string Name, string Kinds, int Count)> LibrarySummary()
        => _catalog.GroupBy(e => (e.LibraryId, e.LibraryName))
            .Select(g => (g.Key.LibraryId, g.Key.LibraryName, string.Join("/", g.Select(e => e.Kind).Distinct()), g.Count()));

    internal static IEnumerable<CatalogEntry> Filter(IEnumerable<CatalogEntry> entries, SearchFilter filter)
    {
        var query = entries;
        if (filter.Types.Count > 0)
        {
            query = query.Where(e => filter.Types.Contains(e.Kind));
        }

        if (filter.Genres.Count > 0)
        {
            query = query.Where(e => filter.Genres.Any(g => e.FoldedGenres.Any(eg => eg.Contains(g, StringComparison.Ordinal))));
        }

        if (filter.ExcludeGenres.Count > 0)
        {
            query = query.Where(e => !filter.ExcludeGenres.Any(g => e.FoldedGenres.Any(eg => eg.Contains(g, StringComparison.Ordinal))));
        }

        if (filter.YearFrom is { } from)
        {
            query = query.Where(e => e.Year >= from);
        }

        if (filter.YearTo is { } to)
        {
            query = query.Where(e => e.Year <= to);
        }

        if (filter.MinRating is { } min)
        {
            query = query.Where(e => e.Rating >= min);
        }

        if (filter.MaxMinutes is { } max)
        {
            query = query.Where(e => e.Minutes is null || e.Minutes <= max);
        }

        if (filter.Words.Count == 0)
        {
            return filter.Sort switch
            {
                "newest" => query.OrderByDescending(e => e.Year ?? 0),
                "oldest" => query.OrderBy(e => e.Year ?? int.MaxValue),
                "recently_added" => query.OrderByDescending(e => e.Added),
                "random" => query.OrderBy(_ => Random.Shared.Next()),
                _ => query.OrderByDescending(e => e.Rating ?? 0)
            };
        }

        // Every word somewhere; the title counts more than the labels, the labels more than the synopsis
        var scored = query
            .Select(e => (Entry: e, Score: Score(e, filter.Words)))
            .Where(x => x.Score > 0)
            .ToList();

        IEnumerable<(CatalogEntry Entry, int Score)> ordered = filter.Sort switch
        {
            "rating" => scored.OrderByDescending(x => x.Entry.Rating ?? 0),
            "newest" => scored.OrderByDescending(x => x.Entry.Year ?? 0),
            "oldest" => scored.OrderBy(x => x.Entry.Year ?? int.MaxValue),
            "recently_added" => scored.OrderByDescending(x => x.Entry.Added),
            "random" => scored.OrderBy(_ => Random.Shared.Next()),
            _ => scored.OrderByDescending(x => x.Score).ThenByDescending(x => x.Entry.Rating ?? 0)
        };
        return ordered.Select(x => x.Entry);
    }

    private static int Score(CatalogEntry entry, IReadOnlyList<string> words)
    {
        var total = 0;
        foreach (var word in words)
        {
            var score = entry.FoldedName.Contains(word, StringComparison.Ordinal) ? 6
                : entry.FoldedLabels.Contains(word, StringComparison.Ordinal) ? 3
                : entry.FoldedOverview.Contains(word, StringComparison.Ordinal) ? 1
                : 0;
            if (score == 0)
            {
                return 0;
            }

            total += score;
        }

        return total;
    }

    private static JsonElement Schema(object schema) => JsonSerializer.SerializeToElement(schema);

    private static string? String(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static bool Bool(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static List<string> Strings(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Where(v => v.Length > 0).ToList()
            : [];

    private static int Limit(JsonElement input) => Math.Clamp((int)(Number(input, "limit") ?? 12), 1, MaxResults);

    private object Search(JsonElement input)
    {
        var libraryNames = Strings(input, "libraries").Select(AssistantCatalog.Fold).ToList();
        IEnumerable<CatalogEntry> pool = _catalog;
        if (libraryNames.Count > 0)
        {
            pool = pool.Where(e => libraryNames.Any(n => AssistantCatalog.Fold(e.LibraryName).Contains(n, StringComparison.Ordinal)));
        }
        else if (_scope is { } scope)
        {
            pool = pool.Where(e => e.LibraryId == scope);
        }

        var filter = new SearchFilter
        {
            Words = AssistantCatalog.Fold(String(input, "text")).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Types = Strings(input, "types").ToHashSet(StringComparer.OrdinalIgnoreCase),
            Genres = Strings(input, "genres").Select(AssistantCatalog.Fold).ToList(),
            ExcludeGenres = Strings(input, "exclude_genres").Select(AssistantCatalog.Fold).ToList(),
            YearFrom = (int?)Number(input, "year_from"),
            YearTo = (int?)Number(input, "year_to"),
            MinRating = Number(input, "min_rating"),
            MaxMinutes = (int?)Number(input, "max_minutes"),
            Sort = String(input, "sort")
        };

        var unwatchedOnly = Bool(input, "unwatched_only");
        var limit = Limit(input);
        var found = new List<object>();
        var matches = 0;
        foreach (var entry in Filter(pool, filter))
        {
            matches++;
            if (found.Count >= limit || !Visible(entry.Id))
            {
                continue;
            }

            var watched = Watched(entry);
            if (unwatchedOnly && watched is not null)
            {
                continue;
            }

            found.Add(Card(entry, watched));
        }

        return new { total_matches = matches, results = found };
    }

    private object History()
    {
        var played = _libraryManager.GetItemList(new InternalItemsQuery(_user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.MusicAlbum, BaseItemKind.Audio, BaseItemKind.AudioBook, BaseItemKind.Book, BaseItemKind.MusicVideo],
            IsPlayed = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
            Limit = 80,
            DtoOptions = new DtoOptions(false)
        });

        var recent = new List<object>();
        var seen = new HashSet<Guid>();
        var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in played)
        {
            var top = item switch
            {
                Episode episode => (BaseItem?)episode.Series,
                MediaBrowser.Controller.Entities.Audio.Audio song => song.AlbumEntity,
                _ => item
            };
            if (top is null || !_byId.TryGetValue(top.Id, out var entry) || !seen.Add(entry.Id))
            {
                continue;
            }

            foreach (var genre in entry.Genres)
            {
                genreCounts[genre] = genreCounts.GetValueOrDefault(genre) + 1;
            }

            if (recent.Count < 25)
            {
                var date = _userData.GetUserData(_user, item)?.LastPlayedDate;
                recent.Add(new { id = entry.Id, title = entry.Name, type = entry.Kind, year = entry.Year, library = entry.LibraryName, genres = entry.Genres, last_played = date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) });
            }
        }

        var inProgress = _libraryManager.GetItemList(new InternalItemsQuery(_user)
        {
            IsResumable = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
            Limit = 10,
            DtoOptions = new DtoOptions(false)
        }).Select(i => i is Episode e ? e.Series : i)
            .OfType<BaseItem>()
            .Where(i => _byId.ContainsKey(i.Id))
            .DistinctBy(i => i.Id)
            .Select(i => new { id = i.Id, title = i.Name })
            .ToList();

        var favorites = _libraryManager.GetItemList(new InternalItemsQuery(_user)
        {
            IsFavoriteOrLiked = true,
            Recursive = true,
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.MusicAlbum, BaseItemKind.Book, BaseItemKind.AudioBook],
            Limit = 25,
            DtoOptions = new DtoOptions(false)
        }).Where(i => _byId.ContainsKey(i.Id))
            .Select(i => new { id = i.Id, title = i.Name, type = i.GetBaseItemKind().ToString() })
            .ToList();

        return new
        {
            recently_watched = recent,
            in_progress = inProgress,
            favorites,
            top_genres = genreCounts.OrderByDescending(g => g.Value).Take(8).Select(g => g.Key).ToList()
        };
    }

    private object Details(JsonElement input)
    {
        if (!Guid.TryParse(String(input, "id"), out var id) || !_byId.TryGetValue(id, out var entry) || !Visible(id)
            || _libraryManager.GetItemById(id) is not { } item)
        {
            return new { error = "No title with that id; use an id returned by search_library." };
        }

        var people = _libraryManager.GetPeople(item);
        var imdb = _imdb.GetRating(item);
        return new
        {
            id,
            title = entry.Name,
            original_title = entry.OriginalTitle,
            type = entry.Kind,
            year = entry.Year,
            library = entry.LibraryName,
            genres = entry.Genres,
            tags = item.Tags?.Take(25).ToArray(),
            studios = item.Studios,
            rating = entry.Rating,
            critic_rating = item.CriticRating,
            imdb_rating = imdb?.Rating,
            age_rating = entry.OfficialRating,
            minutes = entry.Minutes,
            status = entry.Status,
            overview = item.Overview is { Length: > 1500 } o ? o[..1500] + "…" : item.Overview,
            directors = people.Where(p => p.Type == PersonKind.Director).Select(p => p.Name).Take(3).ToArray(),
            cast = people.Where(p => p.Type is PersonKind.Actor or PersonKind.GuestStar).Select(p => p.Name).Take(8).ToArray(),
            watched = Watched(entry)
        };
    }

    private async Task<object> SimilarAsync(JsonElement input, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(String(input, "id"), out var id) || !_byId.ContainsKey(id) || !Visible(id)
            || _libraryManager.GetItemById(id) is not { } item)
        {
            return new { error = "No title with that id; use an id returned by search_library." };
        }

        var limit = Limit(input);
        var similar = await _similar.GetSimilarItemsAsync(item, [], _user, new DtoOptions(false), limit * 2, null, cancellationToken).ConfigureAwait(false);
        return new
        {
            results = similar
                .Where(i => _byId.ContainsKey(i.Id) && Visible(i.Id))
                .Take(limit)
                .Select(i => Card(_byId[i.Id], Watched(_byId[i.Id])))
                .ToList()
        };
    }

    private object Show(JsonElement input)
    {
        var invalid = new List<string>();
        if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                var raw = String(item, "id");
                if (!Guid.TryParse(raw, out var id) || !_byId.ContainsKey(id) || !Visible(id))
                {
                    invalid.Add(raw ?? string.Empty);
                    continue;
                }

                if (_recommended.Count < MaxRecommendations && _recommended.All(r => r.Id != id))
                {
                    _recommended.Add(new CosmiralAssistantRecommendation { Id = id, Reason = String(item, "reason") ?? string.Empty });
                }
            }
        }

        return invalid.Count == 0
            ? new { shown = _recommended.Count }
            : new { shown = _recommended.Count, invalid_ids = invalid, note = "Those ids are not titles of this server; only use ids returned by the tools." };
    }

    private object Card(CatalogEntry entry, string? watched) => new
    {
        id = entry.Id,
        title = entry.Name,
        original_title = entry.OriginalTitle,
        type = entry.Kind,
        year = entry.Year,
        library = entry.LibraryName,
        genres = entry.Genres,
        rating = entry.Rating,
        age_rating = entry.OfficialRating,
        minutes = entry.Minutes,
        status = entry.Status,
        overview = entry.Overview.Length > 220 ? entry.Overview[..220] + "…" : entry.Overview,
        watched
    };

    /// <summary>Parental rating and library access of the user (remembered during the question).</summary>
    private bool Visible(Guid id)
    {
        if (!_visible.TryGetValue(id, out var visible))
        {
            visible = _libraryManager.GetItemById(id) is { } item && item.IsVisibleStandalone(_user);
            _visible[id] = visible;
        }

        return visible;
    }

    /// <summary>Null when the user never started it; otherwise what they watched.</summary>
    private string? Watched(CatalogEntry entry)
    {
        if (entry.Kind == nameof(BaseItemKind.Series))
        {
            _watchedEpisodes ??= _libraryManager.GetItemList(new InternalItemsQuery(_user)
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                IsPlayed = true,
                Recursive = true,
                DtoOptions = new DtoOptions(false)
            }).OfType<Episode>()
                .GroupBy(e => e.SeriesId)
                .ToDictionary(g => g.Key, g => g.Count());

            return _watchedEpisodes.TryGetValue(entry.Id, out var count) ? $"{count} episodes watched" : null;
        }

        if (_libraryManager.GetItemById(entry.Id) is not { } item)
        {
            return null;
        }

        var data = _userData.GetUserData(_user, item);
        return data switch
        {
            { Played: true } => "watched",
            { PlaybackPositionTicks: > 0 } => "in progress",
            _ => null
        };
    }

    internal sealed class SearchFilter
    {
        public List<string> Words { get; init; } = [];

        public HashSet<string> Types { get; init; } = [];

        public List<string> Genres { get; init; } = [];

        public List<string> ExcludeGenres { get; init; } = [];

        public int? YearFrom { get; init; }

        public int? YearTo { get; init; }

        public double? MinRating { get; init; }

        public int? MaxMinutes { get; init; }

        public string? Sort { get; init; }
    }
}
