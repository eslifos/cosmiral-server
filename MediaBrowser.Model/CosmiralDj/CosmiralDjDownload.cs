using System;

namespace MediaBrowser.Model.CosmiralDj;

/// <summary>
/// How the download of a model into Ollama goes.
/// </summary>
public class CosmiralDjDownload
{
    /// <summary>
    /// Gets or sets the model.
    /// </summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether it is still downloading.
    /// </summary>
    public bool Running { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it finished well.
    /// </summary>
    public bool Done { get; set; }

    /// <summary>
    /// Gets or sets what failed, if it failed.
    /// </summary>
    public string? Error { get; set; }

    /// <summary>
    /// Gets or sets the bytes downloaded.
    /// </summary>
    public long Completed { get; set; }

    /// <summary>
    /// Gets or sets the bytes in all (0 while unknown).
    /// </summary>
    public long Total { get; set; }

    /// <summary>
    /// Gets or sets when it started (UTC).
    /// </summary>
    public DateTime Started { get; set; }
}
