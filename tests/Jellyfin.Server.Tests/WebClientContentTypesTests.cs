using Xunit;

namespace Jellyfin.Server.Tests
{
    public class WebClientContentTypesTests
    {
        [Theory]
        [InlineData("main.jellyfin.css", "text/css; charset=utf-8")]
        [InlineData("main.jellyfin.bundle.js", "text/javascript; charset=utf-8")]
        [InlineData("index.html", "text/html; charset=utf-8")]
        [InlineData("config.json", "application/json; charset=utf-8")]
        [InlineData("subtitles-octopus-worker.data", "application/octet-stream")]
        [InlineData("subtitles-octopus-worker.mem", "application/octet-stream")]
        [InlineData("MaterialIcons-Regular.woff2", "font/woff2")]
        public void CreateProvider_TextFilesCarryUtf8(string fileName, string expected)
        {
            var provider = WebClientContentTypes.CreateProvider();

            Assert.True(provider.TryGetContentType(fileName, out var contentType));
            Assert.Equal(expected, contentType);
        }
    }
}
