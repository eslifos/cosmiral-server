using System;

namespace MediaBrowser.Model.CosmiralDj;

/// <summary>
/// Settings of the DJ that talks between the songs of a radio (saved in the configuration folder). Everything runs on
/// the local network: a small language model writes what it says and a voice reads it.
/// </summary>
public class CosmiralDjOptions
{
    /// <summary>
    /// The default address of Ollama (next to the server).
    /// </summary>
    public const string DefaultLlmUrl = "http://127.0.0.1:11434";

    /// <summary>
    /// The default model of Ollama.
    /// </summary>
    public const string DefaultLlmModel = "qwen3:1.7b";

    /// <summary>
    /// The default model of the natural voice (Spanish forced).
    /// </summary>
    public const string DefaultVoiceModel = "tts-1-es";

    /// <summary>
    /// The default speaker of the natural voice.
    /// </summary>
    public const string DefaultVoiceName = "Ryan";

    /// <summary>
    /// The default address of Piper: none, the one that comes with Cosmiral reads.
    /// </summary>
    public const string DefaultFallbackUrl = "";

    /// <summary>
    /// The default voice of Piper.
    /// </summary>
    public const string DefaultFallbackVoice = "es_MX-claude-high";

    /// <summary>
    /// Gets or sets the users that hear the DJ.
    /// </summary>
    public Guid[] EnabledUserIds { get; set; } = [];

    /// <summary>
    /// Gets or sets the address of Ollama, which writes what the DJ says; "gemini" writes with Gemini and the key of the
    /// assistant; empty uses only the fixed sentences.
    /// </summary>
    public string LlmUrl { get; set; } = DefaultLlmUrl;

    /// <summary>
    /// Gets or sets the model of Ollama, or of Gemini (the assistant's default Gemini model when it is not a Gemini name).
    /// </summary>
    public string LlmModel { get; set; } = DefaultLlmModel;

    /// <summary>
    /// Gets or sets the address of the natural voice (an OpenAI-style /v1/audio/speech server);
    /// empty uses only Piper.
    /// </summary>
    public string VoiceUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the model asked to the natural voice.
    /// </summary>
    public string VoiceModel { get; set; } = DefaultVoiceModel;

    /// <summary>
    /// Gets or sets the speaker of the natural voice.
    /// </summary>
    public string VoiceName { get; set; } = DefaultVoiceName;

    /// <summary>
    /// Gets or sets the address of a Piper server, the voice used when the natural one does not answer; empty (or when it
    /// does not answer) reads with the Piper that comes with Cosmiral.
    /// </summary>
    public string FallbackUrl { get; set; } = DefaultFallbackUrl;

    /// <summary>
    /// Gets or sets the voice of Piper.
    /// </summary>
    public string FallbackVoice { get; set; } = DefaultFallbackVoice;

    /// <summary>
    /// Gets or sets how many songs play between two times the DJ talks.
    /// </summary>
    public int SongsPerTalk { get; set; } = 3;
}
