using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.CosmiralAssistant;

/// <summary>
/// Whether the assistant is available for the user.
/// </summary>
public class CosmiralAssistantStatus
{
    /// <summary>
    /// Gets or sets a value indicating whether the user can use the assistant.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the questions left today (null = no limit).
    /// </summary>
    public int? Remaining { get; set; }
}

/// <summary>
/// One message of the conversation, as the app keeps it.
/// </summary>
public class CosmiralAssistantMessage
{
    /// <summary>
    /// Gets or sets who wrote it: user or assistant.
    /// </summary>
    public string Role { get; set; } = "user";

    /// <summary>
    /// Gets or sets the text.
    /// </summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// A question for the assistant, with the conversation so far.
/// </summary>
public class CosmiralAssistantChatRequest
{
    /// <summary>
    /// Gets or sets the conversation so far; the last message is the new question.
    /// </summary>
    public IReadOnlyList<CosmiralAssistantMessage> Messages { get; set; } = [];

    /// <summary>
    /// Gets or sets the library the user is in (null = the whole server).
    /// </summary>
    public Guid? LibraryId { get; set; }
}

/// <summary>
/// A title the assistant recommends.
/// </summary>
public class CosmiralAssistantRecommendation
{
    /// <summary>
    /// Gets or sets the id of the title.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets why it fits what was asked.
    /// </summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the card of the title (name, poster, backdrop, logo), as the home shows it.
    /// </summary>
    public MediaBrowser.Model.Home.HomeCard? Card { get; set; }
}

/// <summary>
/// The answer of the assistant.
/// </summary>
public class CosmiralAssistantChatResponse
{
    /// <summary>
    /// Gets or sets the text of the answer.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the titles recommended, in order.
    /// </summary>
    public IReadOnlyList<CosmiralAssistantRecommendation> Items { get; set; } = [];

    /// <summary>
    /// Gets or sets the questions left today (null = no limit).
    /// </summary>
    public int? Remaining { get; set; }
}
