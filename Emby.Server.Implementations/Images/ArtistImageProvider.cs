#pragma warning disable CS1591

using System.Collections.Generic;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;

namespace Emby.Server.Implementations.Images
{
    /// <summary>
    /// The picture of an artist without a photo: a collage of the covers of its albums (see <see cref="ArtistPhoto"/>).
    /// </summary>
    public class ArtistImageProvider : BaseDynamicImageProvider<MusicArtist>
    {
        private readonly ILibraryManager _libraryManager;

        public ArtistImageProvider(IFileSystem fileSystem, IProviderManager providerManager, IApplicationPaths applicationPaths, IImageProcessor imageProcessor, ILibraryManager libraryManager)
            : base(fileSystem, providerManager, applicationPaths, imageProcessor)
        {
            _libraryManager = libraryManager;
        }

        /// <summary>
        /// Never over a photo: the base would take a photo saved in the metadata folder for a collage of its own.
        /// </summary>
        /// <param name="item">The artist.</param>
        /// <returns>Whether the artist has no photo.</returns>
        protected override bool Supports(BaseItem item) => !ArtistPhoto.HasPhoto(item);

        /// <summary>
        /// The newest albums of the artist with a cover (always the same ones, so the collage does not change at every scan).
        /// </summary>
        /// <param name="item">The artist.</param>
        /// <returns>Up to four albums.</returns>
        protected override IReadOnlyList<BaseItem> GetItemsWithImages(BaseItem item)
        {
            return _libraryManager.GetItemList(new InternalItemsQuery
            {
                AlbumArtistIds = [item.Id],
                IncludeItemTypes = [BaseItemKind.MusicAlbum],
                OrderBy = [(ItemSortBy.ProductionYear, SortOrder.Descending), (ItemSortBy.SortName, SortOrder.Ascending)],
                Limit = 4,
                Recursive = true,
                ImageTypes = [ImageType.Primary],
                DtoOptions = new DtoOptions(false)
            });
        }
    }
}
