using System;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.ScheduledTasks.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// After a library scan, starts "Escuchar cómo suena la música nueva" when the library has other songs than the ones
/// the analysis counted, so music that was just added is heard (and shows in the tasks) without waiting.
/// </summary>
public class MusicSoundPostScanTask : ILibraryPostScanTask
{
    private readonly IApplicationPaths _paths;
    private readonly ILibraryManager _library;
    private readonly ITaskManager _tasks;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicSoundPostScanTask"/> class.
    /// </summary>
    /// <param name="paths">The paths.</param>
    /// <param name="library">The library.</param>
    /// <param name="tasks">The tasks.</param>
    public MusicSoundPostScanTask(IApplicationPaths paths, ILibraryManager library, ITaskManager tasks)
    {
        _paths = paths;
        _library = library;
        _tasks = tasks;
    }

    /// <inheritdoc />
    public Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var status = MusicSoundListening.Read(_paths.DataPath);
        if (status is not null && status.State is not ("Running" or "Paused"))
        {
            var songs = _library.GetCount(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Audio],
                IsVirtualItem = false,
                Recursive = true
            });
            if (songs != status.Songs)
            {
                _tasks.QueueScheduledTask<MusicSoundListenTask>();
            }
        }

        progress.Report(100);
        return Task.CompletedTask;
    }
}
