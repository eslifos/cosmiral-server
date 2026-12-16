using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.Home;

/// <summary>
/// The episodes each user took out of their "next up" row. What is hidden is that episode: when the user watches
/// another one of the series, its next one is a different episode and the series is in the row again.
/// </summary>
internal sealed class HiddenNextUp
{
    // An old hidden episode no longer matters: the list of each user does not grow for ever
    private const int MaxPerUser = 200;

    private readonly string _path;
    private readonly ILogger _logger;
    private readonly object _lock = new();
    private Dictionary<Guid, List<Guid>>? _hidden;

    public HiddenNextUp(string path, ILogger logger)
    {
        _path = path;
        _logger = logger;
    }

    /// <summary>Gets the episodes a user hid.</summary>
    /// <param name="userId">The user.</param>
    /// <returns>The episodes.</returns>
    public IReadOnlySet<Guid> Of(Guid userId)
    {
        lock (_lock)
        {
            return Load().TryGetValue(userId, out var ids) ? ids.ToHashSet() : [];
        }
    }

    /// <summary>Hides an episode from the row of a user, or shows it again.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="itemId">The episode.</param>
    /// <param name="hidden">True to hide it.</param>
    public void Set(Guid userId, Guid itemId, bool hidden)
    {
        lock (_lock)
        {
            var all = Load();
            if (!all.TryGetValue(userId, out var ids))
            {
                ids = [];
                all[userId] = ids;
            }

            ids.Remove(itemId);
            if (hidden)
            {
                ids.Add(itemId);
                if (ids.Count > MaxPerUser)
                {
                    ids.RemoveRange(0, ids.Count - MaxPerUser);
                }
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var temporary = _path + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(all));
                File.Move(temporary, _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It stays hidden until the server restarts
                _logger.LogWarning(ex, "Home: the episodes hidden from next up could not be saved");
            }
        }
    }

    private Dictionary<Guid, List<Guid>> Load()
    {
        if (_hidden is not null)
        {
            return _hidden;
        }

        try
        {
            _hidden = File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<Guid, List<Guid>>>(File.ReadAllText(_path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Home: the episodes hidden from next up could not be read");
        }

        _hidden ??= [];
        return _hidden;
    }
}
