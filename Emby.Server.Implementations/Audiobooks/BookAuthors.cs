using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Audiobooks;

/// <summary>
/// EPUB files made with Calibre name the author as a catalog does: "Abbott, Jeff". A library shows people as they are
/// called ("Jeff Abbott"), and the same author written both ways would be two authors.
/// </summary>
public static class BookAuthors
{
    /// <summary>
    /// "Abbott, Jeff" as "Jeff Abbott". A name with more commas ("Abnett, Dan, Vincent, Nik") or with long parts is
    /// left as it is: it is not one person in catalog order.
    /// </summary>
    /// <param name="name">The name as it came.</param>
    /// <returns>The name in reading order.</returns>
    public static string Flip(string name)
    {
        var parts = name.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
        {
            return name;
        }

        // A surname and given names: a few words each ("García Márquez, Gabriel", "Tolkien, J. R. R.")
        if (parts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 3 || parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 4)
        {
            return name;
        }

        // "Jr." or "III" after the comma belong to the name, not to the given names
        if (parts[1].TrimEnd('.').ToLowerInvariant() is "jr" or "sr" or "ii" or "iii" or "iv")
        {
            return name;
        }

        return parts[1] + " " + parts[0];
    }

    /// <summary>
    /// Writes the authors of every book (EPUB, PDF, comics) of the libraries of books in reading order.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many books changed.</returns>
    public static async Task<int> NormalizeLibrariesAsync(ILibraryManager libraryManager, ILogger logger, CancellationToken cancellationToken)
    {
        var libraries = libraryManager.GetUserRootFolder().Children.OfType<CollectionFolder>()
            .Where(f => f.CollectionType == CollectionType.books)
            .ToList();
        var changed = 0;
        foreach (var library in libraries)
        {
            var books = library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Book],
                Recursive = true
            });
            foreach (var book in books)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Authors someone set by hand stay as they are
                if (book.IsLocked || book.LockedFields.Contains(MetadataField.Cast))
                {
                    continue;
                }

                var people = libraryManager.GetPeople(book);
                if (!people.Any(p => p.Type == PersonKind.Author && Flip(p.Name) != p.Name))
                {
                    continue;
                }

                var fixedPeople = people
                    .Select(p => p.Type == PersonKind.Author ? new PersonInfo { Name = Flip(p.Name), Type = p.Type, Role = p.Role, SortOrder = p.SortOrder, ProviderIds = p.ProviderIds } : p)
                    .DistinctBy(p => (p.Name, p.Type))
                    .ToList();
                try
                {
                    await libraryManager.UpdatePeopleAsync(book, fixedPeople, cancellationToken).ConfigureAwait(false);
                    changed++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Could not save the authors of {Name}", book.Name);
                }
            }
        }

        if (changed > 0)
        {
            logger.LogInformation("Book authors written in reading order: {Count} books", changed);
        }

        return changed;
    }
}
