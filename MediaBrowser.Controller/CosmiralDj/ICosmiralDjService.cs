using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Model.CosmiralDj;

namespace MediaBrowser.Controller.CosmiralDj;

/// <summary>
/// The DJ that talks between the songs of a radio, with a local language model and a local voice.
/// </summary>
public interface ICosmiralDjService
{
    /// <summary>
    /// Gets the settings.
    /// </summary>
    /// <returns>The settings.</returns>
    CosmiralDjOptions GetSettings();

    /// <summary>
    /// Saves the settings.
    /// </summary>
    /// <param name="settings">The new settings.</param>
    /// <returns>The saved settings.</returns>
    CosmiralDjOptions SaveSettings(CosmiralDjOptions settings);

    /// <summary>
    /// Gets whether a user hears the DJ.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The status.</returns>
    CosmiralDjStatus GetStatus(User user);

    /// <summary>
    /// Starts writing and reading a talk; its audio is asked later with <see cref="GetAudioAsync"/>.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="request">What comes before and after it.</param>
    /// <returns>The talk, or null when the user does not hear the DJ or asks too many at once.</returns>
    CosmiralDjTalk? CreateTalk(User user, CosmiralDjTalkRequest request);

    /// <summary>
    /// Gets a talk of the user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="id">The id of the talk.</param>
    /// <returns>The talk, or null when it is not one of the user.</returns>
    CosmiralDjTalk? GetTalk(User user, string id);

    /// <summary>
    /// Gets the audio of a talk, waiting for it a while; silence when no voice could read it.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="id">The id of the talk.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The audio and its type, or null when the talk is not one of the user.</returns>
    Task<(byte[] Audio, string ContentType)?> GetAudioAsync(User user, string id, CancellationToken cancellationToken);

    /// <summary>
    /// Writes and reads a talk now, saying what worked.
    /// </summary>
    /// <param name="user">The administrator testing.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    Task<CosmiralDjTestResult> TestAsync(User user, CancellationToken cancellationToken);

    /// <summary>
    /// Looks for what the DJ uses (Ollama, a natural voice, Piper) on this machine and next to it, and suggests the
    /// settings with what it found (it saves nothing).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What it found.</returns>
    Task<CosmiralDjSetup> DetectAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Starts downloading a model into Ollama.
    /// </summary>
    /// <param name="request">The Ollama and the model.</param>
    /// <returns>How the download goes.</returns>
    CosmiralDjDownload StartDownload(CosmiralDjDownloadRequest request);

    /// <summary>
    /// Gets how the download of a model goes.
    /// </summary>
    /// <returns>How it goes, or null when none was asked for.</returns>
    CosmiralDjDownload? GetDownload();
}
