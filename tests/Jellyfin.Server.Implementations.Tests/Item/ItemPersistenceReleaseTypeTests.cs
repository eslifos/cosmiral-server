using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Server.Implementations.Item;
using MediaBrowser.Controller;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Item;

/// <summary>
/// Classifying a library writes only the kind of release of each album, not the whole album: what changed in it
/// meanwhile stays.
/// </summary>
public sealed class ItemPersistenceReleaseTypeTests : SqliteDbTestFixture
{
    private const string AlbumType = "MediaBrowser.Controller.Entities.Audio.MusicAlbum";

    private static readonly Guid _single = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _ep = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid _album = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");
    private static readonly Guid _untouched = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000004");

    private readonly ItemPersistenceService _service;

    public ItemPersistenceReleaseTypeTests()
    {
        _service = new ItemPersistenceService(
            CreateDbContextFactory(),
            new Mock<IServerApplicationHost>().Object,
            NullLogger<ItemPersistenceService>.Instance);

        using var context = CreateDbContext();
        foreach (var id in new[] { _single, _ep, _album, _untouched })
        {
            context.BaseItems.Add(new BaseItemEntity { Id = id, Type = AlbumType, Name = "Before" });
        }

        context.SaveChanges();
    }

    [Fact]
    public void SaveReleaseTypes_WritesEachKind_AndNothingElse()
    {
        // Renamed after the task read it: the task must not put the old name back
        using (var context = CreateDbContext())
        {
            context.BaseItems.Single(e => e.Id.Equals(_single)).Name = "Renamed meanwhile";
            context.SaveChanges();
        }

        _service.SaveReleaseTypes(new Dictionary<Guid, ReleaseType>
        {
            [_single] = ReleaseType.Single,
            [_ep] = ReleaseType.EP,
            [_album] = ReleaseType.Album
        });

        using var check = CreateDbContext();
        var rows = check.BaseItems.ToDictionary(e => e.Id);
        Assert.Equal((int)ReleaseType.Single, rows[_single].ReleaseType);
        Assert.Equal((int)ReleaseType.EP, rows[_ep].ReleaseType);
        Assert.Equal((int)ReleaseType.Album, rows[_album].ReleaseType);
        Assert.Null(rows[_untouched].ReleaseType);
        Assert.Equal("Renamed meanwhile", rows[_single].Name);
    }

    [Fact]
    public void SaveReleaseTypes_Nothing_DoesNothing()
    {
        _service.SaveReleaseTypes(new Dictionary<Guid, ReleaseType>());

        using var check = CreateDbContext();
        Assert.All(check.BaseItems.Where(e => e.Type == AlbumType), e => Assert.Null(e.ReleaseType));
    }
}
