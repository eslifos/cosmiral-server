namespace MediaBrowser.Model.CosmiralDj;

/// <summary>
/// What the server found for the DJ on this machine and the local network, and the settings it suggests with it.
/// </summary>
public class CosmiralDjSetup
{
    /// <summary>
    /// Gets or sets the address of the Ollama found, if any.
    /// </summary>
    public string? OllamaUrl { get; set; }

    /// <summary>
    /// Gets or sets the models that Ollama already has.
    /// </summary>
    public string[] OllamaModels { get; set; } = [];

    /// <summary>
    /// Gets or sets the model to download into Ollama when it has none that serves (null when it has one).
    /// </summary>
    public string? ModelToDownload { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the assistant has a Gemini key, so the DJ can write with Gemini.
    /// </summary>
    public bool GeminiReady { get; set; }

    /// <summary>
    /// Gets or sets the address of the natural voice found (an OpenAI-style /v1/audio/speech server), if any.
    /// </summary>
    public string? VoiceUrl { get; set; }

    /// <summary>
    /// Gets or sets the speakers that natural voice has, when it says them.
    /// </summary>
    public string[] Voices { get; set; } = [];

    /// <summary>
    /// Gets or sets the address of a Piper server found, if any.
    /// </summary>
    public string? PiperUrl { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this server has the Piper that comes with Cosmiral.
    /// </summary>
    public bool PiperBundled { get; set; }

    /// <summary>
    /// Gets or sets the settings suggested with what was found (not saved yet).
    /// </summary>
    public CosmiralDjOptions Suggested { get; set; } = new();
}
