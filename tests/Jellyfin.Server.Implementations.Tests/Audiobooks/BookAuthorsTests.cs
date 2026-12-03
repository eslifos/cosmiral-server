using Emby.Server.Implementations.Audiobooks;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Audiobooks;

public class BookAuthorsTests
{
    [Theory]
    [InlineData("Abbott, Jeff", "Jeff Abbott")]
    [InlineData("Abecassis, Eliette", "Eliette Abecassis")]
    [InlineData("García Márquez, Gabriel", "Gabriel García Márquez")]
    [InlineData("Tolkien, J. R. R.", "J. R. R. Tolkien")]
    [InlineData("Agatha Christie", "Agatha Christie")]
    [InlineData("King, Jr., Martin Luther", "King, Jr., Martin Luther")]
    [InlineData("Martin Luther King, Jr.", "Martin Luther King, Jr.")]
    [InlineData("Dan , Vincent, Nick y Wallis, James Abnet", "Dan , Vincent, Nick y Wallis, James Abnet")]
    [InlineData("Abbott,", "Abbott,")]
    public void Flip(string name, string expected)
    {
        Assert.Equal(expected, BookAuthors.Flip(name));
    }
}
