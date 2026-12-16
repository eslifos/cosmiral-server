using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Emby.Server.Implementations.CosmiralNotifications;
using Jellyfin.Data;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Entities.Security;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.CosmiralNotifications;
using MediaBrowser.Model.Querying;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralNotifications;

[Collection("LibraryManagerTests")]
public sealed class CosmiralNotificationServiceTests : IDisposable
{
    private readonly string _dataPath = Path.Combine(Path.GetTempPath(), "cosmiral-notifications-" + Guid.NewGuid().ToString("N"));
    private readonly Mock<ILibraryManager> _library = new();
    private readonly List<User> _users = new();
    private readonly List<Device> _devices = new();
    private readonly HashSet<Guid> _hidden = new();

    public CosmiralNotificationServiceTests()
    {
        Directory.CreateDirectory(_dataPath);
        _library.Setup(l => l.GetItemById(It.IsAny<Guid>())).Returns<Guid>(id =>
        {
            var item = new Mock<Movie>();
            item.Setup(i => i.IsVisibleStandalone(It.IsAny<User>())).Returns(!_hidden.Contains(id));
            return item.Object;
        });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dataPath, true);
    }

    [Fact]
    public void RegisterLogin_FirstTime_NotifiesOnlyOtherAdministrators()
    {
        var service = Create();
        var admin = NewUser("admin", true);
        var other = NewUser("otro", false);

        service.RegisterLogin(other.Id, "otro", "tele-1", "BRAVIA", "Cosmiral Android");

        var feed = service.GetFeed(admin, 30);
        var notification = Assert.Single(feed.Items);
        Assert.Equal(CosmiralNotificationType.FirstLogin, notification.Type);
        Assert.Equal("otro", notification.UserName);
        Assert.Equal("BRAVIA", notification.DeviceName);
        Assert.Empty(service.GetFeed(other, 30).Items);
    }

    [Fact]
    public void RegisterLogin_SameDeviceAgain_DoesNotNotify_NewDeviceDoes()
    {
        var service = Create();
        var admin = NewUser("admin", true);
        var userId = Guid.NewGuid();

        service.RegisterLogin(userId, "ana", "phone-1", "Pixel", "Cosmiral Android");
        service.RegisterLogin(userId, "ana", "phone-1", "Pixel", "Cosmiral Android");
        service.RegisterLogin(userId, "ana", "web-1", "Chrome", "Cosmiral Web");

        var types = service.GetFeed(admin, 30).Items.Select(n => n.Type).ToList();
        Assert.Equal(new[] { CosmiralNotificationType.NewDevice, CosmiralNotificationType.FirstLogin }, types);
    }

    [Fact]
    public void RegisterLogin_AdministratorDoesNotSeeTheirOwnSignIn()
    {
        var service = Create();
        var admin = NewUser("admin", true);

        service.RegisterLogin(admin.Id, "admin", "web-1", "Chrome", "Cosmiral Web");

        Assert.Empty(service.GetFeed(admin, 30).Items);
    }

    [Fact]
    public void FirstUse_DevicesAndUsersThatAlreadySignedIn_AreKnown()
    {
        var known = NewUser("antes", false);
        known.LastLoginDate = DateTime.UtcNow.AddDays(-3);
        _devices.Add(new Device(known.Id, "Cosmiral Web", "1", "Chrome", "web-old"));
        var service = Create();
        var admin = NewUser("admin", true);

        service.RegisterLogin(known.Id, "antes", "web-old", "Chrome", "Cosmiral Web");
        service.RegisterLogin(known.Id, "antes", "tv-new", "BRAVIA", "Cosmiral Android");

        var notification = Assert.Single(service.GetFeed(admin, 30).Items);
        Assert.Equal(CosmiralNotificationType.NewDevice, notification.Type);
    }

    [Fact]
    public void NewContent_ShowsOnlyWhatTheUserCanSee_AndCountsUnread()
    {
        var service = Create();
        var user = NewUser("ana", false);
        Assert.Equal(0, service.GetFeed(user, 30).UnreadCount);

        var visible = new Movie { Id = Guid.NewGuid(), Name = "Dune" };
        var hidden = new Movie { Id = Guid.NewGuid(), Name = "Solo adultos" };
        _hidden.Add(hidden.Id);
        service.AddNewContent(new BaseItem[] { visible, hidden });

        var feed = service.GetFeed(user, 30);
        var notification = Assert.Single(feed.Items);
        Assert.True(notification.Unread);
        Assert.Equal(1, feed.UnreadCount);
        var item = Assert.Single(notification.Items);
        Assert.Equal("Dune", item.Name);

        service.MarkRead(user);
        Assert.Equal(0, service.GetFeed(user, 30).UnreadCount);
    }

    [Fact]
    public void NewContent_NothingVisible_IsLeftOut()
    {
        var service = Create();
        var user = NewUser("ana", false);
        service.GetFeed(user, 30);
        var hidden = new Movie { Id = Guid.NewGuid(), Name = "Oculta" };
        _hidden.Add(hidden.Id);

        service.AddNewContent(new BaseItem[] { hidden });

        Assert.Empty(service.GetFeed(user, 30).Items);
    }

    [Fact]
    public void Group_NewSeriesHidesItsEpisodes_AndMoviesComeFirst()
    {
        // The sort name reads the server configuration
        var config = new Mock<IServerConfigurationManager>();
        config.Setup(c => c.Configuration).Returns(new ServerConfiguration());
        BaseItem.ConfigurationManager = config.Object;

        var series = new Series { Id = Guid.NewGuid(), Name = "Andor" };
        var newEpisode = new Episode { Id = Guid.NewGuid(), Name = "Ep 1", SeriesId = series.Id };
        var otherEpisode = new Episode { Id = Guid.NewGuid(), Name = "Ep 9", SeriesId = Guid.NewGuid(), SeriesName = "The Bear" };
        var movie = new Movie { Id = Guid.NewGuid(), Name = "Dune" };

        var grouped = NewContentNotifier.Group(new BaseItem[] { newEpisode, series, otherEpisode, movie, movie });

        Assert.Equal(new BaseItem[] { movie, series, otherEpisode }, grouped);
    }

    [Fact]
    public void Qualifies_SkipsMissingEpisodesAndExtras()
    {
        Assert.True(NewContentNotifier.Qualifies(new Movie()));
        Assert.False(NewContentNotifier.Qualifies(new Episode { IsVirtualItem = true }));
        Assert.False(NewContentNotifier.Qualifies(new Movie { ExtraType = MediaBrowser.Model.Entities.ExtraType.Trailer }));
        Assert.False(NewContentNotifier.Qualifies(new Folder()));
    }

    private CosmiralNotificationService Create()
    {
        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.DataPath).Returns(_dataPath);
        var users = new Mock<IUserManager>();
        users.Setup(u => u.GetUsers()).Returns(() => _users);
        var devices = new Mock<IDeviceManager>();
        devices.Setup(d => d.GetDevices(It.IsAny<DeviceQuery>())).Returns(() => new QueryResult<Device>(_devices));
        return new CosmiralNotificationService(paths.Object, _library.Object, users.Object, devices.Object, NullLogger<CosmiralNotificationService>.Instance);
    }

    private User NewUser(string name, bool admin)
    {
        var user = new User(name, "default", "default");
        user.AddDefaultPermissions();
        user.SetPermission(PermissionKind.IsAdministrator, admin);
        _users.Add(user);
        return user;
    }
}
