using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MusicHub;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Makes the personal mixes of every user each morning (and when the server starts): six daily mixes, on repeat,
/// rediscover, new releases of their artists and, on Mondays, the weekly discovery.
/// </summary>
public class MusicMixesTask : IScheduledTask
{
    private readonly IMusicHubService _music;
    private readonly ILocalizationManager _localization;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicMixesTask"/> class.
    /// </summary>
    /// <param name="music">The music section.</param>
    /// <param name="localization">Instance of the <see cref="ILocalizationManager"/> interface.</param>
    public MusicMixesTask(IMusicHubService music, ILocalizationManager localization)
    {
        _music = music;
        _localization = localization;
    }

    /// <inheritdoc />
    public string Name => _localization.GetLocalizedString("TaskMusicMixes");

    /// <inheritdoc />
    public string Description => _localization.GetLocalizedString("TaskMusicMixesDescription");

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc />
    public string Key => "MusicMixes";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(5).Ticks
        };
    }

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => _music.BuildMixesAsync(progress, cancellationToken);
}
