using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Extensions.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.MusicHub;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// Live radio on the internet with the directory of radio-browser.info (see <see cref="ILiveRadioService"/>).
/// </summary>
public sealed class LiveRadioService : ILiveRadioService, IDisposable
{
    private const int MaxFavorites = 100;
    private const int MaxSearchesKept = 200;

    // The directory asks for a name that says which program asks; no data of the user goes with it
    private const string ClientName = "JellyfinCosmic/1.0";

    // all.api answers from any of its servers; the others, if that one fails
    private static readonly string[] _directories =
    [
        "https://all.api.radio-browser.info",
        "https://de1.api.radio-browser.info",
        "https://fi1.api.radio-browser.info",
        "https://de2.api.radio-browser.info"
    ];

    private static readonly TimeSpan SearchKeptFor = TimeSpan.FromHours(1);
    private static readonly TimeSpan DirectoryTimeout = TimeSpan.FromSeconds(12);

    private readonly IApplicationPaths _paths;
    private readonly ILogger<LiveRadioService> _logger;
    private readonly HttpClient _client;
    private readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<LiveStation> Stations)> _searches = new();
    private readonly ConcurrentDictionary<string, LiveStation> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _favoritesLock = new();
    private Dictionary<Guid, List<LiveStation>>? _favorites;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveRadioService"/> class.
    /// </summary>
    /// <param name="paths">The paths of the server.</param>
    /// <param name="logger">The logger.</param>
    public LiveRadioService(IApplicationPaths paths, ILogger<LiveRadioService> logger)
    {
        _paths = paths;
        _logger = logger;
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = ConnectToInternetAsync,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxAutomaticRedirections = 5
        };

        // A station sounds for hours: only the wait for its answer has a limit, not the sound
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ClientName);
    }

    private string FavoritesPath => Path.Combine(_paths.DataPath, "live-radio-favorites.json");

    /// <inheritdoc />
    public async Task<IReadOnlyList<LiveStation>> SearchAsync(string? countryCode, string? tag, string? name, int limit, CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, 100);
        var query = new List<string> { "hidebroken=true", "order=clickcount", "reverse=true", "limit=" + (limit * 2).ToString(CultureInfo.InvariantCulture) };
        if (countryCode?.Trim() is { Length: 2 } code && code.All(char.IsAsciiLetter))
        {
            query.Add("countrycode=" + code.ToUpperInvariant());
        }

        if (Clean(tag) is { } t)
        {
            query.Add("tag=" + Uri.EscapeDataString(t.ToLowerInvariant()));
        }

        if (Clean(name) is { } n)
        {
            query.Add("name=" + Uri.EscapeDataString(n));
        }

        var path = "/json/stations/search?" + string.Join('&', query);
        if (_searches.TryGetValue(path, out var kept) && DateTime.UtcNow - kept.At < SearchKeptFor)
        {
            return kept.Stations.Take(limit).ToList();
        }

        var found = await AskDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            // The directory did not answer: what was found before, even if old, is better than nothing
            return kept.Stations?.Take(limit).ToList() ?? [];
        }

        var stations = LiveRadio.Playable(found);
        foreach (var s in stations)
        {
            _known[s.Id] = s;
        }

        if (_searches.Count >= MaxSearchesKept)
        {
            _searches.Clear();
        }

        _searches[path] = (DateTime.UtcNow, stations);
        return stations.Take(limit).ToList();
    }

    /// <inheritdoc />
    public async Task<LiveStation?> GetAsync(string id, CancellationToken cancellationToken)
    {
        if (!LiveRadio.IsId(id))
        {
            return null;
        }

        if (_known.TryGetValue(id, out var known))
        {
            return known;
        }

        lock (_favoritesLock)
        {
            var favorite = LoadFavorites().Values.SelectMany(f => f).FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (favorite is not null)
            {
                return favorite;
            }
        }

        var found = await AskDirectoryAsync("/json/stations/byuuid/" + id.ToLowerInvariant(), cancellationToken).ConfigureAwait(false);
        var station = found is null ? null : LiveRadio.Playable(found).FirstOrDefault();
        if (station is not null)
        {
            _known[station.Id] = station;
        }

        return station;
    }

    /// <inheritdoc />
    public IReadOnlyList<LiveStation> GetFavorites(Guid userId)
    {
        lock (_favoritesLock)
        {
            return LoadFavorites().TryGetValue(userId, out var own) ? own.ToList() : [];
        }
    }

    /// <inheritdoc />
    public async Task<LiveStation?> AddFavoriteAsync(Guid userId, string id, CancellationToken cancellationToken)
    {
        var station = await GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (station is null)
        {
            return null;
        }

        lock (_favoritesLock)
        {
            var all = LoadFavorites();
            var own = all.TryGetValue(userId, out var list) ? list : [];
            own.RemoveAll(s => s.Id.Equals(station.Id, StringComparison.OrdinalIgnoreCase));
            own.Insert(0, station);
            if (own.Count > MaxFavorites)
            {
                own.RemoveRange(MaxFavorites, own.Count - MaxFavorites);
            }

            all[userId] = own;
            SaveFavorites(all);
        }

        return station;
    }

    /// <inheritdoc />
    public bool RemoveFavorite(Guid userId, string id)
    {
        lock (_favoritesLock)
        {
            var all = LoadFavorites();
            if (!all.TryGetValue(userId, out var own) || own.RemoveAll(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) == 0)
            {
                return false;
            }

            SaveFavorites(all);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<HttpResponseMessage> OpenAsync(string url, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void CountPlay(string id)
    {
        if (!LiveRadio.IsId(id))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(DirectoryTimeout);
                using var response = await _client.GetAsync(_directories[0] + "/json/url/" + id.ToLowerInvariant(), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                _logger.LogDebug(ex, "The directory of radio stations did not count a play");
            }
        });
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private static string? Clean(string? text)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t[..Math.Min(t.Length, 60)];
    }

    /// <summary>Connects only to addresses on the internet, also after a redirection.</summary>
    private static async ValueTask<Stream> ConnectToInternetAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        var address = addresses.FirstOrDefault(LiveRadio.IsPublic)
            ?? throw new HttpRequestException("The station is not on the internet");
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task<List<RadioBrowserStation>?> AskDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        foreach (var directory in _directories)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(DirectoryTimeout);
                using var response = await _client.GetAsync(directory + path, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    return await JsonSerializer.DeserializeAsync<List<RadioBrowserStation>>(stream, JsonDefaults.Options, timeout.Token).ConfigureAwait(false) ?? [];
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                _logger.LogDebug(ex, "A server of the directory of radio stations did not answer");
            }
        }

        _logger.LogWarning("The directory of radio stations could not be reached");
        return null;
    }

    private Dictionary<Guid, List<LiveStation>> LoadFavorites()
    {
        if (_favorites is not null)
        {
            return _favorites;
        }

        try
        {
            if (File.Exists(FavoritesPath))
            {
                using var stream = File.OpenRead(FavoritesPath);
                _favorites = JsonSerializer.Deserialize<Dictionary<Guid, List<LiveStation>>>(stream, JsonDefaults.Options);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "The favorite radio stations could not be read");
        }

        _favorites ??= [];
        return _favorites;
    }

    private void SaveFavorites(Dictionary<Guid, List<LiveStation>> all)
    {
        var temporary = FavoritesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, all, JsonDefaults.Options);
        }

        File.Move(temporary, FavoritesPath, true);
        _favorites = all;
    }
}
