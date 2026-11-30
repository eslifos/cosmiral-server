using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using MediaBrowser.Controller.MusicHub;

namespace Emby.Server.Implementations.MusicHub;

/// <summary>
/// A station as the directory of radio-browser.info writes it.
/// </summary>
public sealed class RadioBrowserStation
{
    /// <summary>Gets or sets the id.</summary>
    [JsonPropertyName("stationuuid")]
    public string? StationUuid { get; set; }

    /// <summary>Gets or sets the name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the address of the sound, after its redirections and playlists.</summary>
    [JsonPropertyName("url_resolved")]
    public string? UrlResolved { get; set; }

    /// <summary>Gets or sets the address of the logo.</summary>
    [JsonPropertyName("favicon")]
    public string? Favicon { get; set; }

    /// <summary>Gets or sets the genres and topics, separated by commas.</summary>
    [JsonPropertyName("tags")]
    public string? Tags { get; set; }

    /// <summary>Gets or sets the country.</summary>
    [JsonPropertyName("country")]
    public string? Country { get; set; }

    /// <summary>Gets or sets the two letters of the country.</summary>
    [JsonPropertyName("countrycode")]
    public string? CountryCode { get; set; }

    /// <summary>Gets or sets the encoding of the sound.</summary>
    [JsonPropertyName("codec")]
    public string? Codec { get; set; }

    /// <summary>Gets or sets the quality in kbps.</summary>
    [JsonPropertyName("bitrate")]
    public int Bitrate { get; set; }

    /// <summary>Gets or sets 1 when the sound comes in HLS pieces.</summary>
    [JsonPropertyName("hls")]
    public int Hls { get; set; }

    /// <summary>Gets or sets 1 when the last check of the directory found it working.</summary>
    [JsonPropertyName("lastcheckok")]
    public int LastCheckOk { get; set; }
}

/// <summary>
/// What the live radio decides without the network: which stations of the directory every device can play, and which
/// addresses the server may open.
/// </summary>
public static class LiveRadio
{
    private const int MaxTags = 5;

    // A continuous sound that every browser, the TV and the iPhone play; HLS would need its pieces rewritten
    private static readonly HashSet<string> _playableCodecs = new(StringComparer.OrdinalIgnoreCase) { "MP3", "AAC", "AAC+" };

    /// <summary>
    /// Keeps the stations that work and every device can play, once each, in the order of the directory.
    /// </summary>
    /// <param name="stations">The stations of the directory.</param>
    /// <returns>The stations.</returns>
    public static IReadOnlyList<LiveStation> Playable(IEnumerable<RadioBrowserStation> stations)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LiveStation>();
        foreach (var s in stations)
        {
            var name = s.Name?.Trim();
            if (s.LastCheckOk != 1 || s.Hls == 1 || string.IsNullOrEmpty(name) || !IsId(s.StationUuid)
                || !_playableCodecs.Contains(s.Codec ?? string.Empty) || !IsWebAddress(s.UrlResolved) || !seen.Add(s.StationUuid!))
            {
                continue;
            }

            var tags = (s.Tags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxTags)
                .ToList();
            var country = string.IsNullOrWhiteSpace(s.Country) ? null : s.Country.Trim();
            var code = s.CountryCode?.Trim() is { Length: 2 } c ? c.ToUpperInvariant() : null;
            result.Add(new LiveStation(
                s.StationUuid!.ToLowerInvariant(),
                name,
                country,
                code,
                tags,
                s.Codec!.ToUpperInvariant(),
                Math.Max(0, s.Bitrate),
                s.UrlResolved!,
                IsWebAddress(s.Favicon) ? s.Favicon : null));
        }

        return result;
    }

    /// <summary>
    /// Tells whether a text is the id of a station (a GUID), so it can go in an address of the directory.
    /// </summary>
    /// <param name="id">The text.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsId(string? id) => Guid.TryParseExact(id, "D", out _);

    /// <summary>
    /// Tells whether an address is http or https.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsWebAddress(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// Tells whether the server may connect to an address: not one of this machine, of the home network, or of a
    /// provider; a station of the directory could point to them otherwise.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether it is on the internet.</returns>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0
                || b[0] == 10
                || b[0] == 127
                || b[0] >= 224
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19)));
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var first = address.GetAddressBytes()[0];
            return !(IPAddress.IsLoopback(address)
                || address.Equals(IPAddress.IPv6Any)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast
                || (first & 0xFE) == 0xFC);
        }

        return false;
    }
}
