using Emby.Server.Implementations.Audiobooks;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Audiobooks;

public class AudiobookGenresTests
{
    [Theory]
    // Audible, in English: one Spanish genre for the same kind of book
    [InlineData(new[] { "Mystery, Thriller & Suspense", "Thriller & Suspense", "Domestic Thrillers" }, new[] { "Misterio y suspenso" })]
    [InlineData(new[] { "Crime Fiction" }, new[] { "Misterio y suspenso" })]
    [InlineData(new[] { "Business & Careers", "Personal Finance" }, new[] { "Negocios y emprendimiento", "Economía y finanzas" })]
    [InlineData(new[] { "Biographies & Memoirs", "Entertainment & Celebrities" }, new[] { "Biografías y memorias" })]
    // The whole category and its child: the child
    [InlineData(new[] { "Science Fiction & Fantasy", "Fantasy", "Epic" }, new[] { "Fantasía" })]
    // A kind of fiction says more than "fiction"
    [InlineData(new[] { "Literature & Fiction", "Historical Fiction" }, new[] { "Ficción histórica" })]
    [InlineData(new[] { "Literature & Fiction" }, new[] { "Literatura y ficción" })]
    // Joined by the files' tags and by the stores in Spanish
    [InlineData(new[] { "Suspense; Narrativa literaria" }, new[] { "Misterio y suspenso" })]
    [InlineData(new[] { "Literatura de género; Narrativa literaria; Romántica" }, new[] { "Romance" })]
    [InlineData(new[] { "Audiolibros Infantiles, Ciencia Ficción Y Fantasía" }, new[] { "Infantil y juvenil", "Ciencia ficción y fantasía" })]
    [InlineData(new[] { "Ciencia Ficción Y Fantasía, Ciencia Ficción" }, new[] { "Ciencia ficción" })]
    [InlineData(new[] { "Religión y espiritualidad, Espiritualidad" }, new[] { "Espiritualidad" })]
    [InlineData(new[] { "Juvenile Fiction/Juvenile Literature" }, new[] { "Infantil y juvenil" })]
    [InlineData(new[] { "Policíaca, negra y suspense" }, new[] { "Misterio y suspenso" })]
    // Words that say nothing in a library of audiobooks
    [InlineData(new[] { "Audiobook", "Other", "Audiolibro" }, new string[0])]
    [InlineData(new[] { "Audiobook", "Terror" }, new[] { "Terror y paranormal" })]
    // A name that is not on the list stays as it is
    [InlineData(new[] { "Cocina mexicana" }, new[] { "Cocina mexicana" })]
    // Books to read: the tags of EPUB files (with or without accents) and Google Books categories
    [InlineData(new[] { "Intriga", "Policiaco" }, new[] { "Misterio y suspenso" })]
    [InlineData(new[] { "Policíaco", "policiaco", "Policiaca" }, new[] { "Misterio y suspenso" })]
    [InlineData(new[] { "General Interest" }, new string[0])]
    [InlineData(new[] { "teatro" }, new[] { "Teatro" })]
    [InlineData(new[] { "Fiction / Mystery & Detective / General" }, new[] { "Misterio y suspenso" })]
    [InlineData(new[] { "Ciencia ficción", "Cuentos" }, new[] { "Ciencia ficción", "Cuentos y relatos" })]
    [InlineData(new[] { "biografia" }, new[] { "Biografías y memorias" })]
    public void Normalize_Spanish(string[] genres, string[] expected)
    {
        Assert.Equal(expected, AudiobookGenres.Normalize(genres, "es"));
    }

    [Fact]
    public void Normalize_KeepsAFewGenres()
    {
        var genres = AudiobookGenres.Normalize(["History", "Philosophy", "Science", "Psychology", "Economics", "Music"], "es");
        Assert.Equal(["Historia", "Filosofía", "Ciencia y tecnología", "Psicología"], genres);
    }

    [Fact]
    public void Normalize_OtherLanguages_OnlySeparated()
    {
        // An English library keeps the store's names: only separated and without "Audiobook"
        Assert.Equal(["Mystery, Thriller & Suspense", "Suspense", "Crime"], AudiobookGenres.Normalize(["Audiobook", "Mystery, Thriller & Suspense", "Suspense; Crime"], "en"));
    }

    [Fact]
    public void Normalize_Empty()
    {
        Assert.Empty(AudiobookGenres.Normalize(null, "es"));
        Assert.Empty(AudiobookGenres.Normalize([], "es"));
    }
}
