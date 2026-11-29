using System.IO;
using Emby.Server.Implementations.Discovery;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Discovery;

public class TrailerVideoServiceTests
{
    [Theory]
    [InlineData("ffmpeg")]
    [InlineData("")]
    [InlineData(null)]
    public void FfmpegLocationArgs_BareNameOrNone_LetsYtDlpLookInThePath(string? encoderPath)
    {
        // yt-dlp takes a bare name as a missing file and then never joins picture and sound
        Assert.Empty(TrailerVideoService.FfmpegLocationArgs(encoderPath));
    }

    [Fact]
    public void FfmpegLocationArgs_FullPath_IsPassed()
    {
        var full = Path.Combine(Path.GetTempPath(), "ffmpeg");
        Assert.Equal(new[] { "--ffmpeg-location", full }, TrailerVideoService.FfmpegLocationArgs(full));
    }
}
