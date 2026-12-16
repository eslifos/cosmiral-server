namespace MediaBrowser.Model.CosmiralDj;

/// <summary>
/// A model to download into Ollama.
/// </summary>
public class CosmiralDjDownloadRequest
{
    /// <summary>
    /// Gets or sets the address of Ollama.
    /// </summary>
    public string OllamaUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the model.
    /// </summary>
    public string Model { get; set; } = CosmiralDjOptions.DefaultLlmModel;
}
