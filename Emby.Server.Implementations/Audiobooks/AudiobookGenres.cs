using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Library;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Audiobooks;

/// <summary>
/// The genres of books come as each store names its categories: Audible in English and as a whole ladder
/// ("Science Fiction &amp; Fantasy", "Science Fiction"), Apple Books and the files' own tags in Spanish but joined
/// ("Suspense; Narrativa literaria", "Audiolibros Infantiles, Ciencia Ficción Y Fantasía"), and words that say
/// nothing in a library of audiobooks ("Audiobook", "Other").
/// A Spanish library gets them separated and in one short list of Spanish genres, so "Mystery, Thriller &amp;
/// Suspense", "Crime Fiction" and "Policíaca, negra y suspense" are one genre: "Misterio y suspenso".
/// Other languages only get them separated and without those words.
/// </summary>
public static class AudiobookGenres
{
    /// <summary>The most genres a book keeps: the first ones are the store's main categories.</summary>
    internal const int MaxGenres = 4;

    private const string Fiction = "Literatura y ficción";
    private const string Mystery = "Misterio y suspenso";
    private const string Horror = "Terror y paranormal";
    private const string SciFi = "Ciencia ficción";
    private const string Fantasy = "Fantasía";
    private const string SciFiFantasy = "Ciencia ficción y fantasía";
    private const string Adventure = "Acción y aventura";
    private const string Kids = "Infantil y juvenil";
    private const string Biography = "Biografías y memorias";
    private const string History = "Historia";
    private const string HistoricalFiction = "Ficción histórica";
    private const string War = "Bélica";
    private const string Business = "Negocios y emprendimiento";
    private const string Money = "Economía y finanzas";
    private const string SelfHelp = "Desarrollo personal";
    private const string Family = "Relaciones y familia";
    private const string Health = "Salud y bienestar";
    private const string Psychology = "Psicología";
    private const string Spirituality = "Espiritualidad";
    private const string Society = "Política y sociedad";
    private const string Science = "Ciencia y tecnología";
    private const string Arts = "Arte y entretenimiento";
    private const string Essay = "Ensayo y crítica";
    private const string ShortStories = "Cuentos y relatos";

    /// <summary>Genres that are a kind of fiction (more precise than "Literatura y ficción").</summary>
    private static readonly FrozenSet<string> _kindsOfFiction = new[]
    {
        Mystery, Horror, SciFi, Fantasy, SciFiFantasy, Adventure, Kids, HistoricalFiction, ShortStories, War,
        "Clásicos", "Romance", "Erótica", "Western", "Cuentos de hadas y mitos", "Humor", "Sagas", "Dramatizaciones",
        "Teatro", "Poesía", "Cómics"
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Said by every book of the library, or by none: not genres.</summary>
    private static readonly FrozenSet<string> _noise = new[]
    {
        "audiobook", "audiobooks", "audiolibro", "audiolibros", "audio book", "libro", "libros", "book", "books",
        "other", "otros", "otro", "general", "genre fiction", "fiction", "nonfiction", "non-fiction", "no ficción", "unknown",
        "general interest", "interés general", "ebook", "ebooks", "epub", "novela", "novelas", "narrativa"
    }.Select(Key).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Store categories (in lower case) and the Spanish genre they are.</summary>
    private static readonly FrozenDictionary<string, string> _spanish = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Fiction
        ["literature & fiction"] = Fiction,
        ["literatura y ficción"] = Fiction,
        ["ficción"] = Fiction,
        ["literary fiction"] = Fiction,
        ["contemporary fiction"] = Fiction,
        ["contemporary"] = Fiction,
        ["world literature"] = Fiction,
        ["narrativa literaria"] = Fiction,
        ["literatura de género"] = Fiction,
        ["coming of age"] = Fiction,
        ["family life"] = Fiction,
        ["literary"] = Fiction,
        ["classics"] = "Clásicos",
        ["clásicos"] = "Clásicos",
        ["anthologies & short stories"] = ShortStories,
        ["antologías y relatos breves"] = ShortStories,
        ["short stories"] = ShortStories,
        ["collections & anthologies"] = ShortStories,
        ["historical fiction"] = HistoricalFiction,
        ["historical"] = HistoricalFiction,
        ["biographical fiction"] = HistoricalFiction,
        ["novela histórica"] = HistoricalFiction,
        ["dramatizations"] = "Dramatizaciones",
        ["erotica"] = "Erótica",
        ["erótica"] = "Erótica",
        ["lgbtq+"] = "LGBTQ+",
        ["lgbtq+ studies"] = "LGBTQ+",
        ["humor"] = "Humor",
        ["sagas"] = "Sagas",

        // Mystery, thriller and suspense
        ["mystery, thriller & suspense"] = Mystery,
        ["mystery"] = Mystery,
        ["thriller & suspense"] = Mystery,
        ["thrillers & suspense"] = Mystery,
        ["suspense"] = Mystery,
        ["thriller"] = Mystery,
        ["domestic thrillers"] = Mystery,
        ["psychological"] = Mystery,
        ["crime fiction"] = Mystery,
        ["crime"] = Mystery,
        ["women sleuths"] = Mystery,
        ["negra y suspense"] = Mystery,
        ["policíaca, negra y suspense"] = Mystery,
        ["misterio y suspense"] = Mystery,
        ["misterio"] = Mystery,
        ["intriga"] = Mystery,
        ["policíaco"] = Mystery,
        ["policíaca"] = Mystery,
        ["policial"] = Mystery,
        ["novela policíaca"] = Mystery,
        ["novela negra"] = Mystery,
        ["negra"] = Mystery,
        ["thrillers"] = Mystery,
        ["mystery & detective"] = Mystery,
        ["detective"] = Mystery,
        ["detective and mystery stories"] = Mystery,
        ["true crime"] = Mystery,

        // Books to read: the tags of EPUB files and the categories of Google Books
        ["teatro"] = "Teatro",
        ["drama"] = "Teatro",
        ["poesía"] = "Poesía",
        ["poetry"] = "Poesía",
        ["cuentos"] = ShortStories,
        ["relatos"] = ShortStories,
        ["comics & graphic novels"] = "Cómics",
        ["cómic"] = "Cómics",
        ["cómics"] = "Cómics",
        ["novela gráfica"] = "Cómics",
        ["manga"] = "Manga",
        ["aventuras"] = Adventure,
        ["infantil"] = Kids,
        ["juvenil"] = Kids,
        ["juvenile nonfiction"] = Kids,
        ["young adult fiction"] = Kids,
        ["biography & autobiography"] = Biography,
        ["biografía"] = Biography,
        ["memorias"] = Biography,
        ["ensayo"] = Essay,
        ["literary criticism"] = Essay,
        ["autoayuda"] = SelfHelp,
        ["self-help"] = SelfHelp,
        ["body, mind & spirit"] = Spirituality,
        ["religion"] = Spirituality,
        ["religión"] = Spirituality,
        ["novela romántica"] = "Romance",
        ["ciencia"] = Science,
        ["technology & engineering"] = Science,
        ["computers"] = Science,

        // Horror
        ["horror"] = Horror,
        ["terror"] = Horror,
        ["paranormal"] = Horror,

        // Science fiction and fantasy
        ["science fiction & fantasy"] = SciFiFantasy,
        ["ciencia ficción y fantasía"] = SciFiFantasy,
        ["science fiction"] = SciFi,
        ["ciencia ficción"] = SciFi,
        ["dystopian"] = SciFi,
        ["first contact"] = SciFi,
        ["space exploration"] = SciFi,
        ["space opera"] = SciFi,
        ["fantasy"] = Fantasy,
        ["fantasía"] = Fantasy,
        ["fantasía y magia"] = Fantasy,
        ["epic"] = Fantasy,
        ["fairy tales, folk tales & myths"] = "Cuentos de hadas y mitos",
        ["adventure"] = Adventure,
        ["action & adventure"] = Adventure,
        ["acción y aventura"] = Adventure,
        ["westerns"] = "Western",
        ["military"] = War,
        ["military & war"] = War,
        ["war & military"] = War,
        ["world war ii"] = War,

        // Romance
        ["romance"] = "Romance",
        ["romantic"] = "Romance",
        ["romántica"] = "Romance",

        // Children and young adults
        ["children's audiobooks"] = Kids,
        ["audiolibros infantiles"] = Kids,
        ["infantil y juvenil"] = Kids,
        ["juvenile fiction"] = Kids,
        ["juvenile literature"] = Kids,
        ["teen & young adult"] = Kids,
        ["juvenil"] = Kids,
        ["infantil"] = Kids,

        // Lives and history
        ["biographies & memoirs"] = Biography,
        ["biografías y memorias"] = Biography,
        ["authors"] = Biography,
        ["art & literature"] = Biography,
        ["artists, architects & photographers"] = Biography,
        ["entertainment & celebrities"] = Biography,
        ["professionals & academics"] = Biography,
        ["history"] = History,
        ["historia"] = History,
        ["civilization"] = History,
        ["ancient"] = History,
        ["americas"] = History,
        ["europe"] = History,
        ["european"] = History,
        ["latin america"] = History,
        ["mexico"] = History,
        ["world"] = History,
        ["history & criticism"] = Essay,
        ["literary history & criticism"] = Essay,
        ["history & theory"] = Essay,

        // Work and money
        ["business"] = Business,
        ["business & careers"] = Business,
        ["business development & entrepreneurship"] = Business,
        ["career success"] = Business,
        ["leadership"] = Business,
        ["management & leadership"] = Business,
        ["mentoring & coaching"] = Business,
        ["organizational behavior"] = Business,
        ["workplace & organizational behavior"] = Business,
        ["project management"] = Business,
        ["economía y empresa"] = Business,
        ["economics"] = Money,
        ["money & finance"] = Money,
        ["personal finance"] = Money,

        // Self-help, health and the mind
        ["personal development"] = SelfHelp,
        ["personal success"] = SelfHelp,
        ["self-esteem"] = SelfHelp,
        ["self-hypnosis"] = SelfHelp,
        ["emotions"] = SelfHelp,
        ["difficult situations"] = SelfHelp,
        ["public speaking"] = SelfHelp,
        ["relationships, parenting & personal development"] = SelfHelp,
        ["autoayuda"] = SelfHelp,
        ["desarrollo personal"] = SelfHelp,
        ["relationships"] = Family,
        ["love, dating & attraction"] = Family,
        ["parenting & families"] = Family,
        ["friendship"] = Family,
        ["health & wellness"] = Health,
        ["physical illness & disease"] = Health,
        ["alternative & complementary medicine"] = Health,
        ["psychology & mental health"] = Psychology,
        ["psychology"] = Psychology,
        ["psicología"] = Psychology,
        ["religion & spirituality"] = Spirituality,
        ["religión y espiritualidad"] = Spirituality,
        ["spirituality"] = Spirituality,
        ["espiritualidad"] = Spirituality,
        ["new age"] = Spirituality,
        ["occult"] = Spirituality,
        ["parapsychology"] = Spirituality,
        ["esp"] = Spirituality,

        // Society, ideas and science
        ["politics & social sciences"] = Society,
        ["political science"] = Society,
        ["politics & government"] = Society,
        ["social sciences"] = Society,
        ["sociology"] = Society,
        ["anthropology"] = Society,
        ["society"] = Society,
        ["racism & discrimination"] = Society,
        ["philosophy"] = "Filosofía",
        ["filosofía"] = "Filosofía",
        ["science"] = Science,
        ["science & engineering"] = Science,
        ["science & technology"] = Science,
        ["education & learning"] = "Educación",
        ["arts & entertainment"] = Arts,
        ["entertainment & performing arts"] = Arts,
        ["film & tv"] = Arts,
        ["music"] = Arts,
        ["movie, tv & video game tie-ins"] = Arts
    }.GroupBy(pair => Key(pair.Key), StringComparer.Ordinal).ToFrozenDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

    /// <summary>
    /// The genres of a book, separated, without the words that say nothing and, in Spanish, as one list of Spanish
    /// genres (a name that is not on it stays as it is).
    /// </summary>
    /// <param name="genres">The genres as they came.</param>
    /// <param name="language">The language of the library ("es", "en"…).</param>
    /// <returns>The genres, at most <see cref="MaxGenres"/>, without repeats.</returns>
    public static IReadOnlyList<string> Normalize(IEnumerable<string>? genres, string? language)
    {
        var spanish = string.Equals(language, "es", StringComparison.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var part in (genres ?? []).SelectMany(Split))
        {
            if (_noise.Contains(Key(part)))
            {
                continue;
            }

            var name = spanish && _spanish.TryGetValue(Key(part), out var translated) ? translated : part;

            // A tag written in lower case ("teatro") is shown as a genre ("Teatro")
            if (name.Length > 1 && name.Equals(name.ToLowerInvariant(), StringComparison.Ordinal))
            {
                name = char.ToUpperInvariant(name[0]) + name[1..];
            }
            if (!result.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(name);
            }
        }

        // A whole category and its own child ("Ciencia ficción y fantasía" and "Fantasía"): the child says more
        if (result.Contains(SciFiFantasy) && (result.Contains(SciFi) || result.Contains(Fantasy)))
        {
            result.Remove(SciFiFantasy);
        }

        // "Literatura y ficción" with a kind of fiction ("Misterio y suspenso"): the kind; otherwise that genre would
        // hold almost every novel of the library
        if (result.Count > 1 && result.Contains(Fiction) && result.Any(_kindsOfFiction.Contains))
        {
            result.Remove(Fiction);
        }

        return result.Take(MaxGenres).ToList();
    }

    /// <summary>
    /// Normalizes the genres of every book in the libraries of books (what the stores and the files gave before):
    /// run before the genres are validated, so the genres left without books are removed.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many books changed.</returns>
    public static async Task<int> NormalizeLibrariesAsync(ILibraryManager libraryManager, ILogger logger, CancellationToken cancellationToken)
    {
        var libraries = libraryManager.GetUserRootFolder().Children.OfType<CollectionFolder>()
            .Where(f => f.CollectionType == CollectionType.books)
            .ToList();
        var changed = 0;
        foreach (var library in libraries)
        {
            var items = library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.AudioBook, BaseItemKind.MusicAlbum, BaseItemKind.Book],
                Recursive = true
            });
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Genres someone set by hand stay as they are
                if (item.IsLocked || item.LockedFields.Contains(MetadataField.Genres) || item.Genres.Length == 0)
                {
                    continue;
                }

                var genres = Normalize(item.Genres, MetadataLocale.From(item.GetPreferredMetadataLanguage(), null).Language);
                if (genres.SequenceEqual(item.Genres, StringComparer.Ordinal))
                {
                    continue;
                }

                item.Genres = genres.ToArray();
                try
                {
                    await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
                    changed++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Could not save the genres of {Name}", item.Name);
                }
            }
        }

        if (changed > 0)
        {
            logger.LogInformation("Book genres translated and separated: {Count} books", changed);
        }

        return changed;
    }

    /// <summary>
    /// "Suspense; Narrativa literaria", "Juvenile Fiction/Juvenile Literature": several genres. A comma separates
    /// only when every piece is a known genre: "Mystery, Thriller &amp; Suspense" is one name.
    /// </summary>
    private static IEnumerable<string> Split(string genre)
    {
        foreach (var piece in genre.Split([';', '/', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var key = Key(piece);
            var parts = piece.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length > 1 && !_spanish.ContainsKey(key) && parts.All(p => _spanish.ContainsKey(Key(p)) || _noise.Contains(Key(p))))
            {
                foreach (var part in parts)
                {
                    yield return part;
                }
            }
            else
            {
                yield return piece;
            }
        }
    }

    /// <summary>The name to compare: lower case, without accents or extra spaces ("Policíaco" is "policiaco").</summary>
    private static string Key(string name)
    {
        var text = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return string.Concat(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).Normalize(NormalizationForm.FormC);
    }
}
