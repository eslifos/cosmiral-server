using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.ModelBinders;
using Jellyfin.Api.Models.MusicHubDtos;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.MusicHub;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// The music section: moods, similar songs, the analysis of a song and its video.
/// </summary>
[Route("MusicHub")]
[Authorize]
public class MusicHubController : BaseJellyfinApiController
{
    private const int MaxTracks = 100;

    private readonly IMusicHubService _music;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IDtoService _dtoService;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IOnlineMusicVideos _onlineVideos;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicHubController"/> class.
    /// </summary>
    /// <param name="music">The music section.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="dtoService">The item writer.</param>
    /// <param name="mediaEncoder">The media encoder.</param>
    /// <param name="onlineVideos">The official videos found online.</param>
    public MusicHubController(IMusicHubService music, IUserManager userManager, ILibraryManager libraryManager, IDtoService dtoService, IMediaEncoder mediaEncoder, IOnlineMusicVideos onlineVideos)
    {
        _onlineVideos = onlineVideos;
        _music = music;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _dtoService = dtoService;
        _mediaEncoder = mediaEncoder;
    }

    /// <summary>
    /// Gets the moods that have songs.
    /// </summary>
    /// <response code="200">Moods returned.</response>
    /// <returns>The moods.</returns>
    [HttpGet("Moods")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<MusicMood>> GetMoods() => Ok(_music.GetMoods());

    /// <summary>
    /// Gets songs of a mood.
    /// </summary>
    /// <param name="mood">The key of the mood.</param>
    /// <param name="parentId">The library.</param>
    /// <param name="limit">How many songs.</param>
    /// <response code="200">Songs returned.</response>
    /// <returns>The songs.</returns>
    [HttpGet("Moods/{mood}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<IReadOnlyList<BaseItemDto>> GetMoodTracks([FromRoute] string mood, [FromQuery] Guid? parentId, [FromQuery] int limit = 50)
    {
        var user = CurrentUser();
        return user is null ? Unauthorized() : Ok(Write(_music.GetMoodTracks(user, mood, parentId, Math.Clamp(limit, 1, MaxTracks)), user));
    }

    /// <summary>
    /// Gets the songs most similar to one.
    /// </summary>
    /// <param name="itemId">The song.</param>
    /// <param name="limit">How many songs.</param>
    /// <response code="200">Songs returned.</response>
    /// <response code="404">The song does not exist for this user.</response>
    /// <returns>The songs.</returns>
    [HttpGet("Similar/{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<BaseItemDto>> GetSimilar([FromRoute] Guid itemId, [FromQuery] int limit = 30)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        return Song(itemId, user) is null ? NotFound() : Ok(Write(_music.GetSimilar(user, itemId, Math.Clamp(limit, 1, MaxTracks)), user));
    }

    /// <summary>
    /// Gets the songs that go well with one: they follow it without breaking its ambiance (tempo, sound, key, genres).
    /// </summary>
    /// <param name="itemId">The song.</param>
    /// <param name="limit">How many songs.</param>
    /// <response code="200">Songs returned; none when the song was not analyzed yet.</response>
    /// <response code="404">The song does not exist for this user.</response>
    /// <returns>The songs, the best first.</returns>
    [HttpGet("Songs/{itemId}/Matches")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<MusicMatch>> GetMatches([FromRoute] Guid itemId, [FromQuery] int limit = 12)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        if (Song(itemId, user) is null)
        {
            return NotFound();
        }

        var matches = _music.GetMatches(user, itemId, Math.Clamp(limit, 1, MaxTracks));
        var items = Write(matches.Select(m => m.Item).ToList(), user);
        IReadOnlyList<MusicMatch> result = items.Select((dto, i) => new MusicMatch(dto, (int)Math.Round(matches[i].Fit * 100))).ToList();
        return Ok(result);
    }

    /// <summary>
    /// Gets the personal mixes of the user, as the task "Prepare your mixes" made them last (every morning): daily
    /// mixes, on repeat, rediscover, new releases of their artists and the weekly discovery.
    /// </summary>
    /// <response code="200">Mixes returned (none before the task first runs).</response>
    /// <returns>The mixes.</returns>
    [HttpGet("Mixes")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<IReadOnlyList<MusicMix>> GetMixes()
    {
        var user = CurrentUser();
        return user is null ? Unauthorized() : Ok(_music.GetMixes(user));
    }

    /// <summary>
    /// Gets the songs of a personal mix.
    /// </summary>
    /// <param name="mixId">The mix: daily-1 … daily-6, onrepeat, rediscover, newreleases or weekly.</param>
    /// <response code="200">Songs returned.</response>
    /// <response code="404">The user has no such mix.</response>
    /// <returns>The songs, in order.</returns>
    [HttpGet("Mixes/{mixId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<BaseItemDto>> GetMixSongs([FromRoute] string mixId)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        var songs = _music.GetMixSongs(user, mixId);
        return songs.Count == 0 ? NotFound() : Ok(Write(songs, user));
    }

    /// <summary>
    /// Gets the most played songs of an artist on the server (the plays of every user added up), with their plays;
    /// when nobody played the artist yet, the songs of their newest releases with 0 plays.
    /// </summary>
    /// <param name="artistId">The artist.</param>
    /// <param name="limit">How many songs.</param>
    /// <response code="200">Songs returned.</response>
    /// <returns>The songs, the most played first.</returns>
    [HttpGet("Artists/{artistId}/Popular")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<IReadOnlyList<MusicPopularSong>> GetPopular([FromRoute] Guid artistId, [FromQuery] int limit = 10)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        var popular = _music.GetPopular(user, artistId, Math.Clamp(limit, 1, 50));
        var items = Write(popular.Select(p => p.Song).ToList(), user);
        IReadOnlyList<MusicPopularSong> songs = items.Select((item, i) => new MusicPopularSong(item, popular[i].Plays)).ToList();
        return Ok(songs);
    }

    /// <summary>
    /// Gets the year of the user in music: minutes, songs and artists, and the most played songs, albums, artists and
    /// genres (the songs played last that year, with their plays).
    /// </summary>
    /// <param name="year">The year; this one if not given.</param>
    /// <param name="top">How many in each list.</param>
    /// <response code="200">Summary returned.</response>
    /// <returns>The summary of the year.</returns>
    [HttpGet("Year")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<MusicYearDto> GetYear([FromQuery] int? year = null, [FromQuery] int top = 5)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        var which = year ?? DateTime.Now.Year;
        var summary = _music.GetYear(user, which, Math.Clamp(top, 1, 20));
        var options = new DtoOptions(false) { EnableImages = true };

        IReadOnlyList<MusicYearTop> Items(IReadOnlyList<YearTop> tops) => tops
            .Select(t => (Top: t, Item: Guid.TryParse(t.Key, out var id) ? _libraryManager.GetItemById(id) : null))
            .Where(p => p.Item is not null && p.Item.IsVisible(user))
            .Select(p => new MusicYearTop(_dtoService.GetBaseItemDto(p.Item!, options, user), p.Item!.Name, p.Top.Plays, p.Top.Minutes))
            .ToList();

        IReadOnlyList<MusicYearTop> artists = summary.TopArtists.Select(t =>
        {
            var artist = _libraryManager.GetArtist(t.Key, options);
            return new MusicYearTop(artist is null ? null : _dtoService.GetBaseItemDto(artist, options, user), t.Key, t.Plays, t.Minutes);
        }).ToList();
        IReadOnlyList<MusicYearTop> genres = summary.TopGenres.Select(t => new MusicYearTop(null, t.Key, t.Plays, t.Minutes)).ToList();

        return Ok(new MusicYearDto(which, summary.Minutes, summary.Plays, summary.Songs, summary.Artists, Items(summary.TopSongs), Items(summary.TopAlbums), artists, genres));
    }

    /// <summary>
    /// Gets the smart lists of the user with how many songs their rules choose now. The first time, four examples:
    /// for running, added this month, the 100 most played and the never played of the favorite artists.
    /// </summary>
    /// <response code="200">Lists returned.</response>
    /// <returns>The lists.</returns>
    [HttpGet("SmartLists")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<IReadOnlyList<MusicSmartListInfo>> GetSmartLists()
    {
        var user = CurrentUser();
        return user is null ? Unauthorized() : Ok(_music.GetSmartLists(user));
    }

    /// <summary>
    /// Saves a smart list of the user: its name, rules, order and limit. A list with an id that is not one of the
    /// user is created.
    /// </summary>
    /// <param name="list">The list.</param>
    /// <response code="200">The list saved.</response>
    /// <returns>The list saved.</returns>
    [HttpPost("SmartLists")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<MusicSmartList> SaveSmartList([FromBody, Required] MusicSmartList list)
    {
        var user = CurrentUser();
        return user is null ? Unauthorized() : Ok(_music.SaveSmartList(user, list));
    }

    /// <summary>
    /// Deletes a smart list of the user.
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <response code="204">Deleted.</response>
    /// <response code="404">The user has no such list.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("SmartLists/{listId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult DeleteSmartList([FromRoute] Guid listId)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        return _music.DeleteSmartList(user, listId) ? NoContent() : NotFound();
    }

    /// <summary>
    /// Gets the songs a smart list chooses now (they are chosen again every time it is opened).
    /// </summary>
    /// <param name="listId">The list.</param>
    /// <response code="200">Songs returned.</response>
    /// <response code="404">The user has no such list.</response>
    /// <returns>The songs, in order.</returns>
    [HttpGet("SmartLists/{listId}/Songs")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<IReadOnlyList<BaseItemDto>> GetSmartListSongs([FromRoute] Guid listId)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        var songs = _music.GetSmartListSongs(user, listId);
        return songs is null ? NotFound() : Ok(Write(songs, user));
    }

    /// <summary>
    /// Gets the next songs of an endless radio. The queue already played or waiting goes in excludeIds, in order: those
    /// songs do not come back, and the last ones keep their artists apart and set the key to follow.
    /// </summary>
    /// <param name="kind">track, artist, album, library, deepcuts, timetravel, adventure, mood or genre.</param>
    /// <param name="seedId">The song, artist or album it starts from (the song an adventure starts from).</param>
    /// <param name="targetId">The song an adventure goes to.</param>
    /// <param name="decade">The decade of a time travel (1990); every year when missing.</param>
    /// <param name="mood">The mood of a mood radio.</param>
    /// <param name="genre">The genre of a genre radio.</param>
    /// <param name="dj">The personality of the DJ: faithful, explorer, energy, decades or calm.</param>
    /// <param name="excludeIds">The songs of the queue, in order.</param>
    /// <param name="limit">How many songs.</param>
    /// <response code="200">Songs returned (none when the seed is missing or nothing fits).</response>
    /// <response code="400">Unknown kind of radio or DJ, or a seed that the radio needs is missing.</response>
    /// <returns>The songs, in order.</returns>
    [HttpGet("Radio/{kind}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<IReadOnlyList<BaseItemDto>> GetRadio(
        [FromRoute] string kind,
        [FromQuery] Guid? seedId,
        [FromQuery] Guid? targetId,
        [FromQuery] int? decade,
        [FromQuery] string? mood,
        [FromQuery] string? genre,
        [FromQuery] string? dj,
        [FromQuery, ModelBinder(typeof(CommaDelimitedCollectionModelBinder))] Guid[] excludeIds,
        [FromQuery] int limit = 20)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        if (!Enum.TryParse<MusicRadioKind>(kind, true, out var radio) || !Enum.IsDefined(radio))
        {
            return BadRequest("Unknown kind of radio");
        }

        var personality = MusicDj.Faithful;
        if (!string.IsNullOrEmpty(dj) && (!Enum.TryParse(dj, true, out personality) || !Enum.IsDefined(personality)))
        {
            return BadRequest("Unknown DJ");
        }

        var needsSeed = radio is MusicRadioKind.Track or MusicRadioKind.Artist or MusicRadioKind.Album or MusicRadioKind.Adventure;
        if ((needsSeed && seedId is null) || (radio == MusicRadioKind.Adventure && targetId is null)
            || (radio == MusicRadioKind.Mood && string.IsNullOrWhiteSpace(mood)) || (radio == MusicRadioKind.Genre && string.IsNullOrWhiteSpace(genre)))
        {
            return BadRequest("This radio needs its seed");
        }

        var request = new MusicRadioRequest(radio, seedId, targetId, decade, mood, genre, personality, excludeIds, Math.Clamp(limit, 1, MaxTracks));
        return Ok(Write(_music.GetRadio(user, request), user));
    }

    /// <summary>
    /// Gets the analysis of a song and whether it has a video: one stored next to it, or its official video found
    /// online (downloaded by the server, so it plays in the app).
    /// </summary>
    /// <param name="itemId">The song.</param>
    /// <param name="prepare">Whether the user wants its video: an official one found online is downloaded now.</param>
    /// <response code="200">Information returned.</response>
    /// <response code="404">The song does not exist for this user.</response>
    /// <returns>The information.</returns>
    [HttpGet("Songs/{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<MusicSongInfo> GetSong([FromRoute] Guid itemId, [FromQuery] bool prepare = false)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        var song = Song(itemId, user);
        if (song is null)
        {
            return NotFound();
        }

        var analysis = _music.GetAnalysis(itemId);
        if (_music.FindVideo(song) is not null)
        {
            return new MusicSongInfo(true, analysis, true, false, null);
        }

        var online = _onlineVideos.Get(song, prepare && user.HasPermission(PermissionKind.EnableMediaPlayback));
        var found = online?.Title is not null;
        return new MusicSongInfo(found, analysis, found && online!.Ready, online?.Searching ?? false, found ? online : null);
    }

    /// <summary>
    /// Streams the video that goes with a song: the one next to it, else its official video (downloaded first if needed).
    /// </summary>
    /// <param name="itemId">The song.</param>
    /// <param name="cancellationToken">Stops waiting when the player goes.</param>
    /// <response code="200">Video returned.</response>
    /// <response code="403">The user cannot play media.</response>
    /// <response code="404">The song has no video.</response>
    /// <returns>The video.</returns>
    [HttpGet("Songs/{itemId}/Video")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetVideo([FromRoute] Guid itemId, CancellationToken cancellationToken = default)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        if (!user.HasPermission(PermissionKind.EnableMediaPlayback))
        {
            return Forbid();
        }

        var song = Song(itemId, user);
        var path = song is null ? null : _music.FindVideo(song);
        if (song is not null && path is null)
        {
            path = await _onlineVideos.GetFileAsync(song, cancellationToken).ConfigureAwait(false);
        }

        if (path is null || !System.IO.File.Exists(path))
        {
            return NotFound();
        }

        if (Path.GetExtension(path).Equals(".mkv", StringComparison.OrdinalIgnoreCase))
        {
            await StreamAsMp4Async(path).ConfigureAwait(false);
            return new EmptyResult();
        }

        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            _ => "video/mp4"
        };
        return PhysicalFile(path, type, true);
    }

    /// <summary>Browsers do not open .mkv: the same picture goes in an MP4 as it is sent, and only the sound is converted.</summary>
    private async Task StreamAsMp4Async(string path)
    {
        var start = new ProcessStartInfo(_mediaEncoder.EncoderPath)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        string[] arguments =
        [
            "-nostdin", "-hide_banner", "-loglevel", "fatal", "-i", path, "-map", "0:v:0", "-map", "0:a:0?", "-sn", "-c:v", "copy",
            "-c:a", "aac", "-b:a", "192k", "-movflags", "frag_keyframe+empty_moov+default_base_moof", "-f", "mp4", "pipe:1"
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var ffmpeg = Process.Start(start) ?? throw new InvalidOperationException("The media encoder could not start");
        Response.ContentType = "video/mp4";
        try
        {
            await ffmpeg.StandardOutput.BaseStream.CopyToAsync(Response.Body, HttpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            // The viewer left: the conversion ends below
        }
        finally
        {
            if (!ffmpeg.HasExited)
            {
                ffmpeg.Kill(true);
            }
        }
    }

    /// <summary>
    /// Gets the playlists of songs of the user, and the ones of other people they can play (shared with them or
    /// public): the second ones are recommendations of the music section, not lists of their own.
    /// </summary>
    /// <param name="limit">How many of each.</param>
    /// <response code="200">Playlists returned.</response>
    /// <returns>The playlists.</returns>
    [HttpGet("Playlists")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<MusicPlaylists> GetPlaylists([FromQuery] int limit = 20)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized();
        }

        limit = Math.Clamp(limit, 1, MaxTracks);
        var lists = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Playlist],
            Recursive = true
        }).OfType<Playlist>()
            .Where(p => p.MediaType == MediaType.Audio && p.IsVisible(user))
            .ToList();
        var (mine, others) = MusicPlaylistsOf.Split(lists, user.Id, limit);
        var recommended = Write(others, user)
            .Zip(others, (dto, list) => new MusicSharedPlaylist(dto, _userManager.GetUserById(((Playlist)list).OwnerUserId)?.Username ?? string.Empty))
            .ToList();
        return Ok(new MusicPlaylists(Write(mine, user), recommended));
    }

    private User? CurrentUser() => _userManager.GetUserById(User.GetUserId());

    private Audio? Song(Guid itemId, User user) => _libraryManager.GetItemById<Audio>(itemId, user);

    private IReadOnlyList<BaseItemDto> Write(IReadOnlyList<BaseItem> items, User user)
        => _dtoService.GetBaseItemDtos(items, new DtoOptions(false) { EnableImages = true }, user);
}

/// <summary>
/// What the player needs to know of a song.
/// </summary>
/// <param name="HasVideo">Whether it has a video.</param>
/// <param name="Analysis">Its analysis, if it was analyzed.</param>
/// <param name="VideoReady">Whether its video plays at once (stored, or already downloaded).</param>
/// <param name="VideoSearching">Whether its official video is still being looked for (asking again tells).</param>
/// <param name="OnlineVideo">Its official video found online: title, director and year.</param>
public sealed record MusicSongInfo(bool HasVideo, MusicAnalysis? Analysis, bool VideoReady, bool VideoSearching, OnlineMusicVideo? OnlineVideo);
