using System;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Audiobooks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Library.Validators;

/// <summary>
/// Class GenresPostScanTask.
/// </summary>
public class GenresPostScanTask : ILibraryPostScanTask
{
    /// <summary>
    /// The _library manager.
    /// </summary>
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<GenresValidator> _logger;
    private readonly IItemRepository _itemRepo;

    /// <summary>
    /// Initializes a new instance of the <see cref="GenresPostScanTask" /> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="itemRepo">The item repository.</param>
    public GenresPostScanTask(
        ILibraryManager libraryManager,
        ILogger<GenresValidator> logger,
        IItemRepository itemRepo)
    {
        _libraryManager = libraryManager;
        _logger = logger;
        _itemRepo = itemRepo;
    }

    /// <summary>
    /// Runs the specified progress.
    /// </summary>
    /// <param name="progress">The progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Task.</returns>
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // The genres of books, separated and in the language of their library, before the genres are made from them
        await AudiobookGenres.NormalizeLibrariesAsync(_libraryManager, _logger, cancellationToken).ConfigureAwait(false);
        await BookAuthors.NormalizeLibrariesAsync(_libraryManager, _logger, cancellationToken).ConfigureAwait(false);
        await new GenresValidator(_libraryManager, _logger, _itemRepo).Run(progress, cancellationToken).ConfigureAwait(false);
    }
}
