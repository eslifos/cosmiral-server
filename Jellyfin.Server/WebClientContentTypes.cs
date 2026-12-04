using System.Net.Mime;
using Microsoft.AspNetCore.StaticFiles;

namespace Jellyfin.Server;

/// <summary>
/// Content types of the files of the web client.
/// </summary>
public static class WebClientContentTypes
{
    // Text files are sent with their encoding: the web client is UTF-8 and the icons of its stylesheet are characters
    // outside ASCII. Without the charset, a browser that reads the stylesheet outside the page (behind Cloudflare,
    // with Early Hints) decodes it as Windows-1252 and shows "î€·" instead of the icon
    private static readonly string[] _utf8TextExtensions = [".html", ".htm", ".css", ".js", ".mjs", ".json", ".map", ".txt"];

    /// <summary>
    /// Creates the provider of content types for the files of the web client.
    /// </summary>
    /// <returns>The provider.</returns>
    public static FileExtensionContentTypeProvider CreateProvider()
    {
        var provider = new FileExtensionContentTypeProvider();

        // subtitles octopus requires .data, .mem files.
        provider.Mappings[".data"] = MediaTypeNames.Application.Octet;
        provider.Mappings[".mem"] = MediaTypeNames.Application.Octet;

        foreach (var extension in _utf8TextExtensions)
        {
            if (provider.Mappings.TryGetValue(extension, out var contentType) && !contentType.Contains("charset", System.StringComparison.OrdinalIgnoreCase))
            {
                provider.Mappings[extension] = contentType + "; charset=utf-8";
            }
        }

        return provider;
    }
}
