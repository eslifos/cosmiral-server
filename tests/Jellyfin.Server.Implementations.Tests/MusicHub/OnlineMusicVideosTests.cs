using System.Linq;
using Emby.Server.Implementations.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class OnlineMusicVideosTests
{
    // The pictures of an artist's page on IMVDb, as they come: "{id}-{artist}-{song}_music_video_…"
    private const string ArtistPage = """
        <img data-src="https://s3.amazonaws.com/images.imvdb.com/video/121779770452-robin-thicke-blurred-lines_music_video_ov.jpg?v=2" />
        <img src="https://s3.amazonaws.com/images.imvdb.com/video/121779770452-robin-thicke-blurred-lines_music_video_ov.jpg?v=2" />
        <img data-src="https://s3.amazonaws.com/images.imvdb.com/video/109301575774-robin-thicke-can-u-believe_music_video_ov.jpg" />
        <img data-src="https://s3.amazonaws.com/images.imvdb.com/video/100235068588-shaggy-looking-lovely_music_video_ov.jpg" />
        <img data-src="https://s3.amazonaws.com/images.imvdb.com/video/222092747228-robin-thicke-pretty-lil-heart.jpg" />
        """;

    [Fact]
    public void ReadArtistPage_KeepsTheArtistsOwnVideosOnce()
    {
        var videos = OnlineMusicVideos.ReadArtistPage(ArtistPage, "robin-thicke");

        Assert.Equal([121779770452L, 109301575774L, 222092747228L], videos.Select(v => v.Id));
        Assert.Equal(["blurredlines", "canubelieve", "prettylilheart"], videos.Select(v => v.Song));
    }

    [Theory]
    [InlineData("Blurred Lines", "blurredlines")]
    [InlineData("Blurred Lines (feat. T.I. & Pharrell)", "blurredlines")]
    [InlineData("Blurred Lines feat. T.I.", "blurredlines")]
    [InlineData("La Fórmula (Feat. Chris Jeday)", "laformula")]
    [InlineData("Amor con amor", "amorconamor")]
    [InlineData("Can U Believe - Remastered", "canubelieve")]
    public void SongKey_MatchesTheSongPartOfTheAddress(string title, string expected)
        => Assert.Equal(expected, OnlineMusicVideos.SongKey(title));

    [Fact]
    public void SongKey_IsEmptyWithoutATitle()
        => Assert.Equal(string.Empty, OnlineMusicVideos.SongKey("  "));
}
