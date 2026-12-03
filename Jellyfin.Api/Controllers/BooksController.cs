using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Jellyfin.Api.Extensions;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Start screen of a library of books to read (EPUB, PDF, comics): carry on reading, the book and the author of the
/// day, the most read at home, the best rated, new books, sagas in order, authors, favorites and finished books.
/// One request with every section and the books they show.
/// </summary>
[Route("Books")]
[Authorize]
public class BooksController : BaseJellyfinApiController
{
    private const int RowLimit = 24;

    /// <summary>The reader saves where it is as a fraction of the book: 1 is the whole book.</summary>
    private const double WholeBookTicks = 10_000_000;

    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IImageProcessor _imageProcessor;

    /// <summary>
    /// Initializes a new instance of the <see cref="BooksController"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="imageProcessor">The image processor.</param>
    public BooksController(IUserManager userManager, ILibraryManager libraryManager, IUserDataManager userDataManager, IImageProcessor imageProcessor)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _imageProcessor = imageProcessor;
    }

    /// <summary>
    /// Gets the start screen of a library of books for the current user.
    /// </summary>
    /// <param name="libraryId">The library id.</param>
    /// <response code="200">Start screen returned.</response>
    /// <response code="404">Library not found.</response>
    /// <returns>The sections, as item ids in order, and the books they show.</returns>
    [HttpGet("{libraryId}/Home")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<BooksHomeDto> GetHome([FromRoute, Required] Guid libraryId)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        if (user is null)
        {
            return Unauthorized();
        }

        if (_libraryManager.GetItemById(libraryId) is not Folder library || !library.IsVisible(user))
        {
            return NotFound();
        }

        var items = library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Book],
            Recursive = true,
            IsVirtualItem = false,
            DtoOptions = new DtoOptions(false)
        });
        var authors = items.Count == 0
            ? new Dictionary<Guid, IReadOnlyList<string>>()
            : _libraryManager.GetPeopleNamesByItems(items.Select(i => i.Id).ToList(), [nameof(PersonKind.Author)]);

        // What this user is reading, and how many people at home read each book
        var mine = items.Count == 0 ? [] : _userDataManager.GetUserDataBatch(items, user);
        var readers = new Dictionary<Guid, int>();
        var loved = new Dictionary<Guid, int>();
        foreach (var someone in _userManager.GetUsers())
        {
            var data = someone.Id.Equals(user.Id) ? mine : _userDataManager.GetUserDataBatch(items, someone);
            foreach (var (itemId, userData) in data)
            {
                if (userData.Played || userData.PlaybackPositionTicks > 0)
                {
                    readers[itemId] = readers.GetValueOrDefault(itemId) + 1;
                }

                if (userData.IsFavorite)
                {
                    loved[itemId] = loved.GetValueOrDefault(itemId) + 1;
                }
            }
        }

        var books = items.Select(item =>
        {
            var userData = mine.GetValueOrDefault(item.Id);
            var finished = userData?.Played ?? false;
            var position = userData?.PlaybackPositionTicks ?? 0;
            return new Entry(item)
            {
                Authors = authors.GetValueOrDefault(item.Id) ?? [],
                Finished = finished,
                Progress = finished ? 1 : Math.Clamp(position / WholeBookTicks, 0, 1),
                PositionTicks = position,
                LastRead = userData?.LastPlayedDate,
                Favorite = userData?.IsFavorite ?? false,
                Readers = readers.GetValueOrDefault(item.Id),
                Loved = loved.GetValueOrDefault(item.Id)
            };
        }).ToList();

        var reading = books.Where(b => b is { Finished: false, Progress: > 0 }).OrderByDescending(b => b.LastRead).ToList();
        var unstarted = books.Where(b => !b.Finished && b.Progress == 0).ToList();
        Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(unstarted));

        // The book and the author of the day: the same all day, a different one tomorrow
        var day = DateOnly.FromDateTime(DateTime.Now).DayNumber;
        var candidates = books.Where(b => !b.Finished && b.HasCover && !string.IsNullOrEmpty(b.Item.Overview)).OrderBy(b => b.Item.Id).ToList();
        var bookOfTheDay = candidates.Count > 0 ? candidates[day % candidates.Count] : null;
        var authorShelves = Shelves(books, b => b.Authors, int.MaxValue);
        var authorOfTheDay = authorShelves.Count > 0 ? authorShelves.OrderBy(s => s.Name, StringComparer.Ordinal).ElementAt(day % authorShelves.Count) : null;

        var home = new BooksHomeDto
        {
            Continue = reading.Take(RowLimit).Select(b => new BookProgressDto
            {
                ItemId = b.Item.Id,
                Progress = b.Progress,
                PositionTicks = b.PositionTicks
            }).ToList(),
            BookOfTheDay = bookOfTheDay?.Item.Id,
            AuthorOfTheDay = authorOfTheDay,
            Latest = books.OrderByDescending(b => b.Item.DateCreated).Take(RowLimit).Select(b => b.Item.Id).ToList(),
            // At least a few books read at home, so that a single reading is not a "top"
            Popular = books.Count(b => b.Readers + b.Loved > 0) >= 3
                ? books.Where(b => b.Readers + b.Loved > 0).OrderByDescending(b => b.Readers + b.Loved).ThenByDescending(b => b.Item.CommunityRating ?? 0).Take(10).Select(b => b.Item.Id).ToList()
                : [],
            TopRated = books.Count(b => b.Item.CommunityRating > 0) >= 4
                ? books.Where(b => b.Item.CommunityRating > 0).OrderByDescending(b => b.Item.CommunityRating).Take(10).Select(b => b.Item.Id).ToList()
                : [],
            Unstarted = unstarted.Take(60).Select(b => b.Item.Id).ToList(),
            Finished = books.Where(b => b.Finished).OrderByDescending(b => b.LastRead).Take(RowLimit).Select(b => b.Item.Id).ToList(),
            Favorites = books.Where(b => b.Favorite).OrderBy(b => b.Item.SortName, StringComparer.OrdinalIgnoreCase).Take(RowLimit).Select(b => b.Item.Id).ToList(),
            Sagas = books.Where(b => !string.IsNullOrEmpty(b.Saga))
                .GroupBy(b => b.Saga!, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() >= 2)
                .OrderByDescending(g => g.Any(b => b is { Finished: false, Progress: > 0 }))
                .ThenByDescending(g => g.Count())
                .Take(12)
                .Select(g => new BookShelfDto
                {
                    Name = g.First().Saga!,
                    ItemIds = g.OrderBy(b => b.Item.IndexNumber ?? int.MaxValue).ThenBy(b => b.Item.SortName, StringComparer.OrdinalIgnoreCase).Select(b => b.Item.Id).ToList(),
                    Count = g.Count(),
                    Finished = g.Count(b => b.Finished)
                })
                .ToList(),
            Authors = authorShelves.Take(12).ToList(),
            TotalBooks = books.Count,
            TotalAuthors = books.SelectMany(b => b.Authors).Select(NameKey).Distinct(StringComparer.Ordinal).Count(),
            ReadingCount = reading.Count,
            FinishedCount = books.Count(b => b.Finished)
        };

        // The books the sections show, with what the cards need (no second request for them)
        var shown = new HashSet<Guid>(home.Continue.Select(c => c.ItemId)
            .Concat(home.Latest).Concat(home.Popular).Concat(home.TopRated).Concat(home.Unstarted)
            .Concat(home.Finished).Concat(home.Favorites)
            .Concat(home.Sagas.Concat(home.Authors).SelectMany(s => s.ItemIds))
            .Concat(home.AuthorOfTheDay?.ItemIds ?? []));
        if (home.BookOfTheDay is Guid id)
        {
            shown.Add(id);
        }

        home.Books = books.Where(b => shown.Contains(b.Item.Id)).Select(b => new BookCardDto
        {
            Id = b.Item.Id,
            Name = b.Item.Name,
            Type = b.Item.GetBaseItemKind().ToString(),
            Author = b.Authors.FirstOrDefault(),
            PrimaryTag = b.Item.GetImageInfo(ImageType.Primary, 0) is { } info ? _imageProcessor.GetImageCacheTag(b.Item, info) : null,
            Overview = b.Item.Overview,
            Year = b.Item.ProductionYear,
            Rating = b.Item.CommunityRating,
            Genres = b.Item.Genres,
            Saga = b.Saga,
            SagaIndex = b.Item.IndexNumber,
            Progress = b.Progress,
            PositionTicks = b.PositionTicks,
            Finished = b.Finished,
            Favorite = b.Favorite,
            Readers = b.Readers
        }).ToList();
        return home;
    }

    private static string NameKey(string name)
        => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static List<BookShelfDto> Shelves(List<Entry> books, Func<Entry, IReadOnlyList<string>> names, int limit)
        => books.SelectMany(b => names(b).Select(n => (Name: n, Book: b)))
            // "J. R. R. Tolkien" and "J.R.R. Tolkien" are the same person: compare only letters and digits
            .GroupBy(x => NameKey(x.Name), StringComparer.Ordinal)
            .Select(g => (Name: g.GroupBy(x => x.Name, StringComparer.Ordinal).OrderByDescending(v => v.Count()).First().Key, Books: g.Select(x => x.Book).DistinctBy(b => b.Item.Id).ToList()))
            .Where(g => g.Books.Count >= 2)
            .OrderByDescending(g => g.Books.Count)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(g => new BookShelfDto
            {
                Name = g.Name,
                ItemIds = g.Books.OrderBy(b => b.Saga ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(b => b.Item.IndexNumber ?? int.MaxValue)
                    .ThenBy(b => b.Item.ProductionYear ?? int.MaxValue)
                    .ThenBy(b => b.Item.SortName, StringComparer.OrdinalIgnoreCase)
                    .Take(RowLimit)
                    .Select(b => b.Item.Id)
                    .ToList(),
                Count = g.Books.Count,
                Finished = g.Books.Count(b => b.Finished)
            })
            .ToList();

    private sealed class Entry(BaseItem item)
    {
        public BaseItem Item { get; } = item;

        public bool HasCover => Item.HasImage(ImageType.Primary);

        public string? Saga => (Item as MediaBrowser.Controller.Entities.Book)?.SeriesName;

        public IReadOnlyList<string> Authors { get; init; } = [];

        public bool Finished { get; init; }

        public double Progress { get; init; }

        public long PositionTicks { get; init; }

        public DateTime? LastRead { get; init; }

        public bool Favorite { get; init; }

        public int Readers { get; init; }

        public int Loved { get; init; }
    }

    /// <summary>
    /// A book as the cards show it.
    /// </summary>
    public class BookCardDto
    {
        /// <summary>Gets or sets the book id.</summary>
        public Guid Id { get; set; }

        /// <summary>Gets or sets the name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the item kind.</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>Gets or sets the first author.</summary>
        public string? Author { get; set; }

        /// <summary>Gets or sets the cover tag.</summary>
        public string? PrimaryTag { get; set; }

        /// <summary>Gets or sets the synopsis.</summary>
        public string? Overview { get; set; }

        /// <summary>Gets or sets the year.</summary>
        public int? Year { get; set; }

        /// <summary>Gets or sets the rating.</summary>
        public float? Rating { get; set; }

        /// <summary>Gets or sets the genres.</summary>
        public IReadOnlyList<string> Genres { get; set; } = [];

        /// <summary>Gets or sets the saga.</summary>
        public string? Saga { get; set; }

        /// <summary>Gets or sets the number in the saga.</summary>
        public int? SagaIndex { get; set; }

        /// <summary>Gets or sets how much the user read, 0 to 1.</summary>
        public double Progress { get; set; }

        /// <summary>Gets or sets where the reader opens it again.</summary>
        public long PositionTicks { get; set; }

        /// <summary>Gets or sets a value indicating whether the user finished it.</summary>
        public bool Finished { get; set; }

        /// <summary>Gets or sets a value indicating whether it is one of the user's favorites.</summary>
        public bool Favorite { get; set; }

        /// <summary>Gets or sets how many people at home started or finished it.</summary>
        public int Readers { get; set; }
    }

    /// <summary>
    /// Start screen of a library of books.
    /// </summary>
    public class BooksHomeDto
    {
        /// <summary>Gets or sets the books being read, most recent first.</summary>
        public IReadOnlyList<BookProgressDto> Continue { get; set; } = [];

        /// <summary>Gets or sets the book of the day (one not finished, with cover and synopsis).</summary>
        public Guid? BookOfTheDay { get; set; }

        /// <summary>Gets or sets the author of the day, with their books.</summary>
        public BookShelfDto? AuthorOfTheDay { get; set; }

        /// <summary>Gets or sets the newest books.</summary>
        public IReadOnlyList<Guid> Latest { get; set; } = [];

        /// <summary>Gets or sets the most read (and loved) books at home, the top 10.</summary>
        public IReadOnlyList<Guid> Popular { get; set; } = [];

        /// <summary>Gets or sets the best rated books, the top 10.</summary>
        public IReadOnlyList<Guid> TopRated { get; set; } = [];

        /// <summary>Gets or sets books not started, in random order (discover, surprise me).</summary>
        public IReadOnlyList<Guid> Unstarted { get; set; } = [];

        /// <summary>Gets or sets the finished books, most recent first.</summary>
        public IReadOnlyList<Guid> Finished { get; set; } = [];

        /// <summary>Gets or sets the user's favorite books.</summary>
        public IReadOnlyList<Guid> Favorites { get; set; } = [];

        /// <summary>Gets or sets the sagas with two or more books, each in reading order.</summary>
        public IReadOnlyList<BookShelfDto> Sagas { get; set; } = [];

        /// <summary>Gets or sets the authors with two or more books.</summary>
        public IReadOnlyList<BookShelfDto> Authors { get; set; } = [];

        /// <summary>Gets or sets the number of books.</summary>
        public int TotalBooks { get; set; }

        /// <summary>Gets or sets the number of authors.</summary>
        public int TotalAuthors { get; set; }

        /// <summary>Gets or sets the number of books being read.</summary>
        public int ReadingCount { get; set; }

        /// <summary>Gets or sets the number of finished books.</summary>
        public int FinishedCount { get; set; }

        /// <summary>Gets or sets the books the sections show, with what the cards need.</summary>
        public IReadOnlyList<BookCardDto> Books { get; set; } = [];
    }

    /// <summary>
    /// A book being read.
    /// </summary>
    public class BookProgressDto
    {
        /// <summary>Gets or sets the book.</summary>
        public Guid ItemId { get; set; }

        /// <summary>Gets or sets how much was read, 0 to 1.</summary>
        public double Progress { get; set; }

        /// <summary>Gets or sets where the reader opens it again.</summary>
        public long PositionTicks { get; set; }
    }

    /// <summary>
    /// A shelf: the books of a saga or an author.
    /// </summary>
    public class BookShelfDto
    {
        /// <summary>Gets or sets the saga or author.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the books, in order.</summary>
        public IReadOnlyList<Guid> ItemIds { get; set; } = [];

        /// <summary>Gets or sets how many books the library has of it.</summary>
        public int Count { get; set; }

        /// <summary>Gets or sets how many of them are finished.</summary>
        public int Finished { get; set; }
    }
}
