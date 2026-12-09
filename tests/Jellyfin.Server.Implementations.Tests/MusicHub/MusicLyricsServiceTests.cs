using Emby.Server.Implementations.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class MusicLyricsServiceTests
{
    [Theory]
    [InlineData("Canción Número 1", "cancionnumero1")]
    [InlineData("Bad\uD800 Song", "badsong")]
    [InlineData("\uDC00Solo", "solo")]
    [InlineData("Fin\uD83D", "fin")]
    [InlineData("Emoji 🎵 ok", "emojiok")]
    [InlineData("Raro￾ Título", "rarotitulo")]
    [InlineData("￿Otro﷐", "otro")]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void Comparable_IgnoresAccentsSymbolsAndBrokenSurrogates(string? input, string expected)
    {
        Assert.Equal(expected, MusicLyricsService.Comparable(input));
    }
}
