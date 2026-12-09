using System;

namespace MediaBrowser.Model.Discovery;

/// <summary>
/// How the top 10 rows (home and movie libraries) are built: automatically from what people watch
/// right now (TMDb), or by hand with titles picked by the administrator. Each library can follow these
/// general settings or have its own.
/// </summary>
public class Top10Settings
{
    /// <summary>
    /// Gets or sets a value indicating whether the movies top 10 is picked by hand.
    /// </summary>
    public bool MoviesManual { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the series top 10 is picked by hand.
    /// </summary>
    public bool SeriesManual { get; set; }

    /// <summary>
    /// Gets or sets the movies picked by hand, in ranking order (at most 10).
    /// </summary>
    public Guid[] Movies { get; set; } = [];

    /// <summary>
    /// Gets or sets the series picked by hand, in ranking order (at most 10).
    /// </summary>
    public Guid[] Series { get; set; } = [];

    /// <summary>
    /// Gets or sets the libraries with their own top 10 (the rest follow the general settings).
    /// </summary>
    public Top10LibrarySettings[] Libraries { get; set; } = [];
}

/// <summary>
/// The top 10 of one library, when it does not follow the general settings.
/// </summary>
public class Top10LibrarySettings
{
    /// <summary>
    /// Gets or sets the library id.
    /// </summary>
    public Guid LibraryId { get; set; }

    /// <summary>
    /// Gets or sets how its movies top 10 is built: <c>null</c> follows the general settings, <c>false</c> is
    /// automatic, <c>true</c> is picked by hand.
    /// </summary>
    public bool? MoviesManual { get; set; }

    /// <summary>
    /// Gets or sets how its series top 10 is built: <c>null</c> follows the general settings, <c>false</c> is
    /// automatic, <c>true</c> is picked by hand.
    /// </summary>
    public bool? SeriesManual { get; set; }

    /// <summary>
    /// Gets or sets its movies picked by hand, in ranking order (at most 10).
    /// </summary>
    public Guid[] Movies { get; set; } = [];

    /// <summary>
    /// Gets or sets its series picked by hand, in ranking order (at most 10).
    /// </summary>
    public Guid[] Series { get; set; } = [];
}
