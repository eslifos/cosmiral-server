using System;
using MediaBrowser.Providers.Music;
using Xunit;

namespace Jellyfin.Providers.Tests.Music;

public class FeaturedArtistsTests
{
    // Titles from a real library
    [Theory]
    [InlineData("Starstrukk (feat. Katy Perry)", new[] { "Katy Perry" })]
    [InlineData("no body, no crime (feat. HAIM)", new[] { "HAIM" })]
    [InlineData("Heaven On Earth (Feat. Sherry St. Germain) [Blasterjaxx Remix]", new[] { "Sherry St. Germain" })]
    [InlineData("Forever (feat. Kim) [Radio Edit]", new[] { "Kim" })]
    [InlineData("Come Back Clean (Feat. Emily Haines & The Soft Skeleton) [Kaskade Dub Remix]", new[] { "Emily Haines & The Soft Skeleton" })]
    [InlineData("Bellaquita (Remix) [Feat. Natti Natasha, Farruko & Justin Quiles]", new[] { "Natti Natasha", "Farruko", "Justin Quiles" })]
    [InlineData("China (Feat. J Balvin & Ozuna)", new[] { "J Balvin", "Ozuna" })]
    [InlineData("Dumb Flex (Remix) [Feat. Ivorian Doll, A9dbo Fundz, Offica & Poundz]", new[] { "Ivorian Doll", "A9dbo Fundz", "Offica", "Poundz" })]
    [InlineData("Mi Héroe (con Alejandro Sanz)", new[] { "Alejandro Sanz" })]
    [InlineData("Just Slide - Feat. Jaden Smith", new[] { "Jaden Smith" })]
    [InlineData("Lose Yourself ft. Eminem", new[] { "Eminem" })]
    public void FromTitle_RealTitles(string title, string[] expected)
        => Assert.Equal(expected, FeaturedArtists.FromTitle(title));

    [Theory]
    [InlineData("Bailando con lobos")]
    [InlineData("Afterglow")]
    [InlineData("Feather")]
    [InlineData("Left Behind (Remix)")]
    [InlineData("")]
    [InlineData(null)]
    public void FromTitle_NoGuests(string? title)
        => Assert.Empty(FeaturedArtists.FromTitle(title));

    [Fact]
    public void FromTitle_ADuoOfTheLibrary_StaysTogether()
    {
        bool IsArtist(string name) => string.Equals(name, "Wisin & Yandel", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Wisin & Yandel"], FeaturedArtists.FromTitle("Algo Me Gusta De Ti (Feat. Wisin & Yandel)", IsArtist));
        Assert.Equal(["Mau", "Ricky"], FeaturedArtists.FromTitle("Desconocidos (Feat. Mau y Ricky)", IsArtist));
    }

    [Fact]
    public void AddFromTitle_OnlyTheMissingOnes_AtTheEnd()
    {
        string[] artists = ["Iggy Azalea", "Mo"];
        Assert.Same(artists, FeaturedArtists.AddFromTitle(artists, "Beg For It (Feat. Mo)"));
        Assert.Equal(["Dj Snake", "Mr Hudson"], FeaturedArtists.AddFromTitle(["Dj Snake"], "Here Comes The Night (Feat. Mr Hudson) [Shockone Remix]"));
    }

    [Fact]
    public void WithoutCredits_ThePerformersAfterTheComposer()
    {
        Assert.Equal(["Il Volo", "Plácido Domingo"], FeaturedArtists.WithoutCredits(["By Giuseppe Verdi - Il Volo & Plácido Domingo"]));
        Assert.Equal(["Il Volo", "Plácido Domingo", "Marcello Rota"], FeaturedArtists.WithoutCredits(["By Ernesto De Curtis - Il Volo, Plácido Domingo & Marcello Rota"]));
        Assert.Equal(["Il Volo", "Marcello Rota"], FeaturedArtists.WithoutCredits(["By Enrico Cannio - Il Volo & Marcello Rota", "Il Volo"]));
    }

    [Fact]
    public void WithoutCredits_OtherNamesStay()
    {
        string[] artists = ["By An Ion", "Bon Jovi - Live"];
        Assert.Same(artists, FeaturedArtists.WithoutCredits(artists));
    }
}
