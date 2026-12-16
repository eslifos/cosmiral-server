using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.CosmiralDj;

/// <summary>
/// Whether the current user hears the DJ.
/// </summary>
public class CosmiralDjStatus
{
    /// <summary>
    /// Gets or sets a value indicating whether the DJ talks in the radios of the user.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets how many songs play between two times the DJ talks.
    /// </summary>
    public int SongsPerTalk { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the natural voice reads the talks. It takes a while for each one, so a
    /// radio starts with a song and the DJ opens it after that song (with Piper it opens it at once).
    /// </summary>
    public bool NaturalVoice { get; set; }
}

/// <summary>
/// A time the DJ talks, asked by the app when it puts it in the queue (it is written and read meanwhile).
/// </summary>
public class CosmiralDjTalkRequest
{
    /// <summary>
    /// Gets or sets the moment: "intro" when the radio starts, else between two songs.
    /// </summary>
    public string Moment { get; set; } = "next";

    /// <summary>
    /// Gets or sets the songs that come after the talk, in order (the first ones are announced).
    /// </summary>
    public IReadOnlyList<Guid> SongIds { get; set; } = [];

    /// <summary>
    /// Gets or sets the song that played before the talk.
    /// </summary>
    public Guid? PreviousId { get; set; }

    /// <summary>
    /// Gets or sets the name of the radio ("Radio of Ed Sheeran").
    /// </summary>
    public string? RadioTitle { get; set; }

    /// <summary>
    /// Gets or sets the personality of the radio (faithful, explorer, energy, decades, calm).
    /// </summary>
    public string? Personality { get; set; }
}

/// <summary>
/// A time the DJ talks.
/// </summary>
public class CosmiralDjTalk
{
    /// <summary>
    /// Gets or sets the id, for its audio (/Cosmiral/Dj/Talks/{id}/Audio).
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets what the DJ says, once written.
    /// </summary>
    public string? Text { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether its audio is ready.
    /// </summary>
    public bool Ready { get; set; }

    /// <summary>
    /// Gets or sets the voice that read it: natural, fallback, or none (silence).
    /// </summary>
    public string? Voice { get; set; }
}

/// <summary>
/// What the test of the panel found, piece by piece.
/// </summary>
public class CosmiralDjTestResult
{
    /// <summary>
    /// Gets or sets the talk written for the test, to listen to.
    /// </summary>
    public CosmiralDjTalk Talk { get; set; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether the language model wrote the text (else a fixed sentence).
    /// </summary>
    public bool LlmOk { get; set; }

    /// <summary>
    /// Gets or sets what failed with the language model.
    /// </summary>
    public string? LlmError { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the natural voice answered.
    /// </summary>
    public bool VoiceOk { get; set; }

    /// <summary>
    /// Gets or sets what failed with the natural voice.
    /// </summary>
    public string? VoiceError { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Piper answered.
    /// </summary>
    public bool FallbackOk { get; set; }

    /// <summary>
    /// Gets or sets what failed with Piper.
    /// </summary>
    public string? FallbackError { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this server has the Piper that comes with Cosmiral (it reads when no
    /// other Piper is set or answers).
    /// </summary>
    public bool FallbackBundled { get; set; }
}
