using System.Net;
using Emby.Server.Implementations.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class LiveRadioTests
{
    private const string Id = "0F5F1741-70A5-4075-8995-836D059FFF8E";

    private static RadioBrowserStation Station(string? id = Id, string codec = "MP3", int hls = 0, int ok = 1, string? url = "http://radio.example/live")
        => new()
        {
            StationUuid = id,
            Name = "  Rock en español ",
            UrlResolved = url,
            Favicon = "https://radio.example/logo.png",
            Tags = "rock, Rock,80s,,clásicos,español,méxico,pop",
            Country = "Mexico",
            CountryCode = "mx",
            Codec = codec,
            Bitrate = 128,
            Hls = hls,
            LastCheckOk = ok
        };

    [Fact]
    public void Playable_CleansNameTagsCountryAndId()
    {
        var station = Assert.Single(LiveRadio.Playable([Station()]));

        Assert.Equal(Id.ToLowerInvariant(), station.Id);
        Assert.Equal("Rock en español", station.Name);
        Assert.Equal(["rock", "80s", "clásicos", "español", "méxico"], station.Tags);
        Assert.Equal("MX", station.CountryCode);
        Assert.Equal("https://radio.example/logo.png", station.ImageUrl);
    }

    [Fact]
    public void Playable_LeavesOutWhatSomeDeviceCannotPlay()
    {
        var stations = LiveRadio.Playable(
        [
            Station(codec: "FLAC"),
            Station(hls: 1),
            Station(ok: 0),
            Station(url: "rtsp://radio.example/live"),
            Station(id: "not-an-id"),
            Station(codec: "aac+"),
            Station()
        ]);

        var only = Assert.Single(stations);
        Assert.Equal("AAC+", only.Codec);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("192.168.15.10", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("172.20.1.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.100.1.1", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    public void IsPublic_RefusesTheHomeNetwork(string address, bool expected)
        => Assert.Equal(expected, LiveRadio.IsPublic(IPAddress.Parse(address)));
}
