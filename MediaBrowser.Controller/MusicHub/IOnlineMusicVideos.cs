using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities.Audio;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// The official video of a song found online: its artist on MusicBrainz leads to the artist's page on IMVDb, where the
/// video with the song's title is chosen; the server downloads it (yt-dlp, as the trailers) so the app plays it with
/// its own player. Nothing sends the user to another site.
/// </summary>
public interface IOnlineMusicVideos
{
    /// <summary>
    /// Gets what is known of the video of a song now, without waiting. When it is not known yet the search starts in
    /// the background, and the next call has the answer.
    /// </summary>
    /// <param name="song">The song.</param>
    /// <param name="prepare">Whether to download the video now if there is one (the user wants videos).</param>
    /// <returns>The video (or that it is being looked for), or <c>null</c> when the song has none.</returns>
    OnlineMusicVideo? Get(Audio song, bool prepare);

    /// <summary>
    /// Gets the downloaded file of the video of a song, downloading it first if needed.
    /// </summary>
    /// <param name="song">The song.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The file path, or <c>null</c> when the song has no video or it could not be downloaded.</returns>
    Task<string?> GetFileAsync(Audio song, CancellationToken cancellationToken);
}
