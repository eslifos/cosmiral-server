using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// A tool the model can call, described the same way for every provider.
/// </summary>
/// <param name="Name">The name of the tool.</param>
/// <param name="Description">What it does and when to use it.</param>
/// <param name="Properties">The JSON schema of each parameter.</param>
/// <param name="Required">The parameters that must be given.</param>
internal sealed record AssistantTool(string Name, string Description, IReadOnlyDictionary<string, JsonElement> Properties, IReadOnlyList<string> Required)
{
    /// <summary>
    /// Gets the whole JSON schema of the parameters.
    /// </summary>
    public JsonElement Schema => JsonSerializer.SerializeToElement(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = Properties,
        ["required"] = Required
    });
}

/// <summary>
/// One turn of a conversation: what the user wrote or what the assistant answered.
/// </summary>
/// <param name="FromUser">Whether the user wrote it.</param>
/// <param name="Text">The text.</param>
internal sealed record AssistantTurn(bool FromUser, string Text);

/// <summary>
/// Everything a provider needs to answer.
/// </summary>
/// <param name="ApiKey">The key of the provider.</param>
/// <param name="Model">The model.</param>
/// <param name="System">The instructions.</param>
/// <param name="Turns">The conversation, starting and ending with the user.</param>
/// <param name="Tools">The tools the model can call.</param>
/// <param name="RunTool">Runs a tool and gives back its result as text (JSON).</param>
internal sealed record AssistantRequest(
    string ApiKey,
    string Model,
    string System,
    IReadOnlyList<AssistantTurn> Turns,
    IReadOnlyList<AssistantTool> Tools,
    Func<string, JsonElement, CancellationToken, Task<string>> RunTool)
{
    /// <summary>
    /// The most times the model can go back to the tools before it must answer.
    /// </summary>
    public const int MaxSteps = 10;
}

/// <summary>
/// A model that can use tools: Claude, Gemini or ChatGPT.
/// </summary>
internal interface IAssistantProvider
{
    /// <summary>
    /// Runs the conversation, calling the tools the model asks for, until it gives its answer.
    /// </summary>
    /// <param name="request">The conversation and the tools.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The text of the answer.</returns>
    Task<string> RunAsync(AssistantRequest request, CancellationToken cancellationToken);
}
