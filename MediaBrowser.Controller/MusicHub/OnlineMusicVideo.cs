namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// The official video of a song.
/// </summary>
/// <param name="Title">The title of the video; null while it is looked for.</param>
/// <param name="Director">Who directed it, when known.</param>
/// <param name="Year">The year it came out, when known.</param>
/// <param name="Ready">Whether it is downloaded and plays at once.</param>
/// <param name="Searching">Whether it is still being looked for (asking again in a while tells).</param>
public sealed record OnlineMusicVideo(string? Title, string? Director, int? Year, bool Ready, bool Searching);
