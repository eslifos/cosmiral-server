namespace MediaBrowser.Model.Entities;

/// <summary>
/// What kind of release a music album is.
/// </summary>
public enum ReleaseType
{
    /// <summary>
    /// A regular album (also what an album not classified yet counts as).
    /// </summary>
    Album = 0,

    /// <summary>
    /// A single: one to three songs.
    /// </summary>
    Single = 1,

    /// <summary>
    /// An EP: four to six songs.
    /// </summary>
    EP = 2,

    /// <summary>
    /// A compilation: greatest hits, a collection, or songs by various artists.
    /// </summary>
    Compilation = 3,

    /// <summary>
    /// A live recording.
    /// </summary>
    Live = 4,

    /// <summary>
    /// A release of remixes.
    /// </summary>
    Remix = 5
}
