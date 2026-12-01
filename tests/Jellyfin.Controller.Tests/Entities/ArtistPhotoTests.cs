using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Controller.Tests.Entities;

public class ArtistPhotoTests
{
    private const string Metadata = "/config/metadata/library/ab/ab12";

    private static ItemImageInfo Image(string path) => new() { Path = path, Type = ImageType.Primary };

    [Theory]
    [InlineData("/config/metadata/library/ab/ab12/folder.png", true)]
    [InlineData("/config/metadata/library/ab/ab12/folder.jpg", false)]
    [InlineData("/music/Ed Sheeran/folder.png", false)]
    [InlineData("https://e-cdns-images.dzcdn.net/images/artist/1.png", false)]
    public void IsCollage_OnlyThePngTheServerMadeInTheMetadataFolder(string path, bool expected)
        => Assert.Equal(expected, ArtistPhoto.IsCollage(Metadata, Image(path)));

    [Fact]
    public void IsCollage_WithoutMetadataFolder_No()
        => Assert.False(ArtistPhoto.IsCollage((string?)null, Image("/config/metadata/library/ab/ab12/folder.png")));

    [Theory]
    // The gray figure Deezer gives for an artist without a photo (as the server saved it)
    [InlineData("eIQm3a_4%M~qWB~qofayofWBxuj[Riayj[_3ofofofofofj[WBayof", true)]
    // Photos: in color, or gray with a person on it
    [InlineData("LEHV6nWB2yk8pyo0adR*.7kCMdnj", false)]
    [InlineData("LKO2?U%2Tw=w]~RBVZRi};RPxuwH", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsBlank_OnlyTheGrayFigure(string? blurHash, bool expected)
        => Assert.Equal(expected, ArtistPhoto.IsBlank(blurHash));

    [Fact]
    public void HasPhoto_TheGrayFigureIsNoPhoto()
    {
        var artist = new MusicArtist();
        artist.SetImage(new ItemImageInfo { Path = "/config/metadata/library/ab/ab12/folder.jpg", Type = ImageType.Primary, BlurHash = "eIQm3a_4%M~qWB~qofayofWBxuj[Riayj[_3ofofofofofj[WBayof" }, 0);
        Assert.False(ArtistPhoto.HasPhoto(artist));
    }
}
