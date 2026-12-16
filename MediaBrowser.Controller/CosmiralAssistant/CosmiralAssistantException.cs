using System;

namespace MediaBrowser.Controller.CosmiralAssistant;

/// <summary>
/// The assistant could not answer; <see cref="Code"/> says why, for the app and the control panel.
/// </summary>
public sealed class CosmiralAssistantException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralAssistantException"/> class.
    /// </summary>
    public CosmiralAssistantException()
        : this("Provider", "The assistant could not answer.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralAssistantException"/> class.
    /// </summary>
    /// <param name="message">The details.</param>
    public CosmiralAssistantException(string message)
        : this("Provider", message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralAssistantException"/> class.
    /// </summary>
    /// <param name="message">The details.</param>
    /// <param name="innerException">The original error.</param>
    public CosmiralAssistantException(string message, Exception innerException)
        : this("Provider", message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralAssistantException"/> class.
    /// </summary>
    /// <param name="code">Why: Disabled, Empty, DailyLimit, Key, Model, Limit, Busy (the provider is overloaded), Refused, Timeout (only the test) or Provider.</param>
    /// <param name="message">The details.</param>
    /// <param name="innerException">The original error.</param>
    public CosmiralAssistantException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>
    /// Gets why: Disabled, Empty, DailyLimit, Key, Model, Limit, Busy (the provider is overloaded), Refused, Timeout (only the test) or Provider.
    /// </summary>
    public string Code { get; }
}
