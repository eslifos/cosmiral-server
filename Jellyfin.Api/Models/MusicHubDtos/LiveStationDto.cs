using System.Collections.Generic;

namespace Jellyfin.Api.Models.MusicHubDtos;

/// <summary>
/// A radio station on the internet, as the devices see it (they play it through the server).
/// </summary>
/// <param name="Id">Its id in the directory of radio-browser.info.</param>
/// <param name="Name">Its name.</param>
/// <param name="Country">Its country.</param>
/// <param name="CountryCode">The two letters of its country.</param>
/// <param name="Tags">Its genres and topics.</param>
/// <param name="Codec">How its sound is encoded.</param>
/// <param name="Bitrate">Its quality in kbps (0 when unknown).</param>
/// <param name="HasImage">Whether it has a logo.</param>
/// <param name="IsFavorite">Whether it is a favorite of the user.</param>
public sealed record LiveStationDto(
    string Id,
    string Name,
    string? Country,
    string? CountryCode,
    IReadOnlyList<string> Tags,
    string? Codec,
    int Bitrate,
    bool HasImage,
    bool IsFavorite);
