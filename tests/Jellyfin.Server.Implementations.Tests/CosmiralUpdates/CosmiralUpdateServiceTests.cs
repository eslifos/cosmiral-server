using Emby.Server.Implementations.CosmiralUpdates;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralUpdates;

public class CosmiralUpdateServiceTests
{
    [Theory]
    [InlineData("12.4.0-14", "12.4.0-13", true)]
    [InlineData("v12.4.0-14", "12.4.0-13", true)]
    [InlineData("12.4.0-10", "12.4.0-9", true)]
    [InlineData("12.5.0-1", "12.4.0-20", true)]
    [InlineData("13.0.0-1", "12.9.9-99", true)]
    [InlineData("12.4.0-13", "12.4.0-13", false)]
    [InlineData("12.4.0-12", "12.4.0-13", false)]
    [InlineData("12.4.0-9", "12.4.0-10", false)]
    [InlineData("nightly", "12.4.0-13", false)]
    [InlineData("12.4.0-14", null, false)]
    [InlineData(null, "12.4.0-13", false)]
    public void IsNewer_ComparesEveryNumber(string? candidate, string? current, bool expected)
    {
        Assert.Equal(expected, CosmiralUpdateService.IsNewer(candidate, current));
    }

    [Theory]
    [InlineData("12.4.0-13", new[] { 12, 4, 0, 13 })]
    [InlineData(" v1.2.3-4 ", new[] { 1, 2, 3, 4 })]
    public void ParseVersion_ReadsTheFourNumbers(string text, int[] expected)
    {
        Assert.Equal(expected, CosmiralUpdateService.ParseVersion(text));
    }

    [Theory]
    [InlineData("12.4.0")]
    [InlineData("12.4.0-13; rm -rf /")]
    [InlineData("")]
    public void ParseVersion_RejectsAnythingElse(string text)
    {
        Assert.Null(CosmiralUpdateService.ParseVersion(text));
    }

    [Fact]
    public void FindChecksum_ReadsBothSha256sumFormats()
    {
        var hashA = new string('a', 64);
        var hashB = new string('B', 64);
        var sums = $"{hashA}  cosmiral_12.4.0-14_amd64.deb\n{hashB} *cosmiral-12.4.0-14-android.apk\r\n";

        Assert.Equal(hashA, CosmiralUpdateService.FindChecksum(sums, "cosmiral_12.4.0-14_amd64.deb"));
        Assert.Equal(hashB.ToLowerInvariant(), CosmiralUpdateService.FindChecksum(sums, "cosmiral-12.4.0-14-android.apk"));
        Assert.Null(CosmiralUpdateService.FindChecksum(sums, "cosmiral_12.4.0-14_arm64.deb"));
        Assert.Null(CosmiralUpdateService.FindChecksum("short  cosmiral_12.4.0-14_amd64.deb", "cosmiral_12.4.0-14_amd64.deb"));
    }
}
