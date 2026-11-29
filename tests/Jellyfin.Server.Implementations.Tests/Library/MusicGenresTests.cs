using System.Collections.Generic;
using Emby.Server.Implementations.Library.Genres;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Library;

public class MusicGenresTests
{
    private static readonly IReadOnlyDictionary<string, string> _spanish = GenreMapper.BuildLookup(
        new Dictionary<string, string>(MusicGenres.ByLanguage["es"]));

    private static readonly IReadOnlyDictionary<string, string> _none = new Dictionary<string, string>();

    // Genres as they are in a real library
    [Theory]
    [InlineData("Trance/Progressive Trance/Tech Trance", new[] { "Trance", "Progressive Trance", "Tech Trance" })]
    [InlineData("Dance; House; Edm; Tropical House", new[] { "Dance", "House", "EDM", "Tropical House" })]
    [InlineData("Alternative Rock; Chamber Pop; Pop Soul; Singer-Songwriter; Art Pop", new[] { "Rock alternativo", "Chamber Pop", "Pop Soul", "Cantautor", "Art Pop" })]
    [InlineData("Breakbeat/Rhythm & Blues/Soul", new[] { "Breakbeat", "R&B", "Soul" })]
    [InlineData("Hip-Hop/Rap", new[] { "Hip hop" })]
    [InlineData("R&B/Soul", new[] { "R&B" })]
    [InlineData("Singer/Songwriter", new[] { "Cantautor" })]
    [InlineData("Christmas Music", new[] { "Navideña" })]
    [InlineData("soft rock", new[] { "Soft rock" })]
    [InlineData("Alternativa Y Rock En Español", new[] { "Rock en español" })]
    [InlineData("Música Latina", new[] { "Música latina" })]
    [InlineData("K-Pop", new[] { "K-Pop" })]
    [InlineData("Pop", new[] { "Pop" })]
    public void Normalize_Spanish(string genre, string[] expected)
        => Assert.Equal(expected, MusicGenres.Normalize([genre], _spanish));

    [Fact]
    public void Normalize_SameGenreInSeveralSpellings_Once()
        => Assert.Equal(["Pop latino", "Música latina"], MusicGenres.Normalize(["Pop In Spanish", "Latin", "Pop En Español", "Latin Pop", "Música Latina"], _spanish));

    [Fact]
    public void Normalize_WithoutMap_SeparatesAndKeepsNames()
        => Assert.Equal(["Hip-Hop", "Rap", "Soul"], MusicGenres.Normalize(["Hip-Hop/Rap", "soul"], _none));

    [Theory]
    [InlineData("Dance; House", true)]
    [InlineData("Pop In Spanish", true)]
    [InlineData("soft rock", true)]
    [InlineData("Pop", false)]
    [InlineData("Hip hop", false)]
    public void Changes(string genre, bool expected)
        => Assert.Equal(expected, MusicGenres.Changes(genre, _spanish));
}
