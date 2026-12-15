using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.CosmiralDj;

namespace Emby.Server.Implementations.CosmiralDj;

/// <summary>
/// Saves the DJ settings as cosmiral-dj.xml in the configuration folder.
/// </summary>
public class DjConfigurationFactory : IConfigurationFactory
{
    /// <inheritdoc />
    public IEnumerable<ConfigurationStore> GetConfigurations()
        => [new ConfigurationStore { ConfigurationType = typeof(CosmiralDjOptions), Key = CosmiralDjService.ConfigurationKey }];
}
