using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.CosmiralNotifications;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.CosmiralNotifications;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.CosmiralNotifications;

/// <summary>
/// The Cosmiral notification center, kept in its own SQLite file (cosmiral-notifications.db in the data folder).
/// New content goes to everyone who can see it; first sign-ins and new devices go to the administrators.
/// </summary>
public sealed class CosmiralNotificationService : ICosmiralNotificationService
{
    /// <summary>Titles kept per new content notification.</summary>
    public const int MaxItems = 100;

    /// <summary>How long notifications are kept.</summary>
    private static readonly TimeSpan _keep = TimeSpan.FromDays(60);

    /// <summary>A known-device row meaning "this user signed in before the notification center existed".</summary>
    private const string AnyDevice = "*";

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IDeviceManager _deviceManager;
    private readonly ILogger<CosmiralNotificationService> _logger;
    private readonly string _connectionString;
    private readonly Lock _lock = new();
    private bool _initialized;

    /// <summary>
    /// Initializes a new instance of the <see cref="CosmiralNotificationService"/> class.
    /// </summary>
    /// <param name="appPaths">The application paths.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="deviceManager">The device manager.</param>
    /// <param name="logger">The logger.</param>
    public CosmiralNotificationService(
        IApplicationPaths appPaths,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IDeviceManager deviceManager,
        ILogger<CosmiralNotificationService> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _deviceManager = deviceManager;
        _logger = logger;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(appPaths.DataPath, "cosmiral-notifications.db"),
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 30
        }.ToString();
    }

    /// <inheritdoc />
    public void RegisterLogin(Guid userId, string userName, string deviceId, string? deviceName, string? client)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return;
        }

        lock (_lock)
        {
            using var connection = Open();
            if (IsKnownDevice(connection, userId, deviceId))
            {
                return;
            }

            var knownUser = HasAnyDevice(connection, userId);
            Remember(connection, userId, deviceId);
            Insert(
                connection,
                knownUser ? CosmiralNotificationType.NewDevice : CosmiralNotificationType.FirstLogin,
                adminOnly: true,
                userId,
                userName,
                deviceName,
                client,
                null);
        }

        _logger.LogInformation("Notified administrators: {User} signed in from {Device} ({Client})", userName, deviceName, client);
    }

    /// <inheritdoc />
    public void AddNewContent(IReadOnlyList<BaseItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        var list = items.Take(MaxItems).Select(ToItem).ToList();
        lock (_lock)
        {
            using var connection = Open();
            Insert(connection, CosmiralNotificationType.NewContent, adminOnly: false, null, null, null, null, JsonSerializer.Serialize(list));
        }

        _logger.LogInformation("New content notification with {Count} titles", items.Count);
    }

    /// <inheritdoc />
    public void AddNewVersion(string version)
    {
        ArgumentException.ThrowIfNullOrEmpty(version);
        lock (_lock)
        {
            using var connection = Open();
            // The version goes in the Client column: the table keeps its shape
            Insert(connection, CosmiralNotificationType.NewVersion, adminOnly: true, null, null, null, version, null);
        }

        _logger.LogInformation("Notified administrators: Cosmiral {Version} was published", version);
    }

    /// <inheritdoc />
    public CosmiralNotificationFeed GetFeed(User user, int limit)
    {
        ArgumentNullException.ThrowIfNull(user);
        limit = Math.Clamp(limit, 1, 100);
        var isAdmin = user.HasPermission(PermissionKind.IsAdministrator);
        List<Row> rows;
        long lastRead;
        lock (_lock)
        {
            using var connection = Open();
            lastRead = GetLastRead(connection, user.Id);
            rows = GetRecent(connection);
        }

        var result = new List<CosmiralNotification>();
        foreach (var row in rows)
        {
            if (row.Type != CosmiralNotificationType.NewContent && (!isAdmin || row.UserId == user.Id))
            {
                continue;
            }

            var notification = new CosmiralNotification
            {
                Id = row.Id,
                Date = row.Created,
                Type = row.Type,
                Unread = row.Id > lastRead,
                UserId = row.UserId,
                UserName = row.UserName,
                DeviceName = row.DeviceName,
                Client = row.Type == CosmiralNotificationType.NewVersion ? null : row.Client,
                Version = row.Type == CosmiralNotificationType.NewVersion ? row.Client : null
            };

            if (row.Type == CosmiralNotificationType.NewContent)
            {
                var visible = Visible(row.Items, user);
                if (visible.Count == 0)
                {
                    continue;
                }

                notification.Items = visible;
            }

            result.Add(notification);
            if (result.Count == limit)
            {
                break;
            }
        }

        return new CosmiralNotificationFeed { Items = result, UnreadCount = result.Count(n => n.Unread) };
    }

    /// <inheritdoc />
    public void MarkRead(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        lock (_lock)
        {
            using var connection = Open();
            SetLastRead(connection, user.Id, MaxId(connection));
        }
    }

    private List<CosmiralNotificationItem> Visible(string? json, User user)
    {
        if (string.IsNullOrEmpty(json))
        {
            return new List<CosmiralNotificationItem>();
        }

        List<CosmiralNotificationItem>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<CosmiralNotificationItem>>(json);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Unreadable notification");
            return new List<CosmiralNotificationItem>();
        }

        return items?.Where(i => _libraryManager.GetItemById(i.Id) is BaseItem item && item.IsVisibleStandalone(user)).ToList()
            ?? new List<CosmiralNotificationItem>();
    }

    private static CosmiralNotificationItem ToItem(BaseItem item)
    {
        var entry = new CosmiralNotificationItem
        {
            Id = item.Id,
            Name = item.Name ?? string.Empty,
            Type = item.GetBaseItemKind()
        };
        if (item is Episode episode)
        {
            entry.SeriesId = episode.SeriesId.Equals(Guid.Empty) ? null : episode.SeriesId;
            entry.SeriesName = episode.SeriesName;
            entry.ParentIndexNumber = episode.ParentIndexNumber;
            entry.IndexNumber = episode.IndexNumber;
        }

        return entry;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        if (!_initialized)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA journal_mode = WAL;
                    CREATE TABLE IF NOT EXISTS Notifications (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        CreatedUtc TEXT NOT NULL,
                        Type INTEGER NOT NULL,
                        AdminOnly INTEGER NOT NULL,
                        UserId TEXT,
                        UserName TEXT,
                        DeviceName TEXT,
                        Client TEXT,
                        Items TEXT);
                    CREATE TABLE IF NOT EXISTS KnownDevices (
                        UserId TEXT NOT NULL,
                        DeviceId TEXT NOT NULL,
                        PRIMARY KEY (UserId, DeviceId));
                    CREATE TABLE IF NOT EXISTS ReadMarks (
                        UserId TEXT PRIMARY KEY,
                        LastReadId INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS Meta (
                        Key TEXT PRIMARY KEY,
                        Value TEXT);
                    """;
                cmd.ExecuteNonQuery();
            }

            Seed(connection);
            _initialized = true;
        }

        return connection;
    }

    /// <summary>
    /// The first time: the devices and users that already signed in are known, so nobody is reported as new.
    /// </summary>
    private void Seed(SqliteConnection connection)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM Meta WHERE Key = 'Seeded'";
            if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                return;
            }
        }

        var count = 0;
        foreach (var device in _deviceManager.GetDevices(new DeviceQuery()).Items)
        {
            Remember(connection, device.UserId, device.DeviceId);
            count++;
        }

        foreach (var user in _userManager.GetUsers().Where(u => u.LastLoginDate.HasValue))
        {
            Remember(connection, user.Id, AnyDevice);
        }

        using var mark = connection.CreateCommand();
        mark.CommandText = "INSERT OR REPLACE INTO Meta (Key, Value) VALUES ('Seeded', @Value)";
        mark.Parameters.AddWithValue("@Value", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        mark.ExecuteNonQuery();
        _logger.LogInformation("Notification center ready; {Count} devices already known", count);
    }

    private static bool IsKnownDevice(SqliteConnection connection, Guid userId, string deviceId)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM KnownDevices WHERE UserId = @UserId AND DeviceId = @DeviceId";
        cmd.Parameters.AddWithValue("@UserId", userId.ToString("N", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@DeviceId", deviceId);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static bool HasAnyDevice(SqliteConnection connection, Guid userId)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM KnownDevices WHERE UserId = @UserId";
        cmd.Parameters.AddWithValue("@UserId", userId.ToString("N", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void Remember(SqliteConnection connection, Guid userId, string deviceId)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO KnownDevices (UserId, DeviceId) VALUES (@UserId, @DeviceId)";
        cmd.Parameters.AddWithValue("@UserId", userId.ToString("N", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@DeviceId", deviceId);
        cmd.ExecuteNonQuery();
    }

    private static void Insert(
        SqliteConnection connection,
        CosmiralNotificationType type,
        bool adminOnly,
        Guid? userId,
        string? userName,
        string? deviceName,
        string? client,
        string? items)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            DELETE FROM Notifications WHERE CreatedUtc < @Oldest;
            INSERT INTO Notifications (CreatedUtc, Type, AdminOnly, UserId, UserName, DeviceName, Client, Items)
            VALUES (@CreatedUtc, @Type, @AdminOnly, @UserId, @UserName, @DeviceName, @Client, @Items);
            """;
        var now = DateTime.UtcNow;
        cmd.Parameters.AddWithValue("@Oldest", (now - _keep).ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@CreatedUtc", now.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@Type", (int)type);
        cmd.Parameters.AddWithValue("@AdminOnly", adminOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("@UserId", userId.HasValue ? userId.Value.ToString("N", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@UserName", (object?)userName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@DeviceName", (object?)deviceName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@Client", (object?)client ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@Items", (object?)items ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static List<Row> GetRecent(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Id, CreatedUtc, Type, UserId, UserName, DeviceName, Client, Items FROM Notifications ORDER BY Id DESC LIMIT 300";
        using var reader = cmd.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            rows.Add(new Row(
                reader.GetInt64(0),
                DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                (CosmiralNotificationType)reader.GetInt32(2),
                reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return rows;
    }

    private static long MaxId(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(Id), 0) FROM Notifications";
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The last notification the user saw. A user who never opened the center starts with everything seen.
    /// </summary>
    private static long GetLastRead(SqliteConnection connection, Guid userId)
    {
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT LastReadId FROM ReadMarks WHERE UserId = @UserId";
            cmd.Parameters.AddWithValue("@UserId", userId.ToString("N", CultureInfo.InvariantCulture));
            var value = cmd.ExecuteScalar();
            if (value is not null && value is not DBNull)
            {
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
        }

        var max = MaxId(connection);
        SetLastRead(connection, userId, max);
        return max;
    }

    private static void SetLastRead(SqliteConnection connection, Guid userId, long id)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO ReadMarks (UserId, LastReadId) VALUES (@UserId, @Id)";
        cmd.Parameters.AddWithValue("@UserId", userId.ToString("N", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.ExecuteNonQuery();
    }

    private sealed record Row(
        long Id,
        DateTime Created,
        CosmiralNotificationType Type,
        Guid? UserId,
        string? UserName,
        string? DeviceName,
        string? Client,
        string? Items);
}
