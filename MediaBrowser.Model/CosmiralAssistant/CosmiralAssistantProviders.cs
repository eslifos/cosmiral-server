namespace MediaBrowser.Model.CosmiralAssistant;

/// <summary>
/// The providers the assistant can use.
/// </summary>
public static class CosmiralAssistantProviders
{
    /// <summary>
    /// Claude, from Anthropic.
    /// </summary>
    public const string Claude = "claude";

    /// <summary>
    /// Gemini, from Google.
    /// </summary>
    public const string Gemini = "gemini";

    /// <summary>
    /// ChatGPT, from OpenAI.
    /// </summary>
    public const string OpenAi = "openai";
}
