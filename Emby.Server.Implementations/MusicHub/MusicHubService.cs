using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Extensions.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Controller.MusicHub;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// Classifies the songs from what was measured in their sound and from what the library knows of them (genres, title,
/// artists and year); a song that was not listened to yet is classified with the second part only.
/// </summary>
public sealed class MusicHubService : IMusicHubService
{
    private static readonly TimeSpan YearKeptFor = TimeSpan.FromHours(6);

    private readonly ConcurrentDictionary<(Guid User, int Year, int Top), (DateTime At, YearSummary Summary)> _years = new();

    // 2: each song also keeps its album and how long it is (radios)
    private const int FormatVersion = 2;
    private const int MinMoodTracks = 5;
    private const int MaxPerArtist = 3;
    private const int BatchSize = 400;

    // The songs played most lately the radios look at (plays and the last two hours)
    private const int MaxPlayedForRadio = 3000;

    private static readonly TimeSpan _folderCacheTime = TimeSpan.FromMinutes(10);
    private static readonly string[] _videoExtensions = [".m4v", ".mp4", ".mkv", ".webm", ".mov"];
    private static readonly string[] _songExtensions = [".m4a", ".mp3", ".flac", ".ogg", ".opus", ".wav", ".aac", ".wma", ".aiff", ".alac", ".ape"];

    // How intense and how happy each kind of music usually is
    private static readonly (string Word, double Energy, double Positivity)[] _genres =
    [
        ("metal", 0.95, 0.3), ("punk", 0.92, 0.45), ("hardcore", 0.95, 0.3), ("techno", 0.9, 0.55), ("trance", 0.85, 0.6),
        ("house", 0.85, 0.75), ("edm", 0.9, 0.75), ("dance", 0.88, 0.8), ("disco", 0.8, 0.85), ("electro", 0.8, 0.6),
        ("reggaeton", 0.88, 0.8), ("reguet", 0.88, 0.8), ("trap", 0.75, 0.45), ("hip hop", 0.72, 0.5), ("hip-hop", 0.72, 0.5),
        ("rap", 0.72, 0.5), ("salsa", 0.8, 0.85), ("merengue", 0.85, 0.88), ("bachata", 0.55, 0.6), ("cumbia", 0.75, 0.85),
        ("banda", 0.7, 0.7), ("norte", 0.65, 0.65), ("regional", 0.65, 0.6), ("ranchera", 0.5, 0.45), ("mariachi", 0.55, 0.55),
        ("latin", 0.72, 0.78), ("rock", 0.75, 0.55), ("grunge", 0.75, 0.3), ("alternative", 0.62, 0.45), ("alternativ", 0.62, 0.45),
        ("indie", 0.52, 0.5), ("k-pop", 0.78, 0.8), ("kpop", 0.78, 0.8), ("synth", 0.65, 0.6), ("pop", 0.65, 0.75),
        ("funk", 0.75, 0.8), ("reggae", 0.5, 0.75), ("r&b", 0.45, 0.58), ("rnb", 0.45, 0.58), ("soul", 0.42, 0.55),
        ("country", 0.5, 0.6), ("gospel", 0.5, 0.7), ("folk", 0.3, 0.5), ("singer", 0.3, 0.45), ("acoustic", 0.25, 0.55),
        ("acústic", 0.25, 0.55), ("balada", 0.3, 0.38), ("ballad", 0.3, 0.38), ("bolero", 0.28, 0.42), ("blues", 0.35, 0.3),
        ("jazz", 0.35, 0.55), ("bossa", 0.3, 0.65), ("lo-fi", 0.2, 0.5), ("lofi", 0.2, 0.5), ("chill", 0.2, 0.6),
        ("new age", 0.12, 0.55), ("ambient", 0.12, 0.45), ("classical", 0.2, 0.5), ("clásic", 0.2, 0.5), ("piano", 0.18, 0.45),
        ("instrumental", 0.25, 0.5), ("soundtrack", 0.35, 0.45), ("banda sonora", 0.35, 0.45), ("children", 0.55, 0.9), ("infantil", 0.55, 0.9)
    ];

    private static readonly string[] _sadWords = ["sad", "triste", "llor", "cry", "alone", "solo ", "goodbye", "adiós", "adios", "lonely", "dolor", "broken", "perd", "without you", "sin ti"];
    private static readonly string[] _partyWords = ["party", "fiesta", "dance", "baila", "perreo", "club", "celebr"];
    private static readonly string[] _loveWords = ["love", "amor", "amar", "corazón", "corazon", "heart", "romantic", "te quiero", "beso", "kiss", "darling", "baby"];
    private static readonly string[] _calmWords = ["acoustic", "acústic", "unplugged", "piano", "lullaby", "sleep", "interlude"];

    // The centre of each mood: how intense and how happy
    private static readonly (string Key, double Energy, double Positivity)[] _moods =
    [
        ("party", 0.9, 0.85), ("workout", 0.93, 0.52), ("happy", 0.62, 0.85), ("romantic", 0.4, 0.68),
        ("chill", 0.24, 0.62), ("focus", 0.14, 0.48), ("melancholy", 0.3, 0.22), ("intense", 0.82, 0.25)
    ];

    private readonly ILibraryManager _libraryManager;
    private readonly IApplicationPaths _paths;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly IMusicAudioAnalyzer _audio;
    private readonly ILogger<MusicHubService> _logger;
    private readonly ConcurrentDictionary<string, (DateTime At, string[] Videos, string[] Songs)> _folders = new(StringComparer.Ordinal);
    private readonly object _loadLock = new();
    private readonly IUserDataManager _userDataManager;
    private readonly IUserManager _userManager;
    private readonly object _mixesLock = new();
    private Dictionary<Guid, List<MusicMix>>? _mixes;
    private Dictionary<Guid, List<MusicSmartList>>? _smartLists;
    private (DateTime At, Dictionary<Guid, DateTime> Added)? _added;
    private readonly MusicSoundMap _sounds;
    private RadioCache? _radioSongs;
    private Dictionary<Guid, Track>? _tracks;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicHubService"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="paths">The application paths.</param>
    /// <param name="audio">The audio analyzer.</param>
    /// <param name="userDataManager">The user data manager (favorites and plays, for the radios).</param>
    /// <param name="userManager">The user manager (whose mixes to make).</param>
    /// <param name="dbProvider">The database (the songs each user does not like).</param>
    /// <param name="logger">The logger.</param>
    public MusicHubService(ILibraryManager libraryManager, IApplicationPaths paths, IMusicAudioAnalyzer audio, IUserDataManager userDataManager, IUserManager userManager, IDbContextFactory<JellyfinDbContext> dbProvider, ILogger<MusicHubService> logger)
    {
        _dbProvider = dbProvider;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _paths = paths;
        _audio = audio;
        _logger = logger;
        _sounds = new MusicSoundMap(Path.Combine(paths.DataPath, "music-sound.json"), logger);
    }

    private string StorePath => Path.Combine(_paths.DataPath, "music-analysis.json");

    private string MixesPath => Path.Combine(_paths.DataPath, "music-mixes.json");

    private string SmartListsPath => Path.Combine(_paths.DataPath, "music-smart-lists.json");

    /// <inheritdoc />
    public async Task BuildAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        var songs = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            Recursive = true,
            IsVirtualItem = false
        }).OfType<Audio>().Where(a => a.GetType() == typeof(Audio) && a.ExtraType is null).ToList();

        var tracks = new List<Track>(songs.Count);
        for (var i = 0; i < songs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            tracks.Add(Analyze(songs[i], _audio.Get(songs[i].Id)));
            if (i % 200 == 0)
            {
                progress.Report(90.0 * i / Math.Max(1, songs.Count));
            }
        }

        var temporary = StorePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var stream = File.Create(temporary);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, new Store(FormatVersion, tracks), JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporary, StorePath, true);
        Volatile.Write(ref _tracks, tracks.ToDictionary(t => t.Id));
        progress.Report(100);
        _logger.LogInformation("Music analyzed: {Songs} songs in {Milliseconds} ms", tracks.Count, (long)(DateTime.UtcNow - started).TotalMilliseconds);
    }

    /// <inheritdoc />
    public IReadOnlyList<MusicMood> GetMoods()
    {
        var counts = Tracks().Values.GroupBy(t => t.Mood).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return _moods
            .Select(m => new MusicMood(m.Key, counts.GetValueOrDefault(m.Key)))
            .Where(m => m.Count >= MinMoodTracks)
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<BaseItem> GetMoodTracks(User user, string mood, Guid? parentId, int limit)
    {
        var centre = _moods.FirstOrDefault(m => string.Equals(m.Key, mood, StringComparison.Ordinal));
        if (centre.Key is null)
        {
            return [];
        }

        // Close to the mood, but not always the same songs in the same order
        var candidates = Tracks().Values
            .Where(t => string.Equals(t.Mood, centre.Key, StringComparison.Ordinal))
            .OrderBy(t => MusicRadio.Distance(t.Energy, t.Positivity, centre.Energy, centre.Positivity) + (Random.Shared.NextDouble() * 0.25))
            .Select(t => t.Id);
        return Visible(user, candidates, parentId, limit);
    }

    /// <inheritdoc />
    public IReadOnlyList<BaseItem> GetSimilar(User user, Guid itemId, int limit)
    {
        var tracks = Tracks();
        if (!tracks.TryGetValue(itemId, out var song))
        {
            return [];
        }

        var perArtist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ranked = new List<Guid>();
        var seed = ToRadio(song);
        foreach (var other in tracks.Values.Where(t => t.Id != itemId).OrderByDescending(t => MusicRadio.Similarity(seed, ToRadio(t))))
        {
            // A mix of artists, not the whole album of the same one
            var artist = other.Artists.FirstOrDefault() ?? string.Empty;
            var used = perArtist.GetValueOrDefault(artist);
            if (used >= MaxPerArtist)
            {
                continue;
            }

            perArtist[artist] = used + 1;
            ranked.Add(other.Id);
            if (ranked.Count >= limit * 3)
            {
                break;
            }
        }

        return Visible(user, ranked, null, limit);
    }

    /// <inheritdoc />
    public IReadOnlyList<BaseItem> GetRadio(User user, MusicRadioRequest request)
    {
        var songs = Liked(RadioSongs(), user);
        var seedArtist = request.Kind == MusicRadioKind.Artist && request.SeedId is { } id && _libraryManager.GetItemById(id) is MusicArtist artist
            ? artist.Name
            : null;

        // Some songs may be hidden for this user (another library, parental control): ask for more than needed
        var asked = request.Kind == MusicRadioKind.Adventure ? request : request with { Limit = request.Limit * 2 };
        var ids = MusicRadio.Next(songs, ListenerOf(user), asked, Random.Shared, seedArtist);
        var picked = Visible(user, ids, null, ids.Count);

        // The same song in two editions of an album (or in an album and a compilation) are two files: it plays once
        var queued = request.ExcludeIds.Select(_libraryManager.GetItemById).OfType<BaseItem>().Select(SongKey);
        return MusicRadio.OncePerSong(picked, SongKey, queued).Take(request.Limit).ToList();
    }

    /// <summary>What makes two files the same song for a radio: its main artist and its name.</summary>
    private static string SongKey(BaseItem item)
    {
        // The artist of the song, not of the album (a compilation is "Various artists")
        var artist = item is IHasArtist { Artists.Count: > 0 } s ? s.Artists[0]
            : item is IHasAlbumArtist { AlbumArtists.Count: > 0 } a ? a.AlbumArtists[0] : string.Empty;
        return MusicRadio.SongKey(artist, item.Name);
    }

    /// <inheritdoc />
    public async Task BuildMixesAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var songs = RadioSongs();
        var now = DateTime.UtcNow;
        var addedLately = _libraryManager.GetItemIds(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            Recursive = true,
            MinDateCreated = now.AddDays(-30)
        }).ToHashSet();

        var previous = LoadMixes();
        var made = new Dictionary<Guid, List<MusicMix>>();
        var users = _userManager.GetUsers().ToList();
        for (var i = 0; i < users.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var user = users[i];
            // What was in the daily mixes before rests a day, so they change from one day to the next
            var lastDaily = previous.TryGetValue(user.Id, out var earlier)
                ? earlier.Where(m => m.Kind == MusicMixKind.Daily).SelectMany(m => m.SongIds).ToHashSet()
                : [];
            var mixes = MusicMixes.Build(Liked(songs, user), MixListenerOf(user), addedLately, now, Random.Shared, lastDaily).ToList();

            // The weekly discovery is made on Mondays and lasts the week
            if (!mixes.Any(m => m.Kind == MusicMixKind.Weekly)
                && previous.TryGetValue(user.Id, out var before)
                && before.FirstOrDefault(m => m.Kind == MusicMixKind.Weekly) is { } weekly
                && now - weekly.Made < TimeSpan.FromDays(7))
            {
                mixes.Add(weekly);
            }

            made[user.Id] = mixes;
            progress.Report(95.0 * (i + 1) / users.Count);
        }

        var temporary = MixesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var stream = File.Create(temporary);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, made, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporary, MixesPath, true);
        lock (_mixesLock)
        {
            _mixes = made;
        }

        progress.Report(100);
        _logger.LogInformation("Music mixes made for {Users} users", users.Count);
    }

    /// <inheritdoc />
    public IReadOnlyList<MusicMix> GetMixes(User user)
        => LoadMixes().TryGetValue(user.Id, out var mixes) ? mixes : [];

    /// <inheritdoc />
    public IReadOnlyList<BaseItem> GetMixSongs(User user, string mixId)
    {
        var mix = GetMixes(user).FirstOrDefault(m => string.Equals(m.Id, mixId, StringComparison.OrdinalIgnoreCase));
        if (mix is null)
        {
            return [];
        }

        // Made before a song was marked: it leaves the mix at once
        var disliked = DislikedOf(user);
        var ids = mix.SongIds.Where(id => !disliked.Contains(id)).ToList();
        // Two editions of an album: the song plays once
        return MusicRadio.OncePerSong(Visible(user, ids, null, ids.Count), SongKey, []).ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<MusicSmartListInfo> GetSmartLists(User user)
    {
        var lists = SmartListsOf(user);
        var songs = Liked(RadioSongs(), user);
        var byId = songs.ToDictionary(s => s.Id);
        var listener = MixListenerOf(user);
        var added = AddedDates();
        var now = DateTime.UtcNow;
        return lists.Select(list =>
        {
            var ids = MusicSmartLists.Choose(songs, listener, added, list, now, Random.Shared);
            var covers = ids.Select(id => byId[id].AlbumId).Where(a => !a.Equals(Guid.Empty)).Distinct().Take(4).ToList();
            return new MusicSmartListInfo(list, ids.Count, covers);
        }).ToList();
    }

    /// <inheritdoc />
    public MusicSmartList SaveSmartList(User user, MusicSmartList list)
    {
        lock (_mixesLock)
        {
            var all = LoadSmartLists();
            var own = SmartListsOf(user).ToList();
            var at = own.FindIndex(l => l.Id.Equals(list.Id));
            var saved = list with
            {
                Id = at >= 0 ? list.Id : Guid.NewGuid(),
                Name = string.IsNullOrWhiteSpace(list.Name) ? "Smart list" : list.Name.Trim(),
                Limit = Math.Clamp(list.Limit, 1, MusicSmartLists.MaxLimit),
                // A list of the user keeps being an example only while it is one
                Example = at >= 0 ? own[at].Example : null
            };
            if (at >= 0)
            {
                own[at] = saved;
            }
            else
            {
                own.Add(saved);
            }

            all[user.Id] = own;
            SaveSmartLists(all);
            return saved;
        }
    }

    /// <inheritdoc />
    public bool DeleteSmartList(User user, Guid listId)
    {
        lock (_mixesLock)
        {
            var all = LoadSmartLists();
            var own = SmartListsOf(user).ToList();
            if (own.RemoveAll(l => l.Id.Equals(listId)) == 0)
            {
                return false;
            }

            all[user.Id] = own;
            SaveSmartLists(all);
            return true;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<BaseItem>? GetSmartListSongs(User user, Guid listId)
    {
        var list = SmartListsOf(user).FirstOrDefault(l => l.Id.Equals(listId));
        if (list is null)
        {
            return null;
        }

        // Chosen again every time it is opened: always what the rules say today
        var ids = MusicSmartLists.Choose(Liked(RadioSongs(), user), MixListenerOf(user), AddedDates(), list, DateTime.UtcNow, Random.Shared);
        return MusicRadio.OncePerSong(Visible(user, ids, null, ids.Count), SongKey, []).ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<(BaseItem Song, int Plays)> GetPopular(User user, Guid artistId, int limit)
    {
        // The plays are kept per user: those of everyone, for what is popular on this server
        var plays = new Dictionary<Guid, int>();
        foreach (var listener in _userManager.GetUsers())
        {
            var played = _libraryManager.GetItemList(new InternalItemsQuery(listener)
            {
                IncludeItemTypes = [BaseItemKind.Audio],
                ArtistIds = [artistId],
                IsPlayed = true,
                Recursive = true,
                OrderBy = [(ItemSortBy.PlayCount, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
                Limit = 50,
                DtoOptions = new MediaBrowser.Controller.Dto.DtoOptions(false)
            });
            foreach (var (itemId, data) in _userDataManager.GetUserDataBatch(played, listener))
            {
                plays[itemId] = plays.GetValueOrDefault(itemId) + Math.Max(1, data.PlayCount);
            }
        }

        var ranked = plays.OrderByDescending(p => p.Value).Select(p => p.Key).ToList();
        var songs = Visible(user, ranked, null, limit);
        if (songs.Count == 0)
        {
            // Nobody played them yet: the newest first
            songs = _libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.Audio],
                ArtistIds = [artistId],
                Recursive = true,
                OrderBy = [(ItemSortBy.PremiereDate, Jellyfin.Database.Implementations.Enums.SortOrder.Descending), (ItemSortBy.IndexNumber, Jellyfin.Database.Implementations.Enums.SortOrder.Ascending)],
                Limit = limit
            }).ToList();
        }

        return songs.Select(s => (s, plays.GetValueOrDefault(s.Id))).ToList();
    }

    /// <inheritdoc />
    public YearSummary GetYear(User user, int year, int top)
    {
        // It changes little in a day and asks for every song the listener played: kept for a while
        var key = (user.Id, year, top);
        if (_years.TryGetValue(key, out var known) && DateTime.UtcNow - known.At < YearKeptFor)
        {
            return known.Summary;
        }

        var summary = BuildYear(user, year, top);
        _years[key] = (DateTime.UtcNow, summary);
        return summary;
    }

    private YearSummary BuildYear(User user, int year, int top)
    {
        var played = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            IsPlayed = true,
            Recursive = true
        });
        var byId = played.OfType<Audio>().ToDictionary(i => i.Id);
        var songs = new List<YearSong>();
        foreach (var (itemId, data) in _userDataManager.GetUserDataBatch(played, user))
        {
            // The year of its last play (the date is kept in UTC)
            if (data.LastPlayedDate is not { } last || last.ToLocalTime().Year != year)
            {
                continue;
            }

            if (!byId.TryGetValue(itemId, out var song))
            {
                continue;
            }

            var artist = song.AlbumArtists.FirstOrDefault() ?? song.Artists.FirstOrDefault();
            songs.Add(new YearSong(song.Id, Math.Max(1, data.PlayCount), song.RunTimeTicks ?? 0, song.AlbumEntity?.Id, artist, song.Genres));
        }

        return MusicYear.Build(songs, top);
    }

    /// <inheritdoc />
    public MusicAnalysis? GetAnalysis(Guid itemId)
    {
        if (!Tracks().TryGetValue(itemId, out var t))
        {
            return null;
        }

        // The mix of the DJ starts where the outro starts, or else on a bar: at a change of phrase, not in the middle of one
        var audio = _audio.Get(itemId);
        if (audio is not null && _sounds.Songs().TryGetValue(itemId, out var heard))
        {
            audio = audio with { MixOutSeconds = heard.MixOutAt(audio.MixOutSeconds) };
        }

        return new MusicAnalysis(t.Energy, t.Positivity, t.Mood, t.Genres, t.Year, audio);
    }

    /// <inheritdoc />
    public string? FindVideo(Audio song)
    {
        var folder = Path.GetDirectoryName(song.Path);
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        var (videos, songs) = FilesIn(folder);
        return MusicVideoNames.Find(song.Path, videos, songs);
    }

    private static Track Analyze(Audio song, MusicAudioFeatures? sound)
    {
        var genres = song.Genres ?? [];
        var hits = genres
            .SelectMany(g => _genres.Where(k => g.Contains(k.Word, StringComparison.OrdinalIgnoreCase)).Take(1))
            .ToList();
        var energy = hits.Count > 0 ? hits.Average(h => h.Energy) : 0.5;
        var positivity = hits.Count > 0 ? hits.Average(h => h.Positivity) : 0.5;

        var title = song.Name ?? string.Empty;
        if (HasWord(title, _calmWords))
        {
            energy -= 0.2;
        }

        if (title.Contains("remix", StringComparison.OrdinalIgnoreCase))
        {
            energy += 0.15;
        }

        if (HasWord(title, _partyWords))
        {
            energy += 0.12;
            positivity += 0.12;
        }

        if (HasWord(title, _sadWords))
        {
            energy -= 0.05;
            positivity -= 0.22;
        }

        var romantic = HasWord(title, _loveWords);
        if (romantic)
        {
            energy = (energy + 0.4) / 2;
            positivity = (positivity + 0.68) / 2;
        }

        // What the song really sounds like weighs more than what its labels say
        if (sound is not null)
        {
            energy = (energy * 0.25) + (sound.Energy * 0.75);
            positivity = (positivity * 0.4) + (sound.Positivity * 0.6);
        }

        energy = Math.Round(Math.Clamp(energy, 0, 1), 3);
        positivity = Math.Round(Math.Clamp(positivity, 0, 1), 3);
        var mood = romantic && energy < 0.72 ? "romantic" : _moods.MinBy(m => MusicRadio.Distance(energy, positivity, m.Energy, m.Positivity)).Key;
        var artists = song.Artists?.Count > 0 ? song.Artists : song.AlbumArtists;
        var seconds = song.RunTimeTicks is long ticks ? Math.Round(TimeSpan.FromTicks(ticks).TotalSeconds) : (double?)null;
        return new Track(song.Id, artists?.ToArray() ?? [], genres, song.ProductionYear, energy, positivity, mood, song.ParentId, seconds);
    }

    private static bool HasWord(string text, string[] words)
        => Array.Exists(words, w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the radios know of the listener: favorites, plays and what was played in the last two hours.</summary>
    private RadioListener ListenerOf(User user)
    {
        var favorites = _libraryManager.GetItemIds(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            IsFavorite = true,
            Recursive = true
        }).ToHashSet();

        var played = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            IsPlayed = true,
            Recursive = true,
            OrderBy = [(ItemSortBy.DatePlayed, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
            Limit = MaxPlayedForRadio,
            DtoOptions = new MediaBrowser.Controller.Dto.DtoOptions(false)
        });

        var since = DateTime.UtcNow.AddHours(-2);
        var counts = new Dictionary<Guid, int>();
        var lately = new HashSet<Guid>();
        var last = new Dictionary<Guid, DateTime>();
        foreach (var (itemId, data) in _userDataManager.GetUserDataBatch(played, user))
        {
            counts[itemId] = data.PlayCount;
            if (data.LastPlayedDate is DateTime at)
            {
                last[itemId] = at;
            }

            if (data.LastPlayedDate >= since)
            {
                lately.Add(itemId);
            }
        }

        return new RadioListener(favorites, counts, lately, last);
    }

    /// <summary>
    /// The songs a user marked "I don't like" (a low rating; "I like" is a high one): they do not come back in their
    /// radios, mixes or smart lists.
    /// </summary>
    private HashSet<Guid> DislikedOf(User user)
    {
        using var context = _dbProvider.CreateDbContext();
        return context.UserData
            .AsNoTracking()
            .Where(d => d.UserId.Equals(user.Id) && d.Rating != null && d.Rating < UserItemData.MinLikeValue)
            .Select(d => d.ItemId)
            .ToHashSet();
    }

    /// <summary>The songs without those the user does not like.</summary>
    /// <inheritdoc />
    public IReadOnlyList<(BaseItem Item, double Fit)> GetMatches(User user, Guid itemId, int limit)
    {
        var songs = Liked(RadioSongs(), user);
        var seed = songs.FirstOrDefault(s => s.Id == itemId);
        if (seed?.Sound is null)
        {
            return [];
        }

        var perArtist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var fits = new Dictionary<Guid, double>();
        // Both ways: it is played before or after it
        foreach (var (other, fit) in songs
            .Where(s => s.Id != itemId && s.Sound is not null && !(s.Seconds < MusicRadio.MinSeconds))
            .Select(s => (Song: s, Fit: (MusicRadio.Fit(seed, s) + MusicRadio.Fit(s, seed)) / 2))
            .OrderByDescending(c => c.Fit))
        {
            var used = perArtist.GetValueOrDefault(other.Artist);
            if (used >= 2)
            {
                continue;
            }

            perArtist[other.Artist] = used + 1;
            fits[other.Id] = fit;
            if (fits.Count >= limit * 4)
            {
                break;
            }
        }

        // One copy of each song, and not another version of the one that plays (a remix, the radio edit)
        var seedTitle = TitleKey(_libraryManager.GetItemById(itemId)?.Name);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return Visible(user, fits.Keys, null, limit * 4)
            .Where(i =>
            {
                var title = TitleKey(i.Name);
                return !string.Equals(title, seedTitle, StringComparison.Ordinal) && seen.Add(title);
            })
            .Take(limit)
            .Select(i => (i, fits[i.Id]))
            .ToList();
    }

    /// <summary>The title of a song without what tells its versions apart: "(feat. …)", "[… Remix]", "- Radio Edit".</summary>
    private static string TitleKey(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var cut = name.IndexOfAny(['(', '[']);
        var dash = name.IndexOf(" - ", StringComparison.Ordinal);
        var end = new[] { cut, dash, name.Length }.Where(p => p > 0).Min();
        return new string(name[..end].Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }

    private List<RadioSong> Liked(List<RadioSong> songs, User user)
    {
        var disliked = DislikedOf(user);
        return disliked.Count == 0 ? songs : songs.Where(s => !disliked.Contains(s.Id)).ToList();
    }

    /// <summary>The songs as the radios see them, made again only when the analysis changes.</summary>
    private List<RadioSong> RadioSongs()
    {
        var tracks = Tracks();
        var sounds = _sounds.Songs();
        var cached = Volatile.Read(ref _radioSongs);
        if (cached is not null && ReferenceEquals(cached.Source, tracks) && ReferenceEquals(cached.Sounds, sounds))
        {
            return cached.Songs;
        }

        var songs = tracks.Values.Select(t => ToRadio(t, sounds)).ToList();
        Volatile.Write(ref _radioSongs, new RadioCache(tracks, sounds, songs));
        return songs;
    }

    /// <summary>What the mixes know of the listener: every song played, how many times and when last.</summary>
    private MixListener MixListenerOf(User user)
    {
        var favorites = _libraryManager.GetItemIds(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            IsFavorite = true,
            Recursive = true
        }).ToHashSet();
        var played = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            IsPlayed = true,
            Recursive = true,
            DtoOptions = new MediaBrowser.Controller.Dto.DtoOptions(false)
        });

        var counts = new Dictionary<Guid, int>();
        var last = new Dictionary<Guid, DateTime>();
        foreach (var (itemId, data) in _userDataManager.GetUserDataBatch(played, user))
        {
            counts[itemId] = Math.Max(1, data.PlayCount);
            if (data.LastPlayedDate is DateTime at)
            {
                last[itemId] = at;
            }
        }

        return new MixListener(favorites, counts, last);
    }

    /// <summary>The smart lists of a user; the first time, the examples (saved, so they can be changed or deleted).</summary>
    private IReadOnlyList<MusicSmartList> SmartListsOf(User user)
    {
        lock (_mixesLock)
        {
            var all = LoadSmartLists();
            if (!all.TryGetValue(user.Id, out var own))
            {
                own = MusicSmartLists.Examples().ToList();
                all[user.Id] = own;
                SaveSmartLists(all);
            }

            return own;
        }
    }

    private Dictionary<Guid, List<MusicSmartList>> LoadSmartLists()
    {
        if (_smartLists is not null)
        {
            return _smartLists;
        }

        try
        {
            if (File.Exists(SmartListsPath))
            {
                using var stream = File.OpenRead(SmartListsPath);
                _smartLists = JsonSerializer.Deserialize<Dictionary<Guid, List<MusicSmartList>>>(stream, JsonDefaults.Options);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "The smart lists could not be read; every user starts again with the examples");
        }

        _smartLists ??= [];
        return _smartLists;
    }

    private void SaveSmartLists(Dictionary<Guid, List<MusicSmartList>> all)
    {
        var temporary = SmartListsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, all, JsonDefaults.Options);
        }

        File.Move(temporary, SmartListsPath, true);
        _smartLists = all;
    }

    /// <summary>When each song was added (for "added in the last days" and the newest first), kept a few minutes.</summary>
    private Dictionary<Guid, DateTime> AddedDates()
    {
        var cached = _added;
        if (cached is { } known && DateTime.UtcNow - known.At < _folderCacheTime)
        {
            return known.Added;
        }

        var added = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            Recursive = true,
            IsVirtualItem = false,
            DtoOptions = new MediaBrowser.Controller.Dto.DtoOptions(false)
        }).ToDictionary(i => i.Id, i => i.DateCreated);
        _added = (DateTime.UtcNow, added);
        return added;
    }

    private Dictionary<Guid, List<MusicMix>> LoadMixes()
    {
        lock (_mixesLock)
        {
            if (_mixes is not null)
            {
                return _mixes;
            }

            try
            {
                if (File.Exists(MixesPath))
                {
                    using var stream = File.OpenRead(MixesPath);
                    _mixes = JsonSerializer.Deserialize<Dictionary<Guid, List<MusicMix>>>(stream, JsonDefaults.Options);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                _logger.LogWarning(ex, "The music mixes could not be read; the scheduled task will make them again");
            }

            _mixes ??= [];
            return _mixes;
        }
    }

    private RadioSong ToRadio(Track t)
        => ToRadio(t, _sounds.Songs());

    private RadioSong ToRadio(Track t, IReadOnlyDictionary<Guid, MusicSound> sounds)
        => new(t.Id, t.AlbumId, t.Artists, t.Genres, t.Year, t.Energy, t.Positivity, t.Mood, t.Seconds, _audio.Get(t.Id), sounds.GetValueOrDefault(t.Id));

    private (string[] Videos, string[] Songs) FilesIn(string folder)
    {
        var now = DateTime.UtcNow;
        if (_folders.TryGetValue(folder, out var known) && now - known.At < _folderCacheTime)
        {
            return (known.Videos, known.Songs);
        }

        string[] videos;
        string[] songs;
        try
        {
            var files = Directory.EnumerateFiles(folder).ToArray();
            videos = files.Where(f => _videoExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToArray();
            songs = files.Where(f => _songExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not read the folder {Folder}", folder);
            videos = [];
            songs = [];
        }

        _folders[folder] = (now, videos, songs);
        return (videos, songs);
    }

    private List<BaseItem> Visible(User user, IEnumerable<Guid> ids, Guid? parentId, int limit)
    {
        var result = new List<BaseItem>(limit);
        foreach (var chunk in ids.Chunk(BatchSize))
        {
            var query = new InternalItemsQuery(user)
            {
                ItemIds = chunk,
                IncludeItemTypes = [BaseItemKind.Audio],
                Recursive = true
            };
            if (parentId.HasValue)
            {
                query.AncestorIds = [parentId.Value];
            }

            // The database does not keep the order that was asked
            var found = _libraryManager.GetItemList(query).ToDictionary(i => i.Id);
            result.AddRange(chunk.Where(found.ContainsKey).Select(id => found[id]).Take(limit - result.Count));
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
    }

    private Dictionary<Guid, Track> Tracks()
    {
        var tracks = Volatile.Read(ref _tracks);
        if (tracks is not null)
        {
            return tracks;
        }

        lock (_loadLock)
        {
            if (_tracks is not null)
            {
                return _tracks;
            }

            Dictionary<Guid, Track> loaded = [];
            try
            {
                if (File.Exists(StorePath))
                {
                    using var stream = File.OpenRead(StorePath);
                    var store = JsonSerializer.Deserialize<Store>(stream, JsonDefaults.Options);
                    if (store?.Version == FormatVersion)
                    {
                        loaded = store.Tracks.ToDictionary(t => t.Id);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                _logger.LogWarning(ex, "The music analysis could not be read; the scheduled task will prepare it again");
            }

            Volatile.Write(ref _tracks, loaded);
            return loaded;
        }
    }

    private sealed record Track(Guid Id, string[] Artists, string[] Genres, int? Year, double Energy, double Positivity, string Mood, Guid AlbumId, double? Seconds);

    private sealed record Store(int Version, List<Track> Tracks);

    private sealed record RadioCache(Dictionary<Guid, Track> Source, IReadOnlyDictionary<Guid, MusicSound> Sounds, List<RadioSong> Songs);
}
