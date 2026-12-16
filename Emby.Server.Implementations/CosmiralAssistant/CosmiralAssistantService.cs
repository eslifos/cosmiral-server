using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.CosmiralAssistant;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Imdb;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.CosmiralAssistant;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Home;
using MediaBrowser.Model.Library;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// The assistant that recommends titles of the server: it gives the model tools to search the libraries
/// the user can see, and shows the titles it chose as cards.
/// </summary>
public sealed class CosmiralAssistantService : ICosmiralAssistantService, IDisposable
{
    /// <summary>
    /// The key of the settings in the configuration folder.
    /// </summary>
    public const string ConfigurationKey = "cosmiral-assistant";

    private const int MaxTurns = 16;
    private const int MaxTurnLength = 2000;

    private readonly IServerConfigurationManager _config;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserViewManager _userViewManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ISimilarItemsManager _similarItems;
    private readonly IImdbRatingsService _imdb;
    private readonly IImageProcessor _imageProcessor;
    private readonly ILogger<CosmiralAssistantService> _logger;
    private readonly AssistantCatalog _catalog;
    // Under the two minutes the app waits for an answer
    private static readonly TimeSpan _answerLimit = TimeSpan.FromSeconds(110);
    // The test answers one word: under the 60 s at which proxies usually cut a request
    private static readonly TimeSpan _testLimit = TimeSpan.FromSeconds(40);
    private readonly ClaudeAssistantProvider _claude = new();
    private readonly GeminiAssistantProvider _gemini;
    private readonly OpenAiAssistantProvider _openAi;
    private readonly ConcurrentDictionary<Guid, (DateOnly Day, int Count)> _usage = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralAssistantService"/> class.
    /// </summary>
    /// <param name="config">The server configuration.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userViewManager">The user view manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="similarItems">The similar items manager.</param>
    /// <param name="imdb">The IMDb ratings.</param>
    /// <param name="imageProcessor">The image processor.</param>
    /// <param name="paths">The application paths.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="logger">The logger.</param>
    public CosmiralAssistantService(
        IServerConfigurationManager config,
        ILibraryManager libraryManager,
        IUserViewManager userViewManager,
        IUserDataManager userDataManager,
        ISimilarItemsManager similarItems,
        IImdbRatingsService imdb,
        IImageProcessor imageProcessor,
        IApplicationPaths paths,
        IHttpClientFactory httpClientFactory,
        ILogger<CosmiralAssistantService> logger)
    {
        _config = config;
        _libraryManager = libraryManager;
        _userViewManager = userViewManager;
        _userDataManager = userDataManager;
        _similarItems = similarItems;
        _imdb = imdb;
        _imageProcessor = imageProcessor;
        _logger = logger;
        _catalog = new AssistantCatalog(libraryManager, paths, logger);
        _gemini = new GeminiAssistantProvider(httpClientFactory);
        _openAi = new OpenAiAssistantProvider(httpClientFactory);
    }

    private CosmiralAssistantOptions Options => _config.GetConfiguration<CosmiralAssistantOptions>(ConfigurationKey);

    /// <inheritdoc />
    public CosmiralAssistantSettings GetSettings()
    {
        var options = Options;
        return new CosmiralAssistantSettings
        {
            Provider = options.Provider,
            ClaudeModel = options.ClaudeModel,
            GeminiModel = options.GeminiModel,
            OpenAiModel = options.OpenAiModel,
            HasClaudeKey = options.ClaudeApiKey.Length > 0,
            HasGeminiKey = options.GeminiApiKey.Length > 0,
            HasOpenAiKey = options.OpenAiApiKey.Length > 0,
            EnabledUserIds = options.EnabledUserIds,
            DailyLimit = options.DailyLimit
        };
    }

    /// <inheritdoc />
    public CosmiralAssistantSettings SaveSettings(CosmiralAssistantSettings settings)
    {
        var options = Options;
        options.Provider = settings.Provider is CosmiralAssistantProviders.Gemini or CosmiralAssistantProviders.OpenAi
            ? settings.Provider
            : CosmiralAssistantProviders.Claude;
        options.ClaudeModel = Model(settings.ClaudeModel, CosmiralAssistantOptions.DefaultClaudeModel);
        options.GeminiModel = Model(settings.GeminiModel, CosmiralAssistantOptions.DefaultGeminiModel);
        options.OpenAiModel = Model(settings.OpenAiModel, CosmiralAssistantOptions.DefaultOpenAiModel);
        options.ClaudeApiKey = settings.ClaudeApiKey?.Trim() ?? options.ClaudeApiKey;
        options.GeminiApiKey = settings.GeminiApiKey?.Trim() ?? options.GeminiApiKey;
        options.OpenAiApiKey = settings.OpenAiApiKey?.Trim() ?? options.OpenAiApiKey;
        options.EnabledUserIds = settings.EnabledUserIds.Distinct().ToArray();
        options.DailyLimit = Math.Clamp(settings.DailyLimit, 0, 1000);
        _config.SaveConfiguration(ConfigurationKey, options);
        return GetSettings();
    }

    /// <inheritdoc />
    public CosmiralAssistantStatus GetStatus(User user)
    {
        var options = Options;
        var enabled = options.EnabledUserIds.Contains(user.Id) && Key(options).Length > 0;
        return new CosmiralAssistantStatus { Enabled = enabled, Remaining = enabled ? Remaining(options, user.Id) : null };
    }

    /// <inheritdoc />
    public async Task<CosmiralAssistantChatResponse> ChatAsync(User user, CosmiralAssistantChatRequest request, CancellationToken cancellationToken)
    {
        var options = Options;
        if (!options.EnabledUserIds.Contains(user.Id) || Key(options).Length == 0)
        {
            throw new CosmiralAssistantException("Disabled", "The assistant is not enabled for this user.");
        }

        var turns = Turns(request.Messages);
        if (turns.Count == 0)
        {
            throw new CosmiralAssistantException("Empty", "There is no question.");
        }

        if (!TryCount(options, user.Id))
        {
            throw new CosmiralAssistantException("DailyLimit", "The questions for today are used up.");
        }

        var libraries = _userViewManager.GetUserViews(new UserViewQuery { User = user })
            .OfType<Folder>()
            .Select(f => f.Id)
            .ToList();
        var catalog = await _catalog.GetAsync(cancellationToken).ConfigureAwait(false);
        var session = new AssistantSession(user, catalog, libraries, request.LibraryId, _libraryManager, _userDataManager, _similarItems, _imdb, _logger);
        var system = Instructions(user, session, request.LibraryId);

        var started = DateTime.UtcNow;
        string text;
        // The app stops waiting at two minutes, and through a proxy the server may not hear it: it stops before
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_answerLimit);
        try
        {
            text = await Provider(options).RunAsync(
                new AssistantRequest(Key(options), ModelOf(options), system, turns, AssistantSession.Tools, session.RunAsync),
                limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CosmiralAssistantException { Code: "Key" or "Model" or "Limit" or "Busy" } or HttpRequestException)
        {
            // Nothing was answered (wrong settings, provider busy or unreachable): the question is not counted
            Refund(user.Id);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Refund(user.Id);
            _logger.LogWarning("Assistant ({Provider}) took more than {Seconds} s for {User}: stopped", options.Provider, _answerLimit.TotalSeconds, user.Username);
            throw new CosmiralAssistantException("Provider", "The answer took too long.");
        }

        _logger.LogInformation(
            "Assistant ({Provider}) answered {User} in {Seconds:0.0} s with {Count} titles",
            options.Provider,
            user.Username,
            (DateTime.UtcNow - started).TotalSeconds,
            session.Recommended.Count);

        return new CosmiralAssistantChatResponse
        {
            Text = text,
            Items = session.Recommended.Select(WithCard).ToList(),
            Remaining = Remaining(options, user.Id)
        };
    }

    /// <inheritdoc />
    public async Task<string?> TestAsync(CancellationToken cancellationToken)
    {
        var options = Options;
        if (Key(options).Length == 0)
        {
            return "Key";
        }

        // Proxies in front of the server often cut a request at 60 s, and then the page only says it failed
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_testLimit);
        try
        {
            await Provider(options).RunAsync(
                new AssistantRequest(Key(options), ModelOf(options), "Answer with the single word OK.", [new AssistantTurn(true, "Ping")], [], (_, _, _) => Task.FromResult("{}")),
                limit.Token).ConfigureAwait(false);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Assistant test ({Provider}) took more than {Seconds} s", options.Provider, _testLimit.TotalSeconds);
            return "Timeout";
        }
        catch (CosmiralAssistantException ex)
        {
            _logger.LogWarning("Assistant test failed: {Code} {Message}", ex.Code, ex.Message);
            return ex.Code;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Assistant test failed");
            return "Provider";
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _catalog.Dispose();
        _claude.Dispose();
    }

    /// <summary>
    /// The conversation as the providers take it: from the first question of the user, alternating, ending with the user.
    /// </summary>
    /// <param name="messages">The messages from the app.</param>
    /// <returns>The turns.</returns>
    internal static List<AssistantTurn> Turns(IReadOnlyList<CosmiralAssistantMessage> messages)
    {
        var turns = new List<AssistantTurn>();
        foreach (var message in messages.TakeLast(MaxTurns))
        {
            var text = (message.Text ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (text.Length > MaxTurnLength)
            {
                text = text[..MaxTurnLength];
            }

            var fromUser = !string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase);
            if (turns.Count == 0 && !fromUser)
            {
                continue;
            }

            if (turns.Count > 0 && turns[^1].FromUser == fromUser)
            {
                // Two in a row from the same side are joined
                turns[^1] = turns[^1] with { Text = turns[^1].Text + "\n\n" + text };
                continue;
            }

            turns.Add(new AssistantTurn(fromUser, text));
        }

        if (turns.Count > 0 && !turns[^1].FromUser)
        {
            turns.RemoveAt(turns.Count - 1);
        }

        return turns;
    }

    private static string Model(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string Key(CosmiralAssistantOptions options) => options.Provider switch
    {
        CosmiralAssistantProviders.Gemini => options.GeminiApiKey,
        CosmiralAssistantProviders.OpenAi => options.OpenAiApiKey,
        _ => options.ClaudeApiKey
    };

    private static string ModelOf(CosmiralAssistantOptions options) => options.Provider switch
    {
        CosmiralAssistantProviders.Gemini => options.GeminiModel,
        CosmiralAssistantProviders.OpenAi => options.OpenAiModel,
        _ => options.ClaudeModel
    };

    private static string Instructions(User user, AssistantSession session, Guid? libraryId)
    {
        var text = new StringBuilder();
        text.AppendLine("You are the assistant of Cosmiral, a private media server for a family and their friends. You help the user decide what to watch, listen to or read, recommending only titles that are on this server.");
        text.AppendLine();
        text.AppendLine("How to work:");
        text.AppendLine("- Find titles with the tools. Never recommend anything the tools did not return, and never invent ids, years or plots.");
        text.AppendLine("- For personal suggestions (\"something for me\", \"what should I watch\") look at get_viewing_history first, and prefer titles the user has not watched.");
        text.AppendLine("- For \"something like X\", find X with search_library, then use find_similar and search by its genres.");
        text.AppendLine("- Search a few times with different filters if needed, but do not take more steps than the question deserves.");
        text.AppendLine("- When you have your picks (usually 3 to 8), call show_recommendations once with them, best first. The user sees them as cards with poster, so your text must not repeat ids or list every title with its details.");
        text.AppendLine("- If nothing on the server fits, say so plainly and offer the closest titles you found.");
        text.AppendLine("- If the question is too vague, recommend something reasonable anyway and suggest how to narrow it down.");
        text.AppendLine();
        text.AppendLine("How to answer:");
        text.AppendLine("- In the language the user writes in (usually Spanish from Mexico, using \"tú\").");
        text.AppendLine("- Short: 1 to 3 sentences, plain text, no markdown, no headings, no lists. People often read it on a TV from the couch.");
        text.AppendLine("- Warm and direct, like a friend who knows the whole collection. No spoilers.");
        text.AppendLine("- Only talk about titles, watching and the server; politely decline anything else.");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"Today is {DateTime.Now:yyyy-MM-dd} ({DateTime.Now.ToString("dddd", CultureInfo.GetCultureInfo("es-MX"))}). The user is called {user.Username}.");
        text.AppendLine("Libraries the user can see:");
        foreach (var (id, name, kinds, count) in session.LibrarySummary())
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"- {name}: {count} titles ({kinds}){(id == libraryId ? " ← the user is in this library now" : string.Empty)}");
        }

        if (libraryId is not null)
        {
            text.AppendLine("The user opened the assistant from one library: search_library looks only there unless you name other libraries. Recommend from it unless the user asks for something else.");
        }

        return text.ToString();
    }

    private CosmiralAssistantRecommendation WithCard(CosmiralAssistantRecommendation recommendation)
    {
        if (_libraryManager.GetItemById(recommendation.Id) is not { } item)
        {
            return recommendation;
        }

        string? Tag(ImageType type) => item.GetImageInfo(type, 0) is { } info ? _imageProcessor.GetImageCacheTag(item, info) : null;

        recommendation.Card = new HomeCard
        {
            Id = item.Id,
            Name = item.Name ?? string.Empty,
            Type = item.GetBaseItemKind().ToString(),
            Year = item.ProductionYear,
            Rating = _imdb.GetRating(item) is { Votes: > 0 } imdb ? imdb.Rating : item.CommunityRating,
            PrimaryTag = Tag(ImageType.Primary),
            BackdropTag = Tag(ImageType.Backdrop),
            LogoTag = Tag(ImageType.Logo),
            Overview = item.Overview,
            Genres = item.Genres.Take(3).ToArray(),
            Note = item is Series { Status: SeriesStatus.Continuing } ? "Continuing" : null
        };
        return recommendation;
    }

    private IAssistantProvider Provider(CosmiralAssistantOptions options) => options.Provider switch
    {
        CosmiralAssistantProviders.Gemini => _gemini,
        CosmiralAssistantProviders.OpenAi => _openAi,
        _ => _claude
    };

    private int? Remaining(CosmiralAssistantOptions options, Guid userId)
    {
        if (options.DailyLimit <= 0)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        var used = _usage.TryGetValue(userId, out var usage) && usage.Day == today ? usage.Count : 0;
        return Math.Max(0, options.DailyLimit - used);
    }

    private void Refund(Guid userId)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        _usage.AddOrUpdate(userId, _ => (today, 0), (_, old) => old.Day == today ? (today, Math.Max(0, old.Count - 1)) : old);
    }

    private bool TryCount(CosmiralAssistantOptions options, Guid userId)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var allowed = true;
        _usage.AddOrUpdate(
            userId,
            _ => (today, 1),
            (_, old) =>
            {
                var count = old.Day == today ? old.Count : 0;
                if (options.DailyLimit > 0 && count >= options.DailyLimit)
                {
                    allowed = false;
                    return (today, count);
                }

                return (today, count + 1);
            });
        return allowed;
    }
}
