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
}
