using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MediaBrowser.Controller.MusicHub;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// A song as the radio sees it: what the analysis says of it.
/// </summary>
/// <param name="Id">The song.</param>
/// <param name="AlbumId">Its album.</param>
/// <param name="Artists">Its artists.</param>
/// <param name="Genres">Its genres.</param>
/// <param name="Year">Its year.</param>
/// <param name="Energy">How intense it is (0–1).</param>
/// <param name="Positivity">How happy it is (0–1).</param>
/// <param name="Mood">Its mood.</param>
/// <param name="Seconds">How long it is, if known.</param>
/// <param name="Sound">What the audio analysis measured (tempo, key…), if it was analyzed.</param>
/// <param name="Heard">How it sounds to the model that listened to it (its place in the map, voice, language), if known.</param>
public sealed record RadioSong(
    Guid Id,
    Guid AlbumId,
    IReadOnlyList<string> Artists,
    IReadOnlyList<string> Genres,
    int? Year,
    double Energy,
    double Positivity,
    string Mood,
    double? Seconds,
    MusicAudioFeatures? Sound,
    MusicSound? Heard = null)
{
    /// <summary>Gets the main artist.</summary>
    public string Artist => Artists.Count > 0 ? Artists[0] : string.Empty;
}

/// <summary>
/// What the radio knows of the listener.
/// </summary>
/// <param name="Favorites">The songs marked as liked.</param>
/// <param name="PlayCounts">How many times each played song was played.</param>
/// <param name="PlayedLately">The songs played in the last two hours: they do not come back.</param>
/// <param name="LastPlayed">When each played song was played last (UTC), if known.</param>
public sealed record RadioListener(IReadOnlySet<Guid> Favorites, IReadOnlyDictionary<Guid, int> PlayCounts, IReadOnlySet<Guid> PlayedLately, IReadOnlyDictionary<Guid, DateTime>? LastPlayed = null)
{
    /// <summary>Gets a listener the radio knows nothing about.</summary>
    public static RadioListener Nobody { get; } = new(new HashSet<Guid>(), new Dictionary<Guid, int>(), new HashSet<Guid>());

    /// <summary>Gets how many times a song was played.</summary>
    /// <param name="id">The song.</param>
    /// <returns>The plays.</returns>
    public int Plays(Guid id) => PlayCounts.GetValueOrDefault(id);

    /// <summary>Gets how much a song played lately should wait: a lot if it was today, less as the days go by.</summary>
    /// <param name="id">The song.</param>
    /// <param name="now">Now (UTC).</param>
    /// <returns>From 0 (not played this week) to 3 (played today).</returns>
    public double Staleness(Guid id, DateTime now)
        => LastPlayed is not null && LastPlayed.TryGetValue(id, out var at) ? MusicRadio.Staleness(now - at) : 0;
}

/// <summary>
/// Endless radios on the analysis of the music (energy, positivity, mood, tempo and key): by song, artist, album, the
/// whole library, deep cuts, years, from one song to another, mood and genre. Every radio keeps the artists apart (at
/// most one every five songs), does not repeat what was played in the last two hours, skips intros and sketches
/// (under a minute) and prefers keys that mix well with the song before.
/// </summary>
public static class MusicRadio
{
    /// <summary>A song shorter than this is an intro, a sketch or an interlude.</summary>
    public const double MinSeconds = 60;

    /// <summary>The songs in a row an artist does not come back in.</summary>
    public const int ArtistSpacing = 5;

    private const int Window = 40;

    /// <summary>Below this, a song breaks the ambiance of the ones before (see <see cref="Flow"/>).</summary>
    private const double SmoothFlow = 0.35;

    /// <summary>How much the flow weighs when choosing among the best songs.</summary>
    private const double FlowWeight = 1.0;

    // The songs closest to each step of an adventure among which the one that follows is chosen
    private const int AdventureNearest = 60;

    // The radio of the library: liked songs (each of a different artist) that set the taste, the songs that sound like
    // them it draws from, and how many of each artist among those
    private const int LibraryAnchors = 16;
    private const int LibraryCircle = 600;
    private const int LibraryPerArtist = 3;

    /// <summary>
    /// Gets the next songs of a radio.
    /// </summary>
    /// <param name="songs">Every analyzed song the listener can see.</param>
    /// <param name="listener">What is known of the listener.</param>
    /// <param name="request">The radio asked for.</param>
    /// <param name="random">The randomness (fixed in tests).</param>
    /// <param name="seedArtist">The name of the artist of an artist radio (its seed is the artist, not a song).</param>
    /// <returns>The songs, in order.</returns>
    public static IReadOnlyList<Guid> Next(IReadOnlyCollection<RadioSong> songs, RadioListener listener, MusicRadioRequest request, Random random, string? seedArtist = null)
    {
        var byId = songs.ToDictionary(s => s.Id);
        var excluded = new HashSet<Guid>(request.ExcludeIds);
        var playable = songs
            .Where(s => !excluded.Contains(s.Id) && !listener.PlayedLately.Contains(s.Id) && !(s.Seconds < MinSeconds))
            .ToList();

        // The last songs of the queue keep their artists away, and the last one sets the key to follow
        var recent = request.ExcludeIds.TakeLast(ArtistSpacing - 1).Select(id => byId.GetValueOrDefault(id)).OfType<RadioSong>().ToList();
        var seed = request.SeedId is { } seedId ? byId.GetValueOrDefault(seedId) : null;

        return request.Kind switch
        {
            MusicRadioKind.Adventure => Adventure(playable, seed, request.TargetId is { } t ? byId.GetValueOrDefault(t) : null, recent, request.Limit),
            MusicRadioKind.TimeTravel => TimeTravel(playable, request.Decade, recent, request.Limit, random),
            MusicRadioKind.Artist => Artist(songs, playable, listener, request, seedArtist, recent, random),
            MusicRadioKind.Library => Library(songs, playable, listener, request, recent, random),
            _ => Pick(Ranked(playable, songs, listener, request, seed, random), recent, request.Limit)
        };
    }

    /// <summary>
    /// What makes two files the same song: the artist and the name, without case, accents or extra spaces.
    /// </summary>
    /// <param name="artist">The main artist.</param>
    /// <param name="name">The name of the song.</param>
    /// <returns>The key.</returns>
    public static string SongKey(string? artist, string? name)
        => Plain(artist) + "|" + Plain(name);

    /// <summary>
    /// Keeps each song once: the first of its files, and none of the songs already queued.
    /// </summary>
    /// <typeparam name="T">The kind of song.</typeparam>
    /// <param name="songs">The songs, in order.</param>
    /// <param name="keyOf">The key of a song (<see cref="SongKey"/>).</param>
    /// <param name="queued">The keys of the songs already in the queue.</param>
    /// <returns>The songs, in order, each one once.</returns>
    public static IEnumerable<T> OncePerSong<T>(IEnumerable<T> songs, Func<T, string> keyOf, IEnumerable<string> queued)
    {
        var seen = new HashSet<string>(queued, StringComparer.Ordinal);
        foreach (var song in songs)
        {
            if (seen.Add(keyOf(song)))
            {
                yield return song;
            }
        }
    }

    private static string Plain(string? text)
    {
        var folded = (text ?? string.Empty).Normalize(System.Text.NormalizationForm.FormD);
        var plain = new System.Text.StringBuilder(folded.Length);
        var space = false;
        foreach (var c in folded)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                space = plain.Length > 0;
                continue;
            }

            if (space)
            {
                plain.Append(' ');
                space = false;
            }

            plain.Append(char.ToLowerInvariant(c));
        }

        return plain.ToString();
    }

    /// <summary>
    /// How alike two songs are: genres, artist, era, mood and, when both were analyzed, tempo, key and character.
    /// </summary>
    /// <param name="a">A song.</param>
    /// <param name="b">Another song.</param>
    /// <returns>The higher, the more alike.</returns>
    public static double Similarity(RadioSong a, RadioSong b)
    {
        // Loops, not LINQ: a radio compares every song of the library several times
        var genres = a.Genres.Count > 0 ? (double)Shared(a.Genres, b.Genres) / a.Genres.Count : 0;
        var sameArtist = Shared(a.Artists, b.Artists) > 0 ? 1 : 0;
        var era = a.Year.HasValue && b.Year.HasValue ? Math.Max(0, 1 - (Math.Abs(a.Year.Value - b.Year.Value) / 15.0)) : 0;
        var sound = a.Sound is not null && b.Sound is not null ? SoundSimilarity(a.Sound, b.Sound) : 0;
        var mood = 1 - Distance(a.Energy, a.Positivity, b.Energy, b.Positivity);
        if (a.Heard is not { } heardA || b.Heard is not { } heardB)
        {
            return (genres * 3) + (sameArtist * 1.2) + (era * 0.6) + (mood * 2) + sound;
        }

        // Both were listened to by the model: how they sound weighs most, the tags of genre (often only "Pop") less
        return (genres * 1.2) + (sameArtist * 1.2) + (era * 0.6) + mood + (sound * 0.6) + Heard(heardA, heardB);
    }

    /// <summary>
    /// How alike two songs sound to the model that listened to them: close in the map, the same styles, both sung (or
    /// both instrumental) in the same language and of a similar mood. From about -1.5 to 7.
    /// </summary>
    /// <param name="a">A song.</param>
    /// <param name="b">Another song.</param>
    /// <returns>The higher, the more alike.</returns>
    public static double Heard(MusicSound a, MusicSound b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        // Below 0.3 the map says nothing (songs of different worlds); from there up, closer is much more alike
        var close = Math.Max(0, (a.Closeness(b) - 0.3) / 0.7);
        var styles = a.Styles.Count == 0 ? 0 : (double)Shared(a.Styles, b.Styles) / a.Styles.Count;
        var voice = Math.Abs(a.Voice - b.Voice) > 0.6 ? -0.6 : 0;
        var language = a.OtherLanguage(b) ? -0.8 : a.Language is not null && a.Language == b.Language ? 0.4 : 0;
        var mood = 1 - ((Math.Abs(a.Party - b.Party) + Math.Abs(a.Relaxed - b.Relaxed) + Math.Abs(a.Happy - b.Happy) + Math.Abs(a.Sad - b.Sad) + Math.Abs(a.Aggressive - b.Aggressive)) / 5);
        return (close * 4.5) + styles + voice + language + mood;
    }

    /// <summary>
    /// How well a song follows another without breaking the ambiance, from 0 to 1: the tempo (half or double also
    /// mixes), the character of the sound (energy, how danceable, bright, acoustic, loud and compressed it is), the key
    /// and the genres. An artist that plays several styles has songs that fit and songs that do not; this tells them apart.
    /// </summary>
    /// <param name="from">The song that plays.</param>
    /// <param name="to">The song that would come next.</param>
    /// <returns>1 when it continues the ambiance, 0 when it breaks it.</returns>
    public static double Fit(RadioSong from, RadioSong to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var union = Math.Max(from.Genres.Count, to.Genres.Count);
        // Without genres on either, nothing is known: neither for nor against
        var genres = union == 0 ? 0.5 : (double)Shared(from.Genres, to.Genres) / union;
        if (from.Sound is not { } a || to.Sound is not { } b)
        {
            // Not analyzed: only the mood (energy and positivity) and the genres
            var mood = Math.Max(0, 1 - (Distance(from.Energy, from.Positivity, to.Energy, to.Positivity) / 0.8));
            return (mood * 0.6) + (genres * 0.4);
        }

        var tempo = 0.5;
        if (a.Bpm is double bpmA && b.Bpm is double bpmB && bpmA > 0 && bpmB > 0)
        {
            var ratio = Math.Abs(Math.Log2(bpmA / bpmB));
            tempo = Math.Max(0, 1 - (Math.Min(ratio, Math.Abs(ratio - 1)) / 0.2));
        }

        var character = 1 - ((Math.Abs(a.Energy - b.Energy) * 0.3)
            + (Math.Abs(a.Danceability - b.Danceability) * 0.15)
            + (Math.Abs(a.Brightness - b.Brightness) * 0.2)
            + (Math.Abs(a.Acoustic - b.Acoustic) * 0.2)
            + (Math.Min(1, Math.Abs(a.Loudness - b.Loudness) / 12) * 0.1)
            + (Math.Min(1, Math.Abs(a.Dynamics - b.Dynamics) / 10) * 0.05));
        // A big change of energy or of acoustic sound is felt even if the rest is alike
        var jump = Math.Max(Math.Abs(a.Energy - b.Energy), Math.Abs(a.Acoustic - b.Acoustic));
        var leap = jump > 0.4 ? (jump - 0.4) * 1.5 : 0;
        var key = KeysMatch(a.Camelot, b.Camelot) ? 1 : 0;
        if (from.Heard is not { } heardA || to.Heard is not { } heardB)
        {
            return Math.Clamp((character * 0.5) + (tempo * 0.2) + (key * 0.1) + (genres * 0.2) - leap, 0, 1);
        }

        // Listened to by the model: the place in the map replaces the tags of genre, and a change of language or from a
        // sung song to an instrumental one (or back) is felt
        var close = Math.Max(0, (heardA.Closeness(heardB) - 0.3) / 0.7);
        var change = (heardA.OtherLanguage(heardB) ? 0.1 : 0) + (Math.Abs(heardA.Voice - heardB.Voice) > 0.6 ? 0.1 : 0);
        var heard = (character * 0.35) + (tempo * 0.15) + (key * 0.1) + (genres * 0.05) + (close * 0.35) - leap - change;
        return Math.Clamp(heard, 0, 1);
    }

    /// <summary>
    /// How well a song continues the ambiance of the last ones: the last weighs most, but the two before also count,
    /// so the radio does not drift away step by step.
    /// </summary>
    /// <param name="taken">The songs so far, the last one last.</param>
    /// <param name="song">The song that would come next.</param>
    /// <returns>From 0 to 1; 1 when there is nothing before.</returns>
    public static double Flow(IReadOnlyList<RadioSong> taken, RadioSong song)
    {
        ArgumentNullException.ThrowIfNull(taken);
        double total = 0;
        double weights = 0;
        double weight = 0.5;
        for (var i = taken.Count - 1; i >= 0 && i >= taken.Count - 3; i--)
        {
            total += Fit(taken[i], song) * weight;
            weights += weight;
            weight = weight == 0.5 ? 0.3 : 0.2;
        }

        return weights == 0 ? 1 : total / weights;
    }

    /// <summary>
    /// Whether two keys (Camelot, "8A") sound well together: the same one, a neighbour on the wheel, or its relative.
    /// </summary>
    /// <param name="a">A key.</param>
    /// <param name="b">Another key.</param>
    /// <returns>True when they mix well.</returns>
    public static bool KeysMatch(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return true;
        }

        if (a.Length < 2 || b.Length < 2
            || !int.TryParse(a.AsSpan(0, a.Length - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var numberA)
            || !int.TryParse(b.AsSpan(0, b.Length - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var numberB))
        {
            return false;
        }

        var apart = Math.Abs(numberA - numberB);
        return a[^1] == b[^1] ? apart is 1 or 11 : apart == 0;
    }

    /// <summary>The distance between two points of energy and positivity.</summary>
    /// <param name="energyA">Energy of the first.</param>
    /// <param name="positivityA">Positivity of the first.</param>
    /// <param name="energyB">Energy of the second.</param>
    /// <param name="positivityB">Positivity of the second.</param>
    /// <returns>The distance.</returns>
    public static double Distance(double energyA, double positivityA, double energyB, double positivityB)
        => Math.Sqrt(Math.Pow(energyA - energyB, 2) + Math.Pow(positivityA - positivityB, 2));

    private static int Shared(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var shared = 0;
        for (var i = 0; i < a.Count; i++)
        {
            for (var j = 0; j < b.Count; j++)
            {
                if (string.Equals(a[i], b[j], StringComparison.OrdinalIgnoreCase))
                {
                    shared++;
                    break;
                }
            }
        }

        return shared;
    }

    private static double SoundSimilarity(MusicAudioFeatures a, MusicAudioFeatures b)
    {
        double tempo = 0;
        if (a.Bpm is double bpmA && b.Bpm is double bpmB && bpmA > 0 && bpmB > 0)
        {
            // Half or double the speed also mixes well
            var ratio = Math.Abs(Math.Log2(bpmA / bpmB));
            tempo = Math.Max(0, 1 - (Math.Min(ratio, Math.Abs(ratio - 1)) / 0.12));
        }

        var character = 1 - ((Math.Abs(a.Energy - b.Energy) + Math.Abs(a.Danceability - b.Danceability) + Math.Abs(a.Brightness - b.Brightness) + Math.Abs(a.Acoustic - b.Acoustic)) / 4);
        return (tempo * 1.4) + (KeysMatch(a.Camelot, b.Camelot) ? 0.9 : 0) + (character * 2.2);
    }

    /// <summary>The candidates of a radio with their score, before keeping the artists apart.</summary>
    private static IEnumerable<(RadioSong Song, double Score)> Ranked(
        List<RadioSong> playable,
        IReadOnlyCollection<RadioSong> all,
        RadioListener listener,
        MusicRadioRequest request,
        RadioSong? seed,
        Random random)
    {
        Func<RadioSong, double>? score = request.Kind switch
        {
            MusicRadioKind.Track when seed is not null => s => Similarity(seed, s),
            MusicRadioKind.Album when request.SeedId is { } albumId => LikeAny(all.Where(s => s.AlbumId == albumId).Take(6).ToList(), excludeAlbum: albumId),
            MusicRadioKind.DeepCuts => DeepCuts(all, listener),
            MusicRadioKind.Mood when !string.IsNullOrEmpty(request.Mood) => s => string.Equals(s.Mood, request.Mood, StringComparison.OrdinalIgnoreCase) ? 1 : double.NaN,
            MusicRadioKind.Genre when !string.IsNullOrEmpty(request.Genre) => s => s.Genres.Any(g => g.Contains(request.Genre, StringComparison.OrdinalIgnoreCase)) ? 1 : double.NaN,
            _ => null
        };

        if (score is null)
        {
            return [];
        }

        var (jitter, bonus) = Personality(request.Dj, seed);
        return playable
            .Where(s => s.Id != seed?.Id)
            .Select(s => (Song: s, Base: score(s)))
            .Where(c => !double.IsNaN(c.Base))
            .Select(c => (c.Song, Score: c.Base + bonus(c.Song, listener) + (random.NextDouble() * jitter)))
            .OrderByDescending(c => c.Score);
    }

    /// <summary>How alike a song is to the closest of some songs (an album, favorites), never one of the album itself.</summary>
    private static Func<RadioSong, double> LikeAny(List<RadioSong> anchors, Guid? excludeAlbum = null)
        => s => anchors.Count == 0 || s.AlbumId == excludeAlbum ? double.NaN : anchors.Max(a => Similarity(a, s));

    /// <summary>
    /// Gets how much a song played some time ago should wait before it comes back in a radio or a mix.
    /// </summary>
    /// <param name="since">How long ago it was played.</param>
    /// <returns>3 the same day, 1.5 within three days, 0.6 within a week, then 0.</returns>
    public static double Staleness(TimeSpan since)
        => since < TimeSpan.FromDays(1) ? 3
            : since < TimeSpan.FromDays(3) ? 1.5
            : since < TimeSpan.FromDays(7) ? 0.6
            : 0;

    /// <summary>
    /// The whole library, different each time: one style of the taste, by lot (<see cref="StyleToOpen"/>), and a handful
    /// of the liked songs of that style, each of a different artist,
    /// opens a wide circle of the songs that sound like them (a few of each artist), drawn by lot, three known songs of
    /// every ten and the rest never played. The artists heard these days wait, and <see cref="Pick"/> keeps the ambiance.
    /// Before, the best scores always won and the songs already played scored more: the radio went round the same few
    /// artists.
    /// </summary>
    private static List<Guid> Library(IReadOnlyCollection<RadioSong> all, List<RadioSong> playable, RadioListener listener, MusicRadioRequest request, List<RadioSong> recent, Random random)
    {
        var now = DateTime.UtcNow;
        var liked = all.Where(s => listener.Favorites.Contains(s.Id) || listener.Plays(s.Id) >= 2).ToList();
        var style = StyleToOpen(liked, listener, recent, now, random);
        var anchors = liked
            .Where(s => style is null || string.Equals(StyleOf(s), style, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => random.Next())
            .DistinctBy(s => s.Artist, StringComparer.OrdinalIgnoreCase)
            .Take(LibraryAnchors)
            .ToList();
        if (anchors.Count > 0 && anchors.Count < LibraryAnchors / 2)
        {
            // A small style: the liked songs that sound most like it join it, of other artists
            var artists = new HashSet<string>(anchors.Select(a => a.Artist), StringComparer.OrdinalIgnoreCase);
            var seeds = anchors.ToList();
            anchors.AddRange(liked
                .Where(s => !artists.Contains(s.Artist))
                .OrderByDescending(s => seeds.Max(a => Similarity(a, s)))
                .DistinctBy(s => s.Artist, StringComparer.OrdinalIgnoreCase)
                .Take((LibraryAnchors / 2) - anchors.Count));
        }

        if (anchors.Count == 0)
        {
            // Nothing liked yet: any song, by lot
            anchors = all.OrderBy(_ => random.Next()).Take(LibraryAnchors).ToList();
        }

        var tired = TiredArtists(all, listener, now);
        var (_, bonus) = Personality(request.Dj, null);

        // The circle: the songs closest to the taste (with what the DJ prefers), a few of each artist
        var circle = playable
            .Select(s => (Song: s, Taste: (anchors.Max(a => Similarity(a, s)) / 3) + bonus(s, listener)))
            .OrderByDescending(c => c.Taste)
            .GroupBy(c => c.Song.Artist, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.Take(LibraryPerArtist))
            .OrderByDescending(c => c.Taste)
            .Take(LibraryCircle)
            .ToList();
        if (circle.Count == 0)
        {
            return [];
        }

        // By lot, weighted: closer to the taste, likelier; an artist heard these days, much less; a song played these
        // days, less still (Efraimidis–Spirakis: each takes random^(1/weight), the highest first)
        var low = circle.Min(c => c.Taste);
        var high = circle.Max(c => c.Taste);
        double Weight((RadioSong Song, double Taste) c)
        {
            var closeness = high > low ? (c.Taste - low) / (high - low) : 1;
            var weight = 0.25 + closeness;
            if (tired.TryGetValue(c.Song.Artist, out var tiredness))
            {
                weight *= 1 - tiredness;
            }

            return weight / (1 + listener.Staleness(c.Song.Id, now));
        }

        var drawn = circle
            .Select(c => (c.Song, Key: Math.Pow(random.NextDouble(), 1 / Math.Max(Weight(c), 0.01))))
            .OrderByDescending(c => c.Key)
            .Select(c => c.Song)
            .ToList();
        // A song played today does not take the place of a known one: it goes last, for when nothing else is left
        bool Today(RadioSong s) => listener.Staleness(s.Id, now) >= Staleness(TimeSpan.Zero);
        bool Known(RadioSong s) => listener.Plays(s.Id) > 0 || listener.Favorites.Contains(s.Id);
        var known = new Queue<RadioSong>(drawn.Where(s => Known(s) && !Today(s)));
        var fresh = new Queue<RadioSong>(drawn.Where(s => !Known(s)));
        var last = drawn.Where(s => Known(s) && Today(s));

        // Three known songs of every ten; Pick then chooses within a window of them by the ambiance, so the order
        // only says which come first, not which one plays next (the score is the same for all)
        var ordered = new List<(RadioSong Song, double Score)>(drawn.Count);
        for (var i = 0; known.Count > 0 || fresh.Count > 0; i++)
        {
            var wantKnown = i % 10 is 0 or 4 or 7;
            var from = (wantKnown && known.Count > 0) || fresh.Count == 0 ? known : fresh;
            ordered.Add((from.Dequeue(), 0));
        }

        ordered.AddRange(last.Select(s => (s, 0.0)));
        return Pick(ordered, recent, request.Limit);
    }

    /// <summary>
    /// The style of a song: the first one its sound was heard as (Essentia), or else its first genre; empty when unknown.
    /// </summary>
    /// <param name="song">The song.</param>
    /// <returns>The style.</returns>
    internal static string StyleOf(RadioSong song)
        => song.Heard?.Styles.FirstOrDefault(s => s.Length > 0) ?? song.Genres.FirstOrDefault(g => g.Length > 0) ?? string.Empty;

    /// <summary>
    /// The style of the taste a radio of the library opens with: by lot, the styles of more liked songs likelier but
    /// not by much (the root of how many), and the styles heard today less, so it does not always open with the largest
    /// one. A radio that goes on (its last songs are known) keeps the style it has.
    /// </summary>
    /// <param name="liked">The liked songs.</param>
    /// <param name="listener">The listener.</param>
    /// <param name="recent">The last songs of the queue, when the radio goes on.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="random">The randomness.</param>
    /// <returns>The style, or null when none is known.</returns>
    internal static string? StyleToOpen(IReadOnlyCollection<RadioSong> liked, RadioListener listener, IReadOnlyCollection<RadioSong> recent, DateTime now, Random random)
    {
        var styles = liked
            .GroupBy(StyleOf, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() >= 2)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        if (styles.Count == 0)
        {
            return null;
        }

        var going = recent
            .Select(StyleOf)
            .Where(styles.ContainsKey)
            .GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .MaxBy(g => g.Count())?.Key;
        if (going is not null)
        {
            return going;
        }

        // Efraimidis–Spirakis again: random^(1/weight), the highest wins
        return styles
            .Select(s =>
            {
                var today = s.Value.Count(song => listener.Staleness(song.Id, now) >= Staleness(TimeSpan.Zero));
                var weight = Math.Sqrt(s.Value.Count) / (1 + today);
                return (s.Key, Draw: Math.Pow(random.NextDouble(), 1 / weight));
            })
            .MaxBy(s => s.Draw)
            .Key;
    }

    /// <summary>
    /// The artists heard these days, and how much they wait (0–0.85): those of many songs played today, the most.
    /// </summary>
    /// <param name="all">Every song.</param>
    /// <param name="listener">The listener.</param>
    /// <param name="now">Now (UTC).</param>
    /// <returns>For each artist heard, how much less likely it is.</returns>
    internal static Dictionary<string, double> TiredArtists(IReadOnlyCollection<RadioSong> all, RadioListener listener, DateTime now)
    {
        var heard = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (listener.LastPlayed is null || listener.LastPlayed.Count == 0)
        {
            return heard;
        }

        foreach (var song in all)
        {
            var staleness = listener.Staleness(song.Id, now);
            if (staleness > 0 && song.Artist.Length > 0)
            {
                heard[song.Artist] = heard.GetValueOrDefault(song.Artist) + staleness;
            }
        }

        // Played today once: 3 → 0.5; three songs today or more: 0.85
        return heard.ToDictionary(h => h.Key, h => Math.Min(0.85, h.Value / 6), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Songs played 0–2 times by the artists the listener likes.</summary>
    private static Func<RadioSong, double> DeepCuts(IReadOnlyCollection<RadioSong> all, RadioListener listener)
    {
        var liked = all
            .Where(s => listener.Favorites.Contains(s.Id) || listener.Plays(s.Id) >= 3)
            .SelectMany(s => s.Artists)
            .GroupBy(a => a, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return s => listener.Plays(s.Id) > 2 || !s.Artists.Any(liked.ContainsKey)
            ? double.NaN
            : Math.Log(1 + s.Artists.Sum(a => liked.GetValueOrDefault(a))) - listener.Plays(s.Id);
    }

    /// <summary>40 % of the artist and 60 % of artists like it, mixed: A, O, O, A, O…</summary>
    private static List<Guid> Artist(IReadOnlyCollection<RadioSong> all, List<RadioSong> playable, RadioListener listener, MusicRadioRequest request, string? seedArtist, List<RadioSong> recent, Random random)
    {
        // Started from a song, the radio of its artist
        var seedSong = request.SeedId is { } id ? all.FirstOrDefault(s => s.Id == id) : null;
        var name = seedArtist ?? seedSong?.Artist ?? string.Empty;
        if (name.Length == 0)
        {
            return [];
        }

        bool IsOwn(RadioSong s) => s.Artists.Contains(name, StringComparer.OrdinalIgnoreCase);
        var own = all.Where(IsOwn).ToList();
        var (jitter, bonus) = Personality(request.Dj, seedSong);
        var anchors = own.OrderBy(_ => random.Next()).Take(6).ToList();
        var like = LikeAny(anchors);

        var mine = playable.Where(IsOwn)
            .OrderByDescending(s => Math.Log(1 + listener.Plays(s.Id)) + (listener.Favorites.Contains(s.Id) ? 1 : 0) + (random.NextDouble() * (1 + jitter)))
            .ToList();
        var others = Pick(
            playable.Where(s => !IsOwn(s)).Select(s => (s, like(s) + bonus(s, listener) + (random.NextDouble() * jitter))).OrderByDescending(c => c.Item2),
            recent,
            request.Limit);

        var result = new List<Guid>(request.Limit);
        int m = 0, o = 0;
        for (var i = 0; result.Count < request.Limit && (m < mine.Count || o < others.Count); i++)
        {
            // Two of every five are the artist's: positions 0 and 3
            var wantOwn = i % 5 is 0 or 3;
            if ((wantOwn && m < mine.Count) || o >= others.Count)
            {
                result.Add(mine[m++].Id);
            }
            else
            {
                result.Add(others[o++]);
            }
        }

        return result;
    }

    /// <summary>By year from the oldest, within a decade or the whole library, a few songs of each year.</summary>
    private static List<Guid> TimeTravel(List<RadioSong> playable, int? decade, List<RadioSong> recent, int limit, Random random)
    {
        var start = recent.LastOrDefault()?.Year ?? decade ?? int.MinValue;
        var candidates = playable
            .Where(s => s.Year.HasValue && (decade is null || (s.Year >= decade && s.Year < decade + 10)) && s.Year >= start)
            .GroupBy(s => s.Year!.Value)
            .OrderBy(g => g.Key)
            .SelectMany(g => g.OrderBy(_ => random.Next()).Take(3))
            .Select((s, i) => (s, (double)-i));
        return Pick(candidates, recent, limit);
    }

    /// <summary>From one song to another: each step closer in energy, positivity and tempo, in a key that follows.</summary>
    private static List<Guid> Adventure(List<RadioSong> playable, RadioSong? from, RadioSong? to, List<RadioSong> recent, int limit)
    {
        if (from is null || to is null)
        {
            return [];
        }

        var result = new List<Guid>(limit);
        var taken = new List<RadioSong>(recent) { from };
        var pool = playable.Where(s => s.Id != from.Id && s.Id != to.Id).ToList();
        for (var step = 1; step < limit && pool.Count > 0; step++)
        {
            var t = (double)step / limit;
            var energy = Lerp(from.Energy, to.Energy, t);
            var positivity = Lerp(from.Positivity, to.Positivity, t);
            var bpm = from.Sound?.Bpm is double a && to.Sound?.Bpm is double b ? Lerp(a, b, t) : (double?)null;
            var previous = taken[^1];

            // The closest few to this step (one pass over the library), then the one that fits after the previous
            var closest = new PriorityQueue<RadioSong, double>(AdventureNearest + 1, Comparer<double>.Create((x, y) => y.CompareTo(x)));
            foreach (var s in pool)
            {
                var distance = Distance(s.Energy, s.Positivity, energy, positivity)
                    + (bpm is double target && s.Sound?.Bpm is double own ? Math.Abs(own - target) / 200 : 0.1);
                closest.Enqueue(s, distance);
                if (closest.Count > AdventureNearest)
                {
                    closest.Dequeue();
                }
            }

            var near = closest.UnorderedItems.ToList();
            var next = near
                .Where(c => !TooSoon(c.Element, taken))
                .OrderBy(c => c.Priority - (KeysFollow(previous, c.Element) ? 0.08 : 0))
                .Select(c => c.Element)
                .FirstOrDefault();
            if (next is null)
            {
                break;
            }

            result.Add(next.Id);
            taken.Add(next);
            pool.Remove(next);
        }

        result.Add(to.Id);
        return result;
    }

    /// <summary>
    /// Takes the best songs keeping each artist away for <see cref="ArtistSpacing"/> songs and, among the best ones,
    /// the one that keeps the ambiance (<see cref="Flow"/>) and whose key follows the song before. A song that breaks the
    /// ambiance waits while there are others that keep it.
    /// </summary>
    internal static List<Guid> Pick(IEnumerable<(RadioSong Song, double Score)> ranked, List<RadioSong> recent, int limit)
    {
        var result = new List<Guid>(limit);
        var taken = new List<RadioSong>(recent);
        var window = new List<(RadioSong Song, double Score)>(Window);
        using var source = ranked.GetEnumerator();
        var more = true;
        while (result.Count < limit)
        {
            while (more && window.Count < Window)
            {
                more = source.MoveNext();
                if (more)
                {
                    window.Add(source.Current);
                }
            }

            var previous = taken.LastOrDefault();
            var open = window
                .Where(c => !TooSoon(c.Song, taken))
                .Select(c => (c.Song, c.Score, Flow: Flow(taken, c.Song)))
                .ToList();
            // While some keep the ambiance, the ones that break it wait (they can come when the music gets there)
            var smooth = open.Any(c => c.Flow >= SmoothFlow) ? open.Where(c => c.Flow >= SmoothFlow) : open;
            var choice = smooth
                .Select(c => (c.Song, Score: c.Score + (c.Flow * FlowWeight) + (previous is not null && KeysFollow(previous, c.Song) ? 0.5 : 0)))
                .OrderByDescending(c => c.Score)
                .Select(c => c.Song)
                .FirstOrDefault();
            if (choice is null)
            {
                if (!more || window.Count == 0)
                {
                    break;
                }

                // Every song in the window is of a recent artist: look further
                window.RemoveAt(0);
                continue;
            }

            result.Add(choice.Id);
            taken.Add(choice);
            window.RemoveAll(c => c.Song.Id == choice.Id);
        }

        return result;
    }

    private static bool TooSoon(RadioSong song, List<RadioSong> taken)
    {
        for (var i = Math.Max(0, taken.Count - (ArtistSpacing - 1)); i < taken.Count; i++)
        {
            if (Shared(taken[i].Artists, song.Artists) > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool KeysFollow(RadioSong a, RadioSong b)
        => a.Sound is { } x && b.Sound is { } y && KeysMatch(x.Camelot, y.Camelot);

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    /// <summary>How much randomness the DJ allows and what it prefers.</summary>
    private static (double Jitter, Func<RadioSong, RadioListener, double> Bonus) Personality(MusicDj dj, RadioSong? seed) => dj switch
    {
        MusicDj.Explorer => (1.2, (s, l) => l.Plays(s.Id) == 0 ? 0.8 : -Math.Log(1 + l.Plays(s.Id)) / 2),
        MusicDj.Energy => (0.4, (s, _) => ((s.Sound?.Danceability ?? s.Energy) + s.Energy) * 1.5),
        MusicDj.Decades => (0.5, (s, _) => seed?.Year is int y && s.Year is int own ? Math.Min(Math.Abs(own - y), 30) / 15.0 : 0),
        MusicDj.Calm => (0.4, (s, _) => (1 - s.Energy) * 2.5),
        _ => (0.15, (_, _) => 0)
    };
}
