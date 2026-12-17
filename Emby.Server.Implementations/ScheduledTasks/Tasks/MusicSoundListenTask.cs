using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.MusicHub;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Asks the analysis that listens to the library (the sound of each song: its map, styles, voice, language and beats,
/// outside the server) to hear the new or changed songs, and follows it until they are in the map that the radios,
/// mixes and the DJ use. It starts by itself when a library scan finds new songs. Hidden where there is no analysis.
/// </summary>
public class MusicSoundListenTask : IScheduledTask, IConfigurableScheduledTask
{
    private static readonly TimeSpan _lookEvery = TimeSpan.FromSeconds(15);

    // The analysis looks for requests every ten minutes: one not taken by then means it is off
    private static readonly TimeSpan _takeWithin = TimeSpan.FromMinutes(15);

    private readonly IApplicationPaths _paths;
    private readonly ILogger<MusicSoundListenTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicSoundListenTask"/> class.
    /// </summary>
    /// <param name="paths">The paths.</param>
    /// <param name="logger">The logger.</param>
    public MusicSoundListenTask(IApplicationPaths paths, ILogger<MusicSoundListenTask> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Escuchar cómo suena la música nueva";

    /// <inheritdoc />
    public string Description => "Escucha las canciones nuevas o cambiadas para sacar su huella de sonido, estilos, voz, idioma y compases, con el mismo esquema que el resto de la biblioteca, y así entren a las radios, las mezclas y el DJ. Empieza sola cuando se agrega música.";

    /// <inheritdoc />
    public string Category => "Library";

    /// <inheritdoc />
    public string Key => "MusicSoundListen";

    /// <inheritdoc />
    public bool IsHidden => MusicSoundListening.Read(_paths.DataPath) is null;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => true;

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(24).Ticks
        };
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var data = _paths.DataPath;
        var status = MusicSoundListening.Read(data);
        if (status is null)
        {
            return;
        }

        var asked = DateTime.UtcNow;
        if (status.State is not ("Running" or "Paused"))
        {
            MusicSoundListening.Request(data);
        }

        progress.Report(status.Percent);
        while (true)
        {
            await Task.Delay(_lookEvery, cancellationToken).ConfigureAwait(false);
            if (MusicSoundListening.Requested(data))
            {
                if (DateTime.UtcNow - asked > _takeWithin)
                {
                    _logger.LogWarning("The analysis of the sound of the songs did not take the request: is it running on this machine?");
                    return;
                }

                continue;
            }

            status = MusicSoundListening.Read(data);
            if (status is null)
            {
                return;
            }

            progress.Report(status.Percent);

            // Taken, and it wrote after taking it: done when every song is in the map
            if (status.Done && status.Updated > asked.AddSeconds(-5))
            {
                _logger.LogInformation("The sound of the songs is up to date: {Analyzed} of {Songs}", status.Analyzed, status.Songs);
                return;
            }
        }
    }
}
