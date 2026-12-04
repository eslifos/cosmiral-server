using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Server.Migrations.Routines;

/// <summary>
/// Puts the Cosmic receiver for Google Cast (https://cast.dreamcloudmedia.com/) first among the cast receivers, so the
/// Chromecast shows Cosmic instead of the receiver of Jellyfin, and gives it to the users that had Jellyfin's or none.
/// </summary>
[JellyfinMigration("2026-12-04T12:00:00", nameof(AddCosmicCastReceiver), RunMigrationOnSetup = true)]
internal class AddCosmicCastReceiver : IAsyncMigrationRoutine
{
    /// <summary>
    /// The id of the Cosmic receiver in the Google Cast SDK Developer Console.
    /// </summary>
    public const string CosmicReceiverId = "E0557E19";

    private const string JellyfinStableReceiverId = "F007D354";

    private readonly IServerConfigurationManager _serverConfigurationManager;
    private readonly IDbContextFactory<JellyfinDbContext> _dbProvider;
    private readonly ILogger<AddCosmicCastReceiver> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AddCosmicCastReceiver"/> class.
    /// </summary>
    /// <param name="serverConfigurationManager">The server configuration manager.</param>
    /// <param name="dbProvider">The database provider.</param>
    /// <param name="logger">The logger.</param>
    public AddCosmicCastReceiver(
        IServerConfigurationManager serverConfigurationManager,
        IDbContextFactory<JellyfinDbContext> dbProvider,
        ILogger<AddCosmicCastReceiver> logger)
    {
        _serverConfigurationManager = serverConfigurationManager;
        _dbProvider = dbProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task PerformAsync(CancellationToken cancellationToken)
    {
        var configuration = _serverConfigurationManager.Configuration;
        var others = configuration.CastReceiverApplications
            .Where(c => !string.Equals(c.Id, CosmicReceiverId, StringComparison.Ordinal))
            .ToArray();
        configuration.CastReceiverApplications = [new CastReceiverApplication { Id = CosmicReceiverId, Name = "Cosmic" }, .. others];
        _serverConfigurationManager.SaveConfiguration();

        var context = await _dbProvider.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var users = await context.Users
                .Where(u => u.CastReceiverId == null || u.CastReceiverId == string.Empty || u.CastReceiverId == JellyfinStableReceiverId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CastReceiverId, CosmicReceiverId), cancellationToken)
                .ConfigureAwait(false);
            _logger.LogInformation("Cosmic cast receiver {Id} added; {Count} users moved to it", CosmicReceiverId, users);
        }
    }
}
