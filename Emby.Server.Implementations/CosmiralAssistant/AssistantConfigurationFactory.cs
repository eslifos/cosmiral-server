using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.CosmiralAssistant;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// Saves the assistant settings as cosmiral-assistant.xml in the configuration folder.
/// </summary>
public class AssistantConfigurationFactory : IConfigurationFactory
{
    /// <inheritdoc />
    public IEnumerable<ConfigurationStore> GetConfigurations()
        => [new ConfigurationStore { ConfigurationType = typeof(CosmiralAssistantOptions), Key = CosmiralAssistantService.ConfigurationKey }];
}
