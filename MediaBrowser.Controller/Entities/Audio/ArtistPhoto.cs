using System;
using System.IO;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Controller.Entities.Audio;

/// <summary>
/// An artist without a photo shows a collage of the covers of its albums. The collage is a PNG the server makes in
/// the metadata folder of the artist; photos (Deezer, TheAudioDB, the folder of the artist) are something else, and
/// the searches for a photo keep looking while the artist only has its collage.
/// </summary>
public static class ArtistPhoto
{
    /// <summary>
    /// Whether the artist has a real photo, not only the collage of its covers.
    /// </summary>
    /// <param name="artist">The artist.</param>
    /// <returns>True when it has a photo.</returns>
    public static bool HasPhoto(BaseItem artist)
        => artist.GetImageInfo(ImageType.Primary, 0) is { } image && !IsBlank(image.BlurHash) && !IsCollage(artist, image);

    /// <summary>
    /// Whether an image of an artist is the collage the server made.
    /// </summary>
    /// <param name="artist">The artist.</param>
    /// <param name="image">The image.</param>
    /// <returns>True for the collage.</returns>
    public static bool IsCollage(BaseItem artist, ItemImageInfo image)
        => IsCollage(artist.GetInternalMetadataPath(), image);

    /// <summary>
    /// Whether an image is the collage the server made: a PNG in the metadata folder of the artist.
    /// </summary>
    /// <param name="metadataPath">The metadata folder of the artist.</param>
    /// <param name="image">The image.</param>
    /// <returns>True for the collage.</returns>
    public static bool IsCollage(string? metadataPath, ItemImageInfo image)
        => image.IsLocalFile
            && !string.IsNullOrEmpty(image.Path)
            && !string.IsNullOrEmpty(metadataPath)
            && string.Equals(Path.GetExtension(image.Path), ".png", StringComparison.OrdinalIgnoreCase)
            && image.Path.StartsWith(metadataPath.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether an image is a blank picture: the figure in gray some catalogs (Deezer) give for an artist without a
    /// photo. Its BlurHash says it: a light gray without color and almost nothing on it.
    /// </summary>
    /// <param name="blurHash">The BlurHash of the image.</param>
    /// <returns>True for a blank picture.</returns>
    public static bool IsBlank(string? blurHash)
    {
        if (blurHash is null || blurHash.Length < 6)
        {
            return false;
        }

        var maximum = (Base83(blurHash.AsSpan(1, 1)) + 1) / 166.0;
        var average = Base83(blurHash.AsSpan(2, 4));
        if (maximum < 0 || average < 0)
        {
            return false;
        }

        int red = (average >> 16) & 255, green = (average >> 8) & 255, blue = average & 255;
        var lowest = Math.Min(red, Math.Min(green, blue));
        var highest = Math.Max(red, Math.Max(green, blue));
        return maximum <= 0.13 && lowest >= 190 && highest - lowest <= 12;
    }

    private static int Base83(ReadOnlySpan<char> text)
    {
        const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz#$%*+,-.:;=?@[]^_{|}~";
        var value = 0;
        foreach (var c in text)
        {
            var digit = Digits.IndexOf(c, StringComparison.Ordinal);
            if (digit < 0)
            {
                return -1;
            }

            value = (value * 83) + digit;
        }

        return value;
    }
}
