using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.CosmiralDj;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using Emby.Server.Implementations.CosmiralAssistant;
using MediaBrowser.Model.CosmiralAssistant;
using MediaBrowser.Model.CosmiralDj;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralDj;

/// <summary>
/// The DJ that talks between the songs of a radio. The app asks for a talk when it puts it in the queue; it is
/// written (Ollama or Gemini) and read (natural voice or Piper) in the background, one at a time, while the songs before it play.
/// </summary>
public sealed class CosmiralDjService : ICosmiralDjService, IDisposable
{
    /// <summary>
    /// The key of the settings in the configuration folder.
    /// </summary>
    public const string ConfigurationKey = "cosmiral-dj";

    // Talks asked and not yet listened to, per user: a radio asks three when it starts and three each time it fills
    private const int MaxPendingPerUser = 12;
    private const int MaxSongsAnnounced = 2;
    private static readonly TimeSpan _keepFor = TimeSpan.FromHours(3);
    private static readonly TimeSpan _pendingFor = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan _waitForAudio = TimeSpan.FromSeconds(75);

    // The model of the DJ is woken when a user with the DJ opens their music, at most this often
    private static readonly TimeSpan _wakeEvery = TimeSpan.FromMinutes(2);
    private DateTime _wokenAt = DateTime.MinValue;

    private readonly IServerConfigurationManager _config;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ILogger<CosmiralDjService> _logger;
    private readonly DjWriter _writer;
    private readonly DjVoice _voice;
    private readonly DjSetup _setup;
    private readonly ConcurrentDictionary<string, DjTalkState> _talks = new();
    // The model and the voices are on small machines: one talk at a time, in the order asked
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly Random _random = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralDjService"/> class.
    /// </summary>
    /// <param name="config">The server configuration.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="logger">The logger.</param>
    public CosmiralDjService(
        IServerConfigurationManager config,
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        IHttpClientFactory httpClientFactory,
        ILogger<CosmiralDjService> logger)
    {
        _config = config;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _logger = logger;
        // Gemini writes with the key saved in the assistant settings
        _writer = new DjWriter(httpClientFactory, () => _config.GetConfiguration<CosmiralAssistantOptions>(CosmiralAssistantService.ConfigurationKey).GeminiApiKey);
        _voice = new DjVoice(httpClientFactory, logger);
        _setup = new DjSetup(httpClientFactory, logger);
    }

    private CosmiralDjOptions Options => _config.GetConfiguration<CosmiralDjOptions>(ConfigurationKey);

    /// <inheritdoc />
    public CosmiralDjOptions GetSettings() => Options;

    /// <inheritdoc />
    public CosmiralDjOptions SaveSettings(CosmiralDjOptions settings)
    {
        var options = new CosmiralDjOptions
        {
            EnabledUserIds = (settings.EnabledUserIds ?? []).Distinct().ToArray(),
            LlmUrl = Url(settings.LlmUrl),
            LlmModel = Text(settings.LlmModel, CosmiralDjOptions.DefaultLlmModel),
            VoiceUrl = Url(settings.VoiceUrl),
            VoiceModel = Text(settings.VoiceModel, CosmiralDjOptions.DefaultVoiceModel),
            VoiceName = Text(settings.VoiceName, CosmiralDjOptions.DefaultVoiceName),
            FallbackUrl = Url(settings.FallbackUrl),
            FallbackVoice = Text(settings.FallbackVoice, CosmiralDjOptions.DefaultFallbackVoice),
            SongsPerTalk = Math.Clamp(settings.SongsPerTalk, 1, 10)
        };
        _config.SaveConfiguration(ConfigurationKey, options);
        return options;
    }

    /// <inheritdoc />
    public CosmiralDjStatus GetStatus(User user)
    {
        var options = Options;
        var enabled = options.EnabledUserIds.Contains(user.Id);
        if (enabled && options.LlmUrl.Length > 0 && DateTime.UtcNow - _wokenAt > _wakeEvery)
        {
            // So the first talk does not wait for the model to load
            _wokenAt = DateTime.UtcNow;
            _ = Task.Run(() => _writer.WakeAsync(options.LlmUrl, options.LlmModel, _closing.Token), _closing.Token);
        }

        return new CosmiralDjStatus { Enabled = enabled, SongsPerTalk = options.SongsPerTalk, NaturalVoice = enabled && _voice.NaturalOn(options) };
    }

    /// <inheritdoc />
    public CosmiralDjTalk? CreateTalk(User user, CosmiralDjTalkRequest request)
    {
        var options = Options;
        if (!options.EnabledUserIds.Contains(user.Id))
        {
            return null;
        }

        Prune();
        // Only the recent ones: a radio stopped leaves talks nobody listens to
        var recent = DateTime.UtcNow - _pendingFor;
        if (_talks.Values.Count(t => t.UserId == user.Id && !t.Listened && t.Created > recent) >= MaxPendingPerUser)
        {
            return null;
        }

        var moment = Moment(user, request);
        var talk = new DjTalkState(Guid.NewGuid().ToString("N"), user.Id);
        _talks[talk.Id] = talk;
        _ = Task.Run(() => ProduceAsync(talk, options, moment), _closing.Token);
        return talk.ToDto();
    }

    /// <inheritdoc />
    public CosmiralDjTalk? GetTalk(User user, string id)
        => _talks.TryGetValue(id, out var talk) && talk.UserId == user.Id ? talk.ToDto() : null;

    /// <inheritdoc />
    public async Task<(byte[] Audio, string ContentType)?> GetAudioAsync(User user, string id, CancellationToken cancellationToken)
    {
        if (!_talks.TryGetValue(id, out var talk) || talk.UserId != user.Id)
        {
            return null;
        }

        talk.Listened = true;
        try
        {
            var speech = await talk.Done.Task.WaitAsync(_waitForAudio, cancellationToken).ConfigureAwait(false);
            return (speech.Audio, speech.ContentType);
        }
        catch (TimeoutException)
        {
            // Still being written (the machines are busy): the queue does not wait more for it
            return (DjVoice.Silence(), "audio/wav");
        }
    }

    /// <inheritdoc />
    public async Task<CosmiralDjTestResult> TestAsync(User user, CancellationToken cancellationToken)
    {
        var options = Options;
        var result = new CosmiralDjTestResult();
        var moment = Moment(user, new CosmiralDjTalkRequest { Moment = "intro", SongIds = SomeSongs(user), RadioTitle = "Prueba del DJ" });

        string? text = null;
        if (options.LlmUrl.Length > 0)
        {
            try
            {
                text = await _writer.WriteAsync(options.LlmUrl, options.LlmModel, moment, cancellationToken).ConfigureAwait(false);
                result.LlmOk = text is not null;
                result.LlmError = text is null ? "Empty" : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                result.LlmError = Reason(ex);
            }
        }
        else
        {
            result.LlmError = "NotSet";
        }

        text ??= DjWriter.Fixed(moment, _random);

        DjSpeech? speech = null;
        if (options.VoiceUrl.Length > 0)
        {
            try
            {
                speech = await _voice.NaturalAsync(options, text, cancellationToken).ConfigureAwait(false);
                result.VoiceOk = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                result.VoiceError = Reason(ex);
            }
        }
        else
        {
            result.VoiceError = "NotSet";
        }

        if (options.FallbackUrl.Length > 0)
        {
            try
            {
                var fallback = await _voice.FallbackAsync(options, text, cancellationToken).ConfigureAwait(false);
                speech ??= fallback;
                result.FallbackOk = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                result.FallbackError = Reason(ex);
            }
        }

        // The Piper that comes with Cosmiral: it reads when no other Piper is set or when that one fails
        result.FallbackBundled = DjVoice.HasBundledPiper(options);
        if (!result.FallbackOk && DjVoice.BundledPiper() is { } bundled && result.FallbackBundled)
        {
            try
            {
                var fallback = await DjVoice.BundledAsync(bundled, options, text, cancellationToken).ConfigureAwait(false);
                speech ??= fallback;
                result.FallbackOk = true;
                result.FallbackError = null;
            }
            catch (Exception ex) when (DjVoice.Failed(ex, cancellationToken))
            {
                _logger.LogWarning("DJ test: the bundled Piper failed: {Reason}", ex.Message);
                result.FallbackError ??= "Bundled";
            }
        }
        else if (options.FallbackUrl.Length == 0 && !result.FallbackBundled)
        {
            result.FallbackError = "NotSet";
        }

        // Already done: it does not count among the talks waiting to be listened to
        var talk = new DjTalkState(Guid.NewGuid().ToString("N"), user.Id) { Text = text, Listened = true };
        talk.Done.TrySetResult(speech ?? new DjSpeech(DjVoice.Silence(), "audio/wav", DjVoice.None));
        _talks[talk.Id] = talk;
        result.Talk = talk.ToDto();
        _logger.LogInformation("DJ test: model {Llm}, natural voice {Voice}, Piper {Fallback}", result.LlmError ?? "ok", result.VoiceError ?? "ok", result.FallbackError ?? "ok");
        return result;
    }

    /// <inheritdoc />
    public Task<CosmiralDjSetup> DetectAsync(CancellationToken cancellationToken)
    {
        var assistant = _config.GetConfiguration<CosmiralAssistantOptions>(CosmiralAssistantService.ConfigurationKey);
        return _setup.DetectAsync(Options, assistant.GeminiApiKey.Length > 0, cancellationToken);
    }

    /// <inheritdoc />
    public CosmiralDjDownload StartDownload(CosmiralDjDownloadRequest request) => _setup.StartDownload(request, _closing.Token);

    /// <inheritdoc />
    public CosmiralDjDownload? GetDownload() => _setup.Download;

    /// <inheritdoc />
    public void Dispose()
    {
        _closing.Cancel();
        _closing.Dispose();
        _gate.Dispose();
        _voice.Dispose();
    }

    /// <summary>
    /// Why a song plays for this listener, from what they played; null when there is nothing to say.
    /// </summary>
    /// <param name="playCount">Times played.</param>
    /// <param name="lastPlayed">When it last played.</param>
    /// <param name="favorite">Whether it is a favorite.</param>
    /// <param name="added">When it came to the library.</param>
    /// <param name="now">Now.</param>
    /// <returns>The reason, in Spanish, lowercase.</returns>
    internal static string? ReasonFor(int playCount, DateTime? lastPlayed, bool favorite, DateTime added, DateTime now)
    {
        if (playCount >= 3 && lastPlayed is { } last && now - last > TimeSpan.FromDays(60))
        {
            var months = (int)((now - last).TotalDays / 30);
            return months >= 12 ? "hace más de un año que no la pones" : $"hace {months} meses que no la pones";
        }

        if (favorite)
        {
            return "es de tus favoritas";
        }

        if (playCount >= 10)
        {
            return "de las que más escuchas";
        }

        if (playCount == 0)
        {
            return now - added < TimeSpan.FromDays(30) ? "nueva en tu biblioteca" : "todavía no la escuchas";
        }

        return null;
    }

    private static string Url(string? value) => (value ?? string.Empty).Trim().TrimEnd('/');

    private static string Text(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string Reason(Exception ex) => ex switch
    {
        TaskCanceledException => "Timeout",
        HttpRequestException { StatusCode: { } status } => ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => "Unreachable"
    };

    private async Task ProduceAsync(DjTalkState talk, CosmiralDjOptions options, DjMoment moment)
    {
        var token = _closing.Token;
        try
        {
            // The model runs on this machine: one talk at a time. The natural voice runs on another computer and
            // does not hold the others back; Piper waits for its turn inside SpeakAsync.
            string? text = null;
            await _gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (options.LlmUrl.Length > 0)
                {
                    try
                    {
                        text = await _writer.WriteAsync(options.LlmUrl, options.LlmModel, moment, token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
                    {
                        _logger.LogWarning("DJ: the model did not answer ({Reason}), a fixed sentence is read", Reason(ex));
                    }
                }
            }
            finally
            {
                _gate.Release();
            }

            talk.Text = text ?? DjWriter.Fixed(moment, _random);
            var speech = await _voice.SpeakAsync(options, talk.Text, token, _gate).ConfigureAwait(false);
            talk.Voice = speech.Voice;
            talk.Done.TrySetResult(speech);

            // What it was told and what it said: to check that it matches the queue when a listener says it does not
            _logger.LogInformation(
                "DJ talk ({Writer}, voice {Voice}): {Facts} => {Text}",
                text is null ? "fixed" : "model",
                speech.Voice,
                DjWriter.Facts(moment),
                talk.Text);
        }
        catch (OperationCanceledException)
        {
            talk.Done.TrySetCanceled();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DJ: could not prepare a talk");
            talk.Text ??= DjWriter.Fixed(moment, _random);
            talk.Done.TrySetResult(new DjSpeech(DjVoice.Silence(), "audio/wav", DjVoice.None));
        }
    }

    private DjMoment Moment(User user, CosmiralDjTalkRequest request)
    {
        var next = request.SongIds.Take(MaxSongsAnnounced).Select(id => Song(user, id)).OfType<DjSong>().ToList();
        var previous = request.PreviousId is { } previousId ? Song(user, previousId) : null;
        return new DjMoment(
            string.Equals(request.Moment, "intro", StringComparison.OrdinalIgnoreCase),
            user.Username,
            Limit(request.RadioTitle, 80),
            Limit(request.Personality, 20),
            previous,
            next,
            DateTime.Now);
    }

    private static string? Limit(string? value, int length)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(length, value.Trim().Length)];

    private DjSong? Song(User user, Guid id)
    {
        // Only songs the user can see: the app could send any id
        if (_libraryManager.GetItemById<Audio>(id, user) is not { } song)
        {
            return null;
        }

        var data = _userDataManager.GetUserData(user, song);
        var artist = song.AlbumArtists.FirstOrDefault() ?? song.Artists.FirstOrDefault();
        return new DjSong(
            song.Name ?? string.Empty,
            artist,
            string.IsNullOrWhiteSpace(song.Album) ? null : song.Album,
            song.ProductionYear,
            ReasonFor(data?.PlayCount ?? 0, data?.LastPlayedDate, data?.IsFavorite ?? false, song.DateCreated, DateTime.UtcNow));
    }

    private Guid[] SomeSongs(User user) => _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Audio],
            Recursive = true,
            OrderBy = [(ItemSortBy.Random, SortOrder.Ascending)],
            Limit = 2
        })
        .Select(i => i.Id)
        .ToArray();

    private void Prune()
    {
        var old = DateTime.UtcNow - _keepFor;
        foreach (var (id, talk) in _talks)
        {
            if (talk.Created < old)
            {
                _talks.TryRemove(id, out _);
            }
        }
    }

    private sealed class DjTalkState
    {
        public DjTalkState(string id, Guid userId)
        {
            Id = id;
            UserId = userId;
        }

        public string Id { get; }

        public Guid UserId { get; }

        public DateTime Created { get; } = DateTime.UtcNow;

        public TaskCompletionSource<DjSpeech> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Text { get; set; }

        public string? Voice { get; set; }

        public bool Listened { get; set; }

        public CosmiralDjTalk ToDto() => new()
        {
            Id = Id,
            Text = Text,
            Ready = Done.Task.IsCompletedSuccessfully,
            Voice = Done.Task.IsCompletedSuccessfully ? Done.Task.Result.Voice : null
        };
    }
}
