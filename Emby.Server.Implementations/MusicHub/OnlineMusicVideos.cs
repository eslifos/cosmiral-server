using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Xml.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Extensions.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Discovery;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MusicHub;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// Finds the official video of a song without the search of IMVDb, which is shut down: the artist's MusicBrainz id
/// leads to its IMVDb page (a link MusicBrainz keeps), that page lists the artist's videos with their ids and song
/// names, and the API of IMVDb tells the chosen one's director, year and YouTube key. The server downloads it with the
/// trailers' downloader, so the app plays it itself. One request at a time, spaced as MusicBrainz asks.
/// </summary>
public sealed partial class OnlineMusicVideos : IOnlineMusicVideos, IDisposable
{
    private const string ClientName = "CosmicMusic/1.0";
    private const string ApiBase = "https://imvdb.com/api/v1/";
    private const string PluginSettingsFile = "Jellyfin.Plugin.IMVDb.xml";

    private static readonly TimeSpan _artistFoundFor = TimeSpan.FromDays(30);
    private static readonly TimeSpan _artistMissingFor = TimeSpan.FromDays(10);
    private static readonly TimeSpan _videoFor = TimeSpan.FromDays(60);
    private static readonly TimeSpan _musicBrainzSpacing = TimeSpan.FromMilliseconds(1100);
    private static readonly TimeSpan _imvdbSpacing = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan _backOff = TimeSpan.FromMinutes(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ITrailerVideoService _downloader;
    private readonly IApplicationPaths _paths;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<OnlineMusicVideos> _logger;
    private readonly Channel<Job> _jobs = Channel.CreateUnbounded<Job>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<string, byte> _queued = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _network = new(1, 1);
    private readonly SemaphoreSlim _download = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private Store? _store;
    private string? _key;
    private bool _keyRead;
    private DateTime _nextMusicBrainz = DateTime.MinValue;
    private DateTime _nextImvdb = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="OnlineMusicVideos"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="downloader">The downloader of the trailers (YouTube to MP4 in the cache).</param>
    /// <param name="paths">The application paths.</param>
    /// <param name="libraryManager">The library manager (the artists, with their MusicBrainz ids).</param>
    /// <param name="logger">The logger.</param>
    public OnlineMusicVideos(IHttpClientFactory httpClientFactory, ITrailerVideoService downloader, IApplicationPaths paths, ILibraryManager libraryManager, ILogger<OnlineMusicVideos> logger)
    {
        _libraryManager = libraryManager;
        _httpClientFactory = httpClientFactory;
        _downloader = downloader;
        _paths = paths;
        _logger = logger;
        _ = Task.Run(WorkAsync);
    }

    private string StorePath => Path.Combine(_paths.DataPath, "music-online-videos.json");

    private string SettingsPath => Path.Combine(_paths.DataPath, "music-online-videos-settings.json");

    /// <inheritdoc />
    public OnlineMusicVideo? Get(Audio song, bool prepare)
    {
        ArgumentNullException.ThrowIfNull(song);
        var artistId = ArtistId(song);
        var title = SongKey(song.Name);
        if (artistId is null || title.Length == 0 || Key() is null)
        {
            return null;
        }

        var state = Known(artistId, title);
        if (state.Refresh)
        {
            Enqueue(new Job(artistId, title, prepare));
        }

        if (state.Searching)
        {
            return new OnlineMusicVideo(null, null, null, false, true);
        }

        if (state.Video?.YouTube is not { } youTube)
        {
            return null;
        }

        var ready = _downloader.GetCachedVideo(youTube) is not null;
        if (!ready && prepare)
        {
            Enqueue(new Job(artistId, title, true));
        }

        return new OnlineMusicVideo(state.Video.Title, state.Video.Director, state.Video.Year, ready, false);
    }

    /// <inheritdoc />
    public async Task<string?> GetFileAsync(Audio song, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(song);
        var artistId = ArtistId(song);
        var title = SongKey(song.Name);
        if (artistId is null || title.Length == 0 || Key() is null)
        {
            return null;
        }

        var video = await ResolveAsync(artistId, title, cancellationToken).ConfigureAwait(false);
        return video?.YouTube is { } youTube ? await DownloadAsync(youTube, cancellationToken).ConfigureAwait(false) : null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop.Cancel();
        _jobs.Writer.TryComplete();
        _stop.Dispose();
        _network.Dispose();
        _download.Dispose();
    }

    /// <summary>
    /// The MusicBrainz id of the song's artist (the first one when there are several): from the song's tags, its
    /// album, or the artist of the library (most songs do not carry it, their artists do).
    /// </summary>
    private string? ArtistId(Audio song)
    {
        foreach (var provider in new[] { MetadataProvider.MusicBrainzArtist, MetadataProvider.MusicBrainzAlbumArtist })
        {
            if (FirstId(song.GetProviderId(provider) ?? song.AlbumEntity?.GetProviderId(provider)) is { } id)
            {
                return id;
            }
        }

        var name = song.AlbumArtists.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? song.Artists.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        if (name is null)
        {
            return null;
        }

        var artist = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.MusicArtist],
            Name = name,
            Limit = 1
        }).FirstOrDefault();
        return FirstId(artist?.GetProviderId(MetadataProvider.MusicBrainzArtist));
    }

    private static string? FirstId(string? value)
    {
        var first = value?.Split(['/', ';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return first is not null && Guid.TryParse(first, out var id) ? id.ToString("D") : null;
    }

    /// <summary>
    /// The song's title as IMVDb writes it in its addresses, without notes: "Blurred Lines (feat. T.I.)" is
    /// "blurredlines".
    /// </summary>
    internal static string SongKey(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var clean = FeaturingRegex().Replace(MusicNames.CleanTitle(title), string.Empty);
        return MusicNames.Comparable(clean);
    }

    /// <summary>
    /// The videos of an artist on its IMVDb page: the address of each picture is "{id}-{artist}-{song}".
    /// </summary>
    internal static List<VideoRef> ReadArtistPage(string html, string artistSlug)
    {
        var prefix = artistSlug + "-";
        var videos = new List<VideoRef>();
        var seen = new HashSet<long>();
        foreach (Match match in VideoPictureRegex().Matches(html))
        {
            if (!long.TryParse(match.Groups[1].Value, out var id) || !seen.Add(id))
            {
                continue;
            }

            var slug = match.Groups[2].Value;
            // Only the artist's own videos (the page also shows those where it is a guest)
            if (slug.StartsWith(prefix, StringComparison.Ordinal))
            {
                videos.Add(new VideoRef(id, MusicNames.Comparable(slug[prefix.Length..])));
            }
        }

        return videos;
    }

    /// <summary>
    /// What is known of a song now: its video, or that it is still being looked for.
    /// </summary>
    private (bool Searching, bool Refresh, VideoDetails? Video) Known(string artistId, string title)
    {
        var store = Load();
        lock (_lock)
        {
            if (!store.Artists.TryGetValue(artistId, out var artist))
            {
                return (true, true, null);
            }

            // What is known serves while it is asked again
            var refresh = IsOld(artist);
            var match = artist.Videos.FirstOrDefault(v => v.Song == title);
            if (match is null)
            {
                return (false, refresh, null);
            }

            if (!store.Videos.TryGetValue(match.Id, out var video))
            {
                return (true, true, null);
            }

            return (false, refresh || DateTime.UtcNow - video.Checked > _videoFor, video);
        }
    }

    private static bool IsOld(ArtistVideos artist)
        => DateTime.UtcNow - artist.Checked > (artist.Slug is null ? _artistMissingFor : _artistFoundFor);

    private void Enqueue(Job job)
    {
        var key = job.ArtistId + "|" + job.Title + "|" + job.Download;
        if (_queued.TryAdd(key, 0) && !_jobs.Writer.TryWrite(job))
        {
            _queued.TryRemove(key, out _);
        }
    }

    private async Task WorkAsync()
    {
        try
        {
            await foreach (var job in _jobs.Reader.ReadAllAsync(_stop.Token).ConfigureAwait(false))
            {
                _queued.TryRemove(job.ArtistId + "|" + job.Title + "|" + job.Download, out _);
                try
                {
                    var video = await ResolveAsync(job.ArtistId, job.Title, _stop.Token).ConfigureAwait(false);
                    if (job.Download && video?.YouTube is { } youTube)
                    {
                        // Downloads go on their own, one at a time, so the searches of other songs do not wait for them
                        _ = DownloadAsync(youTube, _stop.Token);
                    }
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "The music video of a song could not be looked for");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down
        }
    }

    private async Task<string?> DownloadAsync(string youTube, CancellationToken cancellationToken)
    {
        if (_downloader.GetCachedVideo(youTube) is { } cached)
        {
            return cached;
        }

        await _download.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _downloader.GetVideoAsync(youTube, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The music video {Key} could not be downloaded", youTube);
            return null;
        }
        finally
        {
            _download.Release();
        }
    }

    /// <summary>
    /// The video of a song: the artist's videos (asked again after a while), then the details of the one that matches.
    /// </summary>
    private async Task<VideoDetails?> ResolveAsync(string artistId, string title, CancellationToken cancellationToken)
    {
        var store = Load();
        ArtistVideos? artist;
        lock (_lock)
        {
            store.Artists.TryGetValue(artistId, out artist);
        }

        if (artist is null || IsOld(artist))
        {
            artist = await ReadArtistAsync(artistId, cancellationToken).ConfigureAwait(false) ?? artist;
            if (artist is null)
            {
                return null;
            }

            lock (_lock)
            {
                store.Artists[artistId] = artist;
            }

            Save();
        }

        var match = artist.Videos.FirstOrDefault(v => v.Song == title);
        if (match is null)
        {
            return null;
        }

        VideoDetails? video;
        lock (_lock)
        {
            store.Videos.TryGetValue(match.Id, out video);
        }

        if (video is not null && DateTime.UtcNow - video.Checked < _videoFor)
        {
            return video;
        }

        var read = await ReadVideoAsync(match.Id, cancellationToken).ConfigureAwait(false);
        if (read is null)
        {
            // IMVDb did not answer now: what was known still serves
            return video;
        }

        video = read;

        lock (_lock)
        {
            store.Videos[match.Id] = video;
        }

        Save();
        _logger.LogInformation("Music video found on IMVDb: {Title} ({Year})", video.Title, video.Year);
        return video;
    }

    /// <summary>
    /// The artist's IMVDb page from MusicBrainz, and the videos on it. Null when a site did not answer (it is asked
    /// again later); an artist without a page is kept as such.
    /// </summary>
    private async Task<ArtistVideos?> ReadArtistAsync(string artistId, CancellationToken cancellationToken)
    {
        var json = await GetTextAsync(
            "https://musicbrainz.org/ws/2/artist/" + artistId + "?inc=url-rels&fmt=json",
            true,
            null,
            cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return null;
        }

        string? slug = null;
        using (var document = JsonDocument.Parse(json.Length == 0 ? "{}" : json))
        {
            if (document.RootElement.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array)
            {
                foreach (var relation in relations.EnumerateArray())
                {
                    if (relation.TryGetProperty("url", out var url)
                        && url.TryGetProperty("resource", out var resource)
                        && ArtistPageRegex().Match(resource.GetString() ?? string.Empty) is { Success: true } page)
                    {
                        slug = page.Groups[1].Value;
                        break;
                    }
                }
            }
        }

        if (slug is null)
        {
            return new ArtistVideos(null, DateTime.UtcNow, []);
        }

        var html = await GetTextAsync("https://imvdb.com/n/" + slug, false, null, cancellationToken).ConfigureAwait(false);
        if (html is null)
        {
            return null;
        }

        return new ArtistVideos(slug, DateTime.UtcNow, ReadArtistPage(html, slug));
    }

    private async Task<VideoDetails?> ReadVideoAsync(long id, CancellationToken cancellationToken)
    {
        var key = Key();
        if (key is null)
        {
            return null;
        }

        var json = await GetTextAsync(ApiBase + "video/" + id + "?include=sources,credits", false, key, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var title = root.TryGetProperty("song_title", out var t) ? t.GetString() : null;
        if (string.IsNullOrEmpty(title))
        {
            return null;
        }

        int? year = root.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var number) ? number : null;
        string? director = null;
        if (root.TryGetProperty("directors", out var directors) && directors.ValueKind == JsonValueKind.Array)
        {
            director = directors.EnumerateArray()
                .Select(d => d.TryGetProperty("entity_name", out var name) ? name.GetString() : null)
                .FirstOrDefault(n => !string.IsNullOrEmpty(n));
        }

        string? youTube = null;
        if (root.TryGetProperty("sources", out var sources) && sources.ValueKind == JsonValueKind.Array)
        {
            youTube = sources.EnumerateArray()
                .Where(s => s.TryGetProperty("source", out var name) && name.GetString() == "youtube"
                    && s.TryGetProperty("source_data", out var data) && data.ValueKind == JsonValueKind.String)
                .OrderByDescending(s => s.TryGetProperty("is_primary", out var primary) && primary.ValueKind == JsonValueKind.True)
                .Select(s => s.GetProperty("source_data").GetString())
                .FirstOrDefault(k => !string.IsNullOrEmpty(k));
        }

        return new VideoDetails(title, director, year, youTube, DateTime.UtcNow);
    }

    /// <summary>
    /// A page or answer of MusicBrainz or IMVDb: empty when it does not exist, null when the site did not answer.
    /// </summary>
    private async Task<string?> GetTextAsync(string url, bool musicBrainz, string? key, CancellationToken cancellationToken)
    {
        await _network.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = musicBrainz ? _nextMusicBrainz : _nextImvdb;
            var wait = next - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                if (wait > TimeSpan.FromMinutes(1))
                {
                    // The site asked to wait: not now
                    return null;
                }

                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }

            SetNext(musicBrainz, DateTime.UtcNow + (musicBrainz ? _musicBrainzSpacing : _imvdbSpacing));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_requestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", ClientName);
            if (key is not null)
            {
                request.Headers.TryAddWithoutValidation("IMVDB-APP-KEY", key);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
            }

            using var response = await _httpClientFactory.CreateClient(NamedClient.Default)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return string.Empty;
            }

            if (!response.IsSuccessStatusCode)
            {
                // Too many requests, or the site is down: it waits a while. The address may carry nothing private,
                // the key goes in a header and never into the log
                SetNext(musicBrainz, DateTime.UtcNow + _backOff);
                _logger.LogWarning("{Site} answered {Status}; music videos wait", musicBrainz ? "MusicBrainz" : "IMVDb", (int)response.StatusCode);
                return null;
            }

            return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogDebug(ex, "No answer for a music video");
            return null;
        }
        finally
        {
            _network.Release();
        }
    }

    private void SetNext(bool musicBrainz, DateTime when)
    {
        if (musicBrainz)
        {
            _nextMusicBrainz = when;
        }
        else
        {
            _nextImvdb = when;
        }
    }

    /// <summary>
    /// The IMVDb key: kept with the music settings, taken once from the IMVDb plugin that held it before.
    /// </summary>
    private string? Key()
    {
        if (_keyRead)
        {
            return _key;
        }

        lock (_lock)
        {
            if (_keyRead)
            {
                return _key;
            }

            _keyRead = true;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    using var stream = File.OpenRead(SettingsPath);
                    _key = JsonSerializer.Deserialize<VideoSettings>(stream, JsonDefaults.Options)?.ImvdbKey;
                }

                var plugin = Path.Combine(_paths.PluginConfigurationsPath, PluginSettingsFile);
                if (string.IsNullOrEmpty(_key) && File.Exists(plugin))
                {
                    _key = XDocument.Load(plugin).Root?.Element("ApiKey")?.Value.Trim();
                    if (!string.IsNullOrEmpty(_key))
                    {
                        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new VideoSettings(_key), JsonDefaults.Options));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or System.Xml.XmlException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "The IMVDb key could not be read");
            }

            if (string.IsNullOrEmpty(_key))
            {
                _key = null;
                _logger.LogInformation("No IMVDb key: songs have only the videos stored next to them");
            }

            return _key;
        }
    }

    private Store Load()
    {
        if (_store is not null)
        {
            return _store;
        }

        lock (_lock)
        {
            if (_store is not null)
            {
                return _store;
            }

            try
            {
                if (File.Exists(StorePath))
                {
                    using var stream = File.OpenRead(StorePath);
                    _store = JsonSerializer.Deserialize<Store>(stream, JsonDefaults.Options);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                _logger.LogWarning(ex, "The known music videos could not be read; they are looked for again");
            }

            _store ??= new Store();
            return _store;
        }
    }

    private void Save()
    {
        lock (_lock)
        {
            try
            {
                var temporary = StorePath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(_store, JsonDefaults.Options));
                File.Move(temporary, StorePath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "The known music videos could not be saved");
            }
        }
    }

    [GeneratedRegex(@"imvdb\.com/n/([a-z0-9\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistPageRegex();

    [GeneratedRegex(@"images\.imvdb\.com/video/(\d{4,16})-([a-z0-9\-]+?)(?:_|\.|"")", RegexOptions.IgnoreCase)]
    private static partial Regex VideoPictureRegex();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring)\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex FeaturingRegex();

    internal sealed record VideoRef(long Id, string Song);

    private sealed record Job(string ArtistId, string Title, bool Download);

    private sealed record ArtistVideos(string? Slug, DateTime Checked, List<VideoRef> Videos);

    private sealed record VideoDetails(string Title, string? Director, int? Year, string? YouTube, DateTime Checked);

    private sealed record VideoSettings(string? ImvdbKey);

    private sealed class Store
    {
        public Dictionary<string, ArtistVideos> Artists { get; set; } = new(StringComparer.Ordinal);

        public Dictionary<long, VideoDetails> Videos { get; set; } = [];
    }
}
