using System;

namespace MediaBrowser.Model.CosmiralAssistant;

/// <summary>
/// Settings of the assistant that recommends titles of the server (saved in the configuration folder).
/// </summary>
public class CosmiralAssistantOptions
{
    /// <summary>
    /// The default Claude model.
    /// </summary>
    public const string DefaultClaudeModel = "claude-opus-5-5";

    /// <summary>
    /// The default Gemini model: an alias that follows the current Flash (fixed versions get retired for new keys).
    /// </summary>
    public const string DefaultGeminiModel = "gemini-flash-lite-latest";

    /// <summary>
    /// The default ChatGPT model.
    /// </summary>
    public const string DefaultOpenAiModel = "gpt-5-mini";

    /// <summary>
    /// Gets or sets the provider that answers: claude, gemini or openai.
    /// </summary>
    public string Provider { get; set; } = CosmiralAssistantProviders.Claude;

    /// <summary>
    /// Gets or sets the Anthropic API key.
    /// </summary>
    public string ClaudeApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Claude model.
    /// </summary>
    public string ClaudeModel { get; set; } = DefaultClaudeModel;

    /// <summary>
    /// Gets or sets the Google AI Studio API key.
    /// </summary>
    public string GeminiApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Gemini model.
    /// </summary>
    public string GeminiModel { get; set; } = DefaultGeminiModel;

    /// <summary>
    /// Gets or sets the OpenAI API key.
    /// </summary>
    public string OpenAiApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the ChatGPT model.
    /// </summary>
    public string OpenAiModel { get; set; } = DefaultOpenAiModel;

    /// <summary>
    /// Gets or sets the users who can use the assistant.
    /// </summary>
    public Guid[] EnabledUserIds { get; set; } = [];

    /// <summary>
    /// Gets or sets how many questions each user can ask per day (0 = no limit).
    /// </summary>
    public int DailyLimit { get; set; } = 30;
}
