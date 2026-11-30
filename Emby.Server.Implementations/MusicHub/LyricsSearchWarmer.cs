using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MusicHub;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// Prepares the lyrics for the search a while after the server starts (when the tasks of the start have finished), so
/// the first search by lyrics does not wait for them.
/// </summary>
public sealed class LyricsSearchWarmer : BackgroundService
{
    private static readonly TimeSpan _wait = TimeSpan.FromMinutes(5);

    private readonly IMusicLyricsService _lyrics;
    private readonly ILogger<LyricsSearchWarmer> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LyricsSearchWarmer"/> class.
    /// </summary>
    /// <param name="lyrics">The lyrics of the music section.</param>
    /// <param name="logger">The logger.</param>
    public LyricsSearchWarmer(IMusicLyricsService lyrics, ILogger<LyricsSearchWarmer> logger)
    {
        _lyrics = lyrics;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_wait, stoppingToken).ConfigureAwait(false);

            // A search without words prepares the lyrics and finds nothing
            await _lyrics.FindAsync(string.Empty, 1, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The server is stopping
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The lyrics could not be prepared for the search");
        }
    }
}
