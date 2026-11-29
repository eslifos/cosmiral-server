using System;
using System.Collections.Generic;
using MediaBrowser.Model.Entities;
using MediaBrowser.Providers.Music;
using Xunit;

namespace Jellyfin.Providers.Tests.Music;

public class ReleaseTypeClassifierTests
{
    private static readonly string[] _artist = ["Some Artist"];

    // Names from a real library, with how many of their songs it has
    [Theory]
    [InlineData("Motor Sport - Single", 1, ReleaseType.Single)]
    [InlineData("Violet Stars Happy Hunting! - Single", 6, ReleaseType.Single)]
    [InlineData("Fancy (Feat. Charli Xcx) [Deluxe Single]", 2, ReleaseType.Single)]
    [InlineData("I Like That (Fabich Remix) - Single", 1, ReleaseType.Single)]
    [InlineData("Attention (Hugel Remix)", 1, ReleaseType.Single)]
    [InlineData("Live Your Life", 1, ReleaseType.Single)]
    [InlineData("Best Friend Breakup", 1, ReleaseType.Single)]
    [InlineData("Alive", 1, ReleaseType.Single)]
    [InlineData("Back To You (Deluxe Pack) - Ep", 1, ReleaseType.EP)]
    [InlineData("002_Pain Ep", 4, ReleaseType.EP)]
    [InlineData("Manic: …or Are You Normal - Ep", 5, ReleaseType.EP)]
    [InlineData("Change - Ep (Essential 5)", 5, ReleaseType.EP)]
    [InlineData("Live Acoustic - Ep", 4, ReleaseType.EP)]
    [InlineData("Hardwell & Friends, Vol. 03 (Extended Mixes) Ep", 5, ReleaseType.EP)]
    [InlineData("Show Must Go On (Live)", 4, ReleaseType.Live)]
    [InlineData("Shakira Oral Fixation Tour (Live) - Ep", 6, ReleaseType.Live)]
    [InlineData("Love Game / Poker Face (Medley - Live At Mmva 09)", 1, ReleaseType.Live)]
    [InlineData("Itunes Live From Soho", 8, ReleaseType.Live)]
    [InlineData("Ribbed - Live In A Dive", 14, ReleaseType.Live)]
    [InlineData("Meet You There Tour Live", 20, ReleaseType.Live)]
    [InlineData("Margem, Finda A Viagem (Ao Vivo)", 18, ReleaseType.Live)]
    [InlineData("Déjà Vu (En Vivo)", 16, ReleaseType.Live)]
    [InlineData("Terra Do Nunca (Ep) [Ao Vivo]", 5, ReleaseType.Live)]
    [InlineData("House Work (Feat. Mike Dunn & Mnek) [Remixes]", 7, ReleaseType.Remix)]
    [InlineData("Ruleta (feat. Erik) [The Official Remixes]", 14, ReleaseType.Remix)]
    [InlineData("Animal (Remixes) - Ep", 5, ReleaseType.Remix)]
    [InlineData("Fiesta (The Remixes) Ep", 5, ReleaseType.Remix)]
    [InlineData("Kylie Minogue: Greatest Hits", 22, ReleaseType.Compilation)]
    [InlineData("Bustin' Out: The Best Of Rick James", 27, ReleaseType.Compilation)]
    [InlineData("We Can't Stop - The Very Best Of Miley Cyrus", 18, ReleaseType.Compilation)]
    [InlineData("BTS, THE BEST", 22, ReleaseType.Compilation)]
    [InlineData("Just The Hits", 16, ReleaseType.Compilation)]
    [InlineData("Keeps Gettin' Better - A Decade Of Hits", 17, ReleaseType.Compilation)]
    [InlineData("The Essential Whitney Houston", 35, ReleaseType.Compilation)]
    [InlineData("The Ultimate Collection", 18, ReleaseType.Compilation)]
    [InlineData("Grandes Éxitos", 14, ReleaseType.Compilation)]
    [InlineData("The Never Story", 11, ReleaseType.Album)]
    [InlineData("Delirium (Deluxe)", 22, ReleaseType.Album)]
    [InlineData("LIVESOS (Bonus Track Version)", 16, ReleaseType.Album)]
    [InlineData("Beetlejuice (Original Motion Picture Soundtrack)", 20, ReleaseType.Album)]
    [InlineData("Deep", 9, ReleaseType.Album)]
    public void Classify_RealNames(string name, int songs, ReleaseType expected)
        => Assert.Equal(expected, ReleaseTypeClassifier.Classify(name, _artist, songs, ReleaseTypeTags.None));

    [Theory]
    [InlineData(1, ReleaseType.Single)]
    [InlineData(3, ReleaseType.Single)]
    [InlineData(4, ReleaseType.EP)]
    [InlineData(6, ReleaseType.EP)]
    [InlineData(7, ReleaseType.Album)]
    public void Classify_NameSaysNothing_ByNumberOfSongs(int songs, ReleaseType expected)
        => Assert.Equal(expected, ReleaseTypeClassifier.Classify("Blood Of My Blood", _artist, songs, ReleaseTypeTags.None));

    [Fact]
    public void Classify_OneSongOfAWholeAlbum_IsTheAlbum()
    {
        // The folder has only song 9 of 12: the tags know the release has 12
        var tags = new ReleaseTypeTags(null, false, 12);
        Assert.Equal(ReleaseType.Album, ReleaseTypeClassifier.Classify("The Never Story", _artist, 1, tags));
    }

    [Theory]
    [InlineData("album", ReleaseType.Album)]
    [InlineData("Single", ReleaseType.Single)]
    [InlineData("ep", ReleaseType.EP)]
    [InlineData("album; live", ReleaseType.Live)]
    [InlineData("album/compilation", ReleaseType.Compilation)]
    [InlineData("ep; remix", ReleaseType.Remix)]
    [InlineData("single; remix", ReleaseType.Single)]
    [InlineData("album;soundtrack", ReleaseType.Album)]
    public void Classify_TagWins(string tag, ReleaseType expected)
    {
        // A name and a number of songs that would say otherwise
        var tags = new ReleaseTypeTags(tag, false, null);
        Assert.Equal(expected, ReleaseTypeClassifier.Classify("Greatest Hits - Single", _artist, 2, tags));
    }

    [Theory]
    [InlineData("Todo Lo Que Soy En Vivo", ReleaseType.Live)]
    [InlineData("The Very Best Of Shawn Colvin", ReleaseType.Compilation)]
    [InlineData("Awake (Remixes)", ReleaseType.Remix)]
    [InlineData("Motor Sport - Single", ReleaseType.Album)]
    [InlineData("Vértigo", ReleaseType.Album)]
    public void Classify_TagSaysOnlyAlbum_TheNameStillTellsLiveCompilationOrRemixes(string name, ReleaseType expected)
    {
        // MusicBrainz tags without the secondary type: "Album" and nothing else
        var tags = new ReleaseTypeTags("Album", false, 15);
        Assert.Equal(expected, ReleaseTypeClassifier.Classify(name, _artist, 15, tags));
    }

    [Theory]
    [InlineData("Number Ones", 18, ReleaseType.Compilation)]
    [InlineData("Dance With Me - Single", 1, ReleaseType.Single)]
    [InlineData("Beg For It (Feat. Mo)", 1, ReleaseType.Single)]
    [InlineData("Unplugged", 14, ReleaseType.Live)]
    public void Classify_CopyrightSaysCompilation_UnlessTheNameSaysWhatItIs(string name, int songs, ReleaseType expected)
    {
        var tags = new ReleaseTypeTags(null, false, songs, CopyrightSaysCompilation: true);
        Assert.Equal(expected, ReleaseTypeClassifier.Classify(name, _artist, songs, tags));
    }

    [Theory]
    [InlineData("Complete Clapton", 37, ReleaseType.Compilation)]
    [InlineData("The Complete Recordings", 40, ReleaseType.Compilation)]
    [InlineData("Concierto Virtual En Tiempos De Covid-19 Desde El Coliseo De Puerto Rico", 17, ReleaseType.Live)]
    [InlineData("The Concert In Central Park", 21, ReleaseType.Live)]
    [InlineData("Concierto De Aranjuez", 9, ReleaseType.Album)]
    [InlineData("Completely", 12, ReleaseType.Album)]
    public void Classify_MoreRealNames(string name, int songs, ReleaseType expected)
        => Assert.Equal(expected, ReleaseTypeClassifier.Classify(name, _artist, songs, ReleaseTypeTags.None));

    [Theory]
    [InlineData("This Compilation ℗ 2007 Polydor Ltd. (UK)", true)]
    [InlineData("℗ Esta compilación 2015 Sony Music", true)]
    [InlineData("℗ 2017 Dreamville/Interscope", false)]
    [InlineData(null, false)]
    public void FromFields_ReadsTheCompilationOfTheCopyright(string? copyright, bool expected)
        => Assert.Equal(expected, ReleaseTypeTagReader.FromFields(new Dictionary<string, string>(), null, copyright).CopyrightSaysCompilation);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("something else")]
    public void FromTag_EmptyOrUnknown_IsNull(string tag)
        => Assert.Null(ReleaseTypeClassifier.FromTag(tag));

    [Theory]
    [InlineData("Various Artists")]
    [InlineData("Varios Artistas")]
    public void Classify_VariousArtists_IsACompilation(string albumArtist)
        => Assert.Equal(ReleaseType.Compilation, ReleaseTypeClassifier.Classify("September 2021", [albumArtist], 37, ReleaseTypeTags.None));

    [Fact]
    public void Classify_MarkedAsCompilationWithoutArtist_IsACompilation()
        => Assert.Equal(ReleaseType.Compilation, ReleaseTypeClassifier.Classify("Now 80", [], 40, new ReleaseTypeTags(null, true, null)));

    [Theory]
    [InlineData("California (Deluxe Edition)", 16, 16, ReleaseType.Album)]
    [InlineData("Beg For It (Feat. Mo)", 1, 1, ReleaseType.Single)]
    [InlineData("Brand New Moves Ep", 5, 5, ReleaseType.EP)]
    public void Classify_MarkedAsCompilationWithItsArtist_IsWhatItIs(string name, int songs, int trackTotal, ReleaseType expected)
    {
        // Real files of a library where the tagger marked everything as part of a compilation
        var tags = new ReleaseTypeTags(null, true, trackTotal);
        Assert.Equal(expected, ReleaseTypeClassifier.Classify(name, _artist, songs, tags));
    }

    [Fact]
    public void Classify_NoName_ByNumberOfSongs()
        => Assert.Equal(ReleaseType.Single, ReleaseTypeClassifier.Classify(null, Array.Empty<string>(), 1, ReleaseTypeTags.None));

    [Fact]
    public void FromFields_ReadsTheKeysAsTheTaggersWriteThem()
    {
        var mp4 = ReleaseTypeTagReader.FromFields(
            new Dictionary<string, string>
            {
                ["----:com.apple.iTunes:MusicBrainz Album Type"] = " album; live ",
                ["cpil"] = "1"
            },
            12);
        Assert.Equal(new ReleaseTypeTags("album; live", true, 12), mp4);

        var vorbis = ReleaseTypeTagReader.FromFields(new Dictionary<string, string> { ["RELEASETYPE"] = "ep", ["COMPILATION"] = "0" }, 0);
        Assert.Equal(new ReleaseTypeTags("ep", false, null), vorbis);

        var mka = ReleaseTypeTagReader.FromFields(new Dictionary<string, string> { ["track.releasetype"] = "single" }, null);
        Assert.Equal("single", mka.ReleaseTypeTag);

        Assert.Equal(ReleaseTypeTags.None, ReleaseTypeTagReader.FromFields(new Dictionary<string, string> { ["TITLE"] = "x" }, null));
    }
}
