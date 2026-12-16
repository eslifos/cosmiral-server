using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Server.Implementations.CosmiralAssistant;
using MediaBrowser.Model.CosmiralAssistant;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralAssistant;

public class CosmiralAssistantTests
{
    private static CosmiralAssistantMessage User(string text) => new() { Role = "user", Text = text };

    private static CosmiralAssistantMessage Bot(string text) => new() { Role = "assistant", Text = text };

    private static CatalogEntry Entry(string name, string kind = "Movie", string[]? genres = null, float? rating = null, int? year = null, string overview = "", int? minutes = null)
    {
        var entry = new CatalogEntry { Id = Guid.NewGuid(), Name = name, Kind = kind, Genres = genres ?? [], Rating = rating, Year = year, Overview = overview, Minutes = minutes };
        entry.Prepare();
        return entry;
    }

    private static List<string> Names(IEnumerable<CatalogEntry> entries) => entries.Select(e => e.Name).ToList();

    [Fact]
    public void Turns_StartWithTheUser_AndEndWithTheQuestion()
    {
        var turns = CosmiralAssistantService.Turns([Bot("¡Hola! ¿Qué se te antoja?"), User("algo de risa"), Bot("Te sugiero…"), User("más corto")]);

        Assert.Equal(3, turns.Count);
        Assert.True(turns[0].FromUser);
        Assert.Equal("algo de risa", turns[0].Text);
        Assert.True(turns[^1].FromUser);
    }

    [Fact]
    public void Turns_JoinRepeatedSides_AndDropEmptyOnes()
    {
        var turns = CosmiralAssistantService.Turns([User("hola"), User("  "), User("quiero anime"), Bot("Va")]);

        // The answer at the end has no question after it: it is dropped
        var only = Assert.Single(turns);
        Assert.Equal("hola\n\nquiero anime", only.Text);
    }

    [Fact]
    public void Turns_CutVeryLongMessages()
    {
        var turns = CosmiralAssistantService.Turns([User(new string('a', 5000))]);

        Assert.Equal(2000, Assert.Single(turns).Text.Length);
    }

    [Fact]
    public void Fold_IgnoresCaseAndAccents()
        => Assert.Equal("animacion ciencia ficcion", AssistantCatalog.Fold("Animación Ciencia FICCIÓN"));

    [Fact]
    public void Search_TitleWeighsMoreThanTheSynopsis()
    {
        var entries = new[]
        {
            Entry("Una casa en el lago", overview: "Una historia de espacio y estrellas."),
            Entry("Espacio profundo"),
            Entry("Otra cosa")
        };

        var found = Names(AssistantSession.Filter(entries, new AssistantSession.SearchFilter { Words = ["espacio"] }));

        Assert.Equal(["Espacio profundo", "Una casa en el lago"], found);
    }

    [Fact]
    public void Search_EveryWordMustAppear()
    {
        var entries = new[] { Entry("Noche de terror", genres: ["Comedia"]), Entry("Terror en la noche", genres: ["Terror"]) };

        var found = Names(AssistantSession.Filter(entries, new AssistantSession.SearchFilter { Words = ["terror", "comedia"] }));

        Assert.Equal(["Noche de terror"], found);
    }

    [Fact]
    public void Browse_FiltersAndSortsByRating()
    {
        var entries = new[]
        {
            Entry("Larga", genres: ["Drama"], rating: 9, minutes: 190),
            Entry("Buena", genres: ["Drama"], rating: 8.5f, minutes: 100),
            Entry("Mejor", genres: ["Drama", "Animación"], rating: 8.8f, minutes: 95),
            Entry("Serie", kind: "Series", genres: ["Drama"], rating: 9.5f),
            Entry("Risa", genres: ["Comedia"], rating: 7, minutes: 90)
        };

        var found = Names(AssistantSession.Filter(entries, new AssistantSession.SearchFilter
        {
            Types = new HashSet<string>(["Movie"], StringComparer.OrdinalIgnoreCase),
            Genres = ["drama"],
            ExcludeGenres = ["animacion"],
            MaxMinutes = 120
        }));

        Assert.Equal(["Buena"], found);
    }

    [Fact]
    public void Browse_YearRange()
    {
        var entries = new[] { Entry("Vieja", year: 1985), Entry("Noventera", year: 1994), Entry("Nueva", year: 2024) };

        var found = Names(AssistantSession.Filter(entries, new AssistantSession.SearchFilter { YearFrom = 1990, YearTo = 1999 }));

        Assert.Equal(["Noventera"], found);
    }

    [Fact]
    public void Tools_HaveValidSchemas()
    {
        foreach (var tool in AssistantSession.Tools)
        {
            Assert.Equal(System.Text.Json.JsonValueKind.Object, tool.Schema.ValueKind);
            Assert.All(tool.Required, r => Assert.True(tool.Properties.ContainsKey(r), $"{tool.Name}.{r}"));
        }

        Assert.Contains(AssistantSession.Tools, t => t.Name == "show_recommendations");
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.ServiceUnavailable, "Busy")]
    [InlineData(System.Net.HttpStatusCode.TooManyRequests, "Limit")]
    [InlineData(System.Net.HttpStatusCode.Forbidden, "Key")]
    [InlineData(System.Net.HttpStatusCode.NotFound, "Model")]
    [InlineData(System.Net.HttpStatusCode.InternalServerError, "Provider")]
    public void GeminiErrorCode_TellsOverloadApartFromSettings(System.Net.HttpStatusCode status, string expected)
        => Assert.Equal(expected, GeminiAssistantProvider.ErrorCode(status));
}
