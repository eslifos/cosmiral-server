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
        => artist.GetImageInfo(ImageType.Primary, 0) is { } image && !IsCollage(artist, image);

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
}
