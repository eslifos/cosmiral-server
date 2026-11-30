using System;
using System.Linq;
using Emby.Server.Implementations.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public class LyricsSearchTests
{
    private static readonly Guid _veneno = Guid.NewGuid();
    private static readonly Guid _otra = Guid.NewGuid();
    private static readonly Guid _sueltas = Guid.NewGuid();

    private static readonly LyricsEntry[] _songs =
    [
        LyricsSearch.Entry(_sueltas, ["Ya no sé qué harás", "con tanto veneno, dime"])!,
        LyricsSearch.Entry(_veneno, ["Dime si me echas de meno' aún", "Dime si me echas de meno' aún", "¿Qué harás con to' este veneno? Na' bueno"])!,
        LyricsSearch.Entry(_otra, ["Can you let it go?"])!
    ];

    [Fact]
    public void Normalize_WithoutAccentsCapitalsOrSigns()
        => Assert.Equal("que haras con to este veneno na bueno", LyricsSearch.Normalize("¿Qué harás con to' este veneno? Na' bueno"));

    [Fact]
    public void Entry_KeepsEachLineOnce()
        => Assert.Equal("dime si me echas de meno aun\nque haras con to este veneno na bueno", _songs[1].Text);

    [Theory]
    [InlineData("que haras con to este veneno")]
    [InlineData("La canción que dice QUÉ HARÁS con to' este veneno")]
    [InlineData("the song that goes que haras con to")]
    public void Find_TheWordsTogetherFirst(string query)
    {
        var hits = LyricsSearch.Find(_songs, query, 10);

        Assert.Equal(_veneno, hits[0].Id);
        Assert.True(hits[0].Exact);
    }

    [Fact]
    public void Find_ThenTheSongsWithAllTheWords()
    {
        var hits = LyricsSearch.Find(_songs, "veneno haras", 10);

        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, h => h.Id.Equals(_sueltas));
        Assert.Contains(hits, h => h.Id.Equals(_veneno));
        Assert.All(hits, h => Assert.False(h.Exact));
    }

    [Fact]
    public void Find_APhraseGoesOnInTheNextLine()
        => Assert.Equal(_veneno, Assert.Single(LyricsSearch.Find(_songs, "meno aun que haras", 10)).Id);

    [Fact]
    public void Find_AWordAsItIsSung()
    {
        var hit = Assert.Single(LyricsSearch.Find(_songs, "dime si me echas de menos", 10));

        Assert.Equal(_veneno, hit.Id);
        Assert.False(hit.Exact);
    }

    [Fact]
    public void Find_AWordStillBeingTyped()
        => Assert.Equal(_veneno, Assert.Single(LyricsSearch.Find(_songs, "echas de men", 10)).Id);

    [Theory]
    [InlineData("la canción que dice")]
    [InlineData("La canción que dice ")]
    [InlineData("go")]
    [InlineData("  ¿? ")]
    public void Find_TooFewLettersFindsNothing(string query)
        => Assert.Empty(LyricsSearch.Find(_songs, query, 10));

    [Fact]
    public void LineOf_TheLineWithTheWords()
    {
        string[] lines = ["Dime si me echas de meno' aún", "¿Qué harás con to' este veneno? Na' bueno"];

        Assert.Equal("¿Qué harás con to' este veneno? Na' bueno", LyricsSearch.LineOf(lines, "que dice veneno na bueno"));
        Assert.Equal("Dime si me echas de meno' aún", LyricsSearch.LineOf(lines, "echas aun sueños"));
    }
}
