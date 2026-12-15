using System;
using System.Text;
using Emby.Server.Implementations.CosmiralDj;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralDj;

public class CosmiralDjTests
{
    private static readonly DateTime _night = new(2026, 12, 14, 21, 30, 0, DateTimeKind.Local);

    private static readonly DjSong _eres = new("Eres", "Café Tacvba", "Cuatro caminos", 2003, "hace 8 meses que no la pones");

    [Theory]
    [InlineData("DJ: Buenas noches, Ana. Arrancamos con Café Tacvba, Eres.", "Buenas noches, Ana. Arrancamos con Café Tacvba, Eres.")]
    [InlineData("<think>\nhmm\n</think>\n\"¡Ahí va!\" **Queen**, Bohemian Rhapsody 🎸", "¡Ahí va! Queen, Bohemian Rhapsody")]
    [InlineData("Seguimos con Maná.\nFicha: Momento: entre canciones", "Seguimos con Maná.")]
    public void Clean_LeavesOnlyWhatIsReadAloud(string written, string expected)
        => Assert.Equal(expected, DjWriter.Clean(written));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Eres.")]
    [InlineData("Ficha: Título: Eres | Artista: Café Tacvba")]
    [InlineData("Momento: entre canciones | Sigue: Eres")]
    public void Clean_RejectsUnusableText(string? written)
        => Assert.Null(DjWriter.Clean(written));

    [Fact]
    public void Clean_CutsLongTextAtAWholeSentence()
    {
        var text = "Esta es una frase completa que se puede leer. " + new string('a', 300);
        Assert.Equal("Esta es una frase completa que se puede leer.", DjWriter.Clean(text));
    }

    [Fact]
    public void Facts_HaveOnlyRealData()
    {
        var intro = new DjMoment(true, "Ana", "Lo de siempre", "faithful", null, [_eres, new DjSong("Chilanga banda", "Café Tacvba", null, null, null)], _night);
        Assert.Equal(
            "Momento: inicio de la radio Lo de siempre | Hora: noche | Oyente: Ana | Estilo: lo que más le gusta al oyente | Sigue: Eres, de Café Tacvba, 2003 (hace 8 meses que no la pones) | Después: Chilanga banda, de Café Tacvba",
            DjWriter.Facts(intro));

        var between = new DjMoment(false, "Ana", null, null, new DjSong("Ojalá", "Silvio Rodríguez", null, null, null), [_eres], _night);
        Assert.Equal(
            "Momento: entre canciones | Acaba de sonar: Ojalá, de Silvio Rodríguez | Sigue: Eres, de Café Tacvba, 2003 (hace 8 meses que no la pones)",
            DjWriter.Facts(between));
    }

    [Fact]
    public void Fixed_NamesTheSongThatComes()
    {
        var random = new Random(1);
        var intro = DjWriter.Fixed(new DjMoment(true, "Ana", "Radio de Café Tacvba", null, null, [_eres], _night), random);
        Assert.Equal("Buenas noches, Ana. Soy tu DJ de Cosmiral y esto es Radio de Café Tacvba. Arrancamos con Café Tacvba, Eres.", intro);

        var withReason = DjWriter.Fixed(new DjMoment(false, "Ana", null, null, null, [_eres], _night), random);
        Assert.Equal("Hace 8 meses que no la pones: Café Tacvba, Eres.", withReason);

        var plain = DjWriter.Fixed(new DjMoment(false, "Ana", null, null, null, [_eres with { Reason = null }], _night), random);
        Assert.Contains("Café Tacvba, Eres", plain, StringComparison.Ordinal);

        Assert.Equal("Seguimos con más música.", DjWriter.Fixed(new DjMoment(false, "Ana", null, null, null, [], _night), random));

        // Without the artist: the title alone, never a made-up artist
        var noArtist = DjWriter.Fixed(new DjMoment(true, "Ana", null, null, null, [new DjSong("Pista 4", null, null, null, null)], _night), random);
        Assert.Equal("Buenas noches, Ana. Soy tu DJ de Cosmiral y esto es tu radio. Arrancamos con Pista 4.", noArtist);
        Assert.Equal("Momento: entre canciones | Sigue: Pista 4", DjWriter.Facts(new DjMoment(false, "Ana", null, null, null, [new DjSong("Pista 4", null, null, null, null)], _night)));
    }

    [Fact]
    public void ReasonFor_ComesFromWhatWasPlayed()
    {
        var now = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
        var longAgo = now.AddYears(-3);
        Assert.Equal("hace 8 meses que no la pones", CosmiralDjService.ReasonFor(5, now.AddDays(-245), false, longAgo, now));
        Assert.Equal("hace más de un año que no la pones", CosmiralDjService.ReasonFor(5, now.AddDays(-400), true, longAgo, now));
        Assert.Equal("es de tus favoritas", CosmiralDjService.ReasonFor(1, now.AddDays(-2), true, longAgo, now));
        Assert.Equal("de las que más escuchas", CosmiralDjService.ReasonFor(12, now.AddDays(-2), false, longAgo, now));
        Assert.Equal("nueva en tu biblioteca", CosmiralDjService.ReasonFor(0, null, false, now.AddDays(-5), now));
        Assert.Equal("todavía no la escuchas", CosmiralDjService.ReasonFor(0, null, false, longAgo, now));
        Assert.Null(CosmiralDjService.ReasonFor(2, now.AddDays(-2), false, longAgo, now));
    }

    [Fact]
    public void Silence_IsAValidWav()
    {
        var wav = DjVoice.Silence();
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.Equal(wav.Length - 44, BitConverter.ToInt32(wav, 40));
    }

    [Fact]
    public void TooSlow_LeavesTheFirstTalkToPiperUnlessTheNaturalVoiceIsKnownToBeFast()
    {
        // Unknown speed: tried between songs, not for the first talk (a request given up on keeps it busy)
        Assert.False(DjVoice.TooSlow(null, 120, TimeSpan.FromSeconds(120)));
        Assert.True(DjVoice.TooSlow(null, 120, TimeSpan.FromSeconds(8)));
        // A CPU: 56 s for 110 characters, about 0.5 s each; 120 characters would take 60 s
        Assert.True(DjVoice.TooSlow(0.5, 120, TimeSpan.FromSeconds(8)));
        Assert.False(DjVoice.TooSlow(0.5, 120, TimeSpan.FromSeconds(120)));
        // A GPU: fast enough for the first talk
        Assert.False(DjVoice.TooSlow(0.02, 120, TimeSpan.FromSeconds(8)));
    }
}
