using System;

namespace MediaBrowser.Model.CosmiralAssistant;

/// <summary>
/// The assistant settings as the control panel sees and changes them: keys are never sent back, only whether they are set.
/// </summary>
public class CosmiralAssistantSettings
{
    /// <summary>
    /// Gets or sets the provider that answers: claude, gemini or openai.
    /// </summary>
    public string Provider { get; set; } = CosmiralAssistantProviders.Claude;

    /// <summary>
    /// Gets or sets the Claude model.
    /// </summary>
    public string ClaudeModel { get; set; } = CosmiralAssistantOptions.DefaultClaudeModel;

    /// <summary>
    /// Gets or sets the Gemini model.
    /// </summary>
    public string GeminiModel { get; set; } = CosmiralAssistantOptions.DefaultGeminiModel;

    /// <summary>
    /// Gets or sets the ChatGPT model.
    /// </summary>
    public string OpenAiModel { get; set; } = CosmiralAssistantOptions.DefaultOpenAiModel;

    /// <summary>
    /// Gets or sets a value indicating whether an Anthropic key is saved.
    /// </summary>
    public bool HasClaudeKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a Google key is saved.
    /// </summary>
    public bool HasGeminiKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether an OpenAI key is saved.
    /// </summary>
    public bool HasOpenAiKey { get; set; }

    /// <summary>
    /// Gets or sets a new Anthropic key: null keeps the saved one, empty removes it.
    /// </summary>
    public string? ClaudeApiKey { get; set; }

    /// <summary>
    /// Gets or sets a new Google key: null keeps the saved one, empty removes it.
    /// </summary>
    public string? GeminiApiKey { get; set; }

    /// <summary>
    /// Gets or sets a new OpenAI key: null keeps the saved one, empty removes it.
    /// </summary>
    public string? OpenAiApiKey { get; set; }

    /// <summary>
    /// Gets or sets the users who can use the assistant.
    /// </summary>
    public Guid[] EnabledUserIds { get; set; } = [];

    /// <summary>
    /// Gets or sets how many questions each user can ask per day (0 = no limit).
    /// </summary>
    public int DailyLimit { get; set; } = 30;
}
