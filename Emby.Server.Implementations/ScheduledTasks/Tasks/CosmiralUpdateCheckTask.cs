using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.CosmiralUpdates;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Looks for a new version of Cosmiral when the server starts and every 12 hours.
/// </summary>
public class CosmiralUpdateCheckTask : IScheduledTask
{
    private readonly ICosmiralUpdateService _updates;
    private readonly ILocalizationManager _localization;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralUpdateCheckTask"/> class.
    /// </summary>
    /// <param name="updates">The update service.</param>
    /// <param name="localization">The localization manager.</param>
    public CosmiralUpdateCheckTask(ICosmiralUpdateService updates, ILocalizationManager localization)
    {
        _updates = updates;
        _localization = localization;
    }

    /// <inheritdoc />
    public string Name => "Buscar una versión nueva de Cosmiral";

    /// <inheritdoc />
    public string Description => "Revisa si se publicó una versión nueva de Cosmiral y avisa a los administradores en el panel de control y en las notificaciones.";

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksApplicationCategory");

    /// <inheritdoc />
    public string Key => "CosmiralUpdateCheck";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(12).Ticks
        };
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Right after the server starts the network may not be ready yet: a few tries before waiting 12 hours
        for (var attempt = 1; ; attempt++)
        {
            var info = await _updates.CheckAsync(cancellationToken).ConfigureAwait(false);
            if (info.CheckError is null || attempt >= 3)
            {
                break;
            }

            progress.Report(attempt * 30);
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }

        progress.Report(100);
    }
}
