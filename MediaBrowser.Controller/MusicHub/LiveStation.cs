using System.Collections.Generic;

namespace MediaBrowser.Controller.MusicHub;

/// <summary>
/// A radio station that broadcasts on the internet, from the directory of radio-browser.info.
/// </summary>
/// <param name="Id">Its id in the directory.</param>
/// <param name="Name">Its name.</param>
/// <param name="Country">Its country.</param>
/// <param name="CountryCode">The two letters of its country.</param>
/// <param name="Tags">Its genres and topics, the first ones.</param>
/// <param name="Codec">How its sound is encoded (MP3, AAC).</param>
/// <param name="Bitrate">Its quality in kbps (0 when unknown).</param>
/// <param name="StreamUrl">The address of its sound; only the server opens it.</param>
/// <param name="ImageUrl">The address of its logo; only the server opens it.</param>
public sealed record LiveStation(
    string Id,
    string Name,
    string? Country,
    string? CountryCode,
    IReadOnlyList<string> Tags,
    string? Codec,
    int Bitrate,
    string StreamUrl,
    string? ImageUrl);
