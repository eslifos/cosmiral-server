using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Model.CosmiralAssistant;

namespace MediaBrowser.Controller.CosmiralAssistant;

/// <summary>
/// The assistant that recommends titles of the server with Claude, Gemini or ChatGPT.
/// </summary>
public interface ICosmiralAssistantService
{
    /// <summary>
    /// Gets the settings for the control panel (without the keys).
    /// </summary>
    /// <returns>The settings.</returns>
    CosmiralAssistantSettings GetSettings();

    /// <summary>
    /// Saves the settings from the control panel.
    /// </summary>
    /// <param name="settings">The new settings.</param>
    /// <returns>The saved settings.</returns>
    CosmiralAssistantSettings SaveSettings(CosmiralAssistantSettings settings);

    /// <summary>
    /// Gets whether the user can use the assistant.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The status.</returns>
    CosmiralAssistantStatus GetStatus(User user);

    /// <summary>
    /// Answers a question of the user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="request">The conversation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The answer.</returns>
    Task<CosmiralAssistantChatResponse> ChatAsync(User user, CosmiralAssistantChatRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a short question to the configured provider to check the key and model.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Null when it works, otherwise the error.</returns>
    Task<string?> TestAsync(CancellationToken cancellationToken);
}
