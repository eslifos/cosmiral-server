using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Keeps the last result of a slow computation and answers with it right away, recomputing it in the background
/// when it gets old. Counting a big library reads the whole items table (minutes on a NAS disk), so the dashboard
/// shows the last known numbers instead of waiting. The results are kept in a file, so a restart does not lose them.
/// Concurrent requests share one computation.
/// </summary>
/// <typeparam name="TValue">The type of the result.</typeparam>
internal sealed class LastKnownResultCache<TValue>
    where TValue : class
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };

    private readonly ConcurrentDictionary<string, Entry> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<TValue?>>> _running = new(StringComparer.Ordinal);
    private readonly Lock _fileLock = new();
    private readonly string _fileName;
    private readonly TimeSpan _lifetime;
    private string? _filePath;
    private int _loaded;

    /// <summary>
    /// Initializes a new instance of the <see cref="LastKnownResultCache{TValue}"/> class.
    /// </summary>
    /// <param name="fileName">Name of the file, inside the data folder, where the results are kept.</param>
    /// <param name="lifetime">Age after which a result is recomputed in the background.</param>
    public LastKnownResultCache(string fileName, TimeSpan lifetime)
    {
        _fileName = fileName;
        _lifetime = lifetime;
    }

    /// <summary>
    /// Gets the result for a key: the last known one right away (recomputed in the background when old), or, when
    /// there is none yet or <paramref name="force"/> is set, waits for a computation shared with other requests.
    /// </summary>
    /// <param name="key">The key of the result.</param>
    /// <param name="dataPath">The server data folder, where the results file lives.</param>
    /// <param name="compute">Computes the result; may return null when there is nothing to show.</param>
    /// <param name="logger">Logger for failed computations.</param>
    /// <param name="force">Wait for a fresh result instead of returning the last known one.</param>
    /// <returns>The result, or null when it could not be computed and there is no previous one.</returns>
    public async Task<TValue?> GetAsync(string key, string dataPath, Func<TValue?> compute, ILogger logger, bool force = false)
    {
        EnsureLoaded(dataPath, logger);

        if (!force && _values.TryGetValue(key, out var known))
        {
            if (DateTime.UtcNow - known.At >= _lifetime)
            {
                _ = ComputeOnceAsync(key, compute, logger);
            }

            return known.Value;
        }

        return await ComputeOnceAsync(key, compute, logger).ConfigureAwait(false);
    }

    private Task<TValue?> ComputeOnceAsync(string key, Func<TValue?> compute, ILogger logger)
        => _running.GetOrAdd(key, k => new Lazy<Task<TValue?>>(() => Task.Run(() =>
        {
            try
            {
                var fresh = compute();
                if (fresh is not null)
                {
                    _values[k] = new Entry { At = DateTime.UtcNow, Value = fresh };
                    Save(logger);
                }

                return fresh;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not compute {Key}", k);
                return _values.TryGetValue(k, out var old) ? old.Value : null;
            }
            finally
            {
                _running.TryRemove(k, out _);
            }
        }))).Value;

    private void EnsureLoaded(string dataPath, ILogger logger)
    {
        if (Volatile.Read(ref _loaded) == 1)
        {
            return;
        }

        lock (_fileLock)
        {
            if (_loaded == 1)
            {
                return;
            }

            _filePath = Path.Combine(dataPath, _fileName);
            try
            {
                if (File.Exists(_filePath))
                {
                    using var stream = File.OpenRead(_filePath);
                    var stored = JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream, _jsonOptions);
                    foreach (var (key, entry) in stored ?? [])
                    {
                        if (entry.Value is not null)
                        {
                            _values.TryAdd(key, entry);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // A damaged file only means the first visit waits for the numbers
                logger.LogWarning(ex, "Could not read {Path}", _filePath);
            }

            Volatile.Write(ref _loaded, 1);
        }
    }

    private void Save(ILogger logger)
    {
        if (_filePath is null)
        {
            return;
        }

        lock (_fileLock)
        {
            try
            {
                var temp = _filePath + ".tmp";
                using (var stream = File.Create(temp))
                {
                    JsonSerializer.Serialize(stream, new Dictionary<string, Entry>(_values, StringComparer.Ordinal), _jsonOptions);
                }

                File.Move(temp, _filePath, true);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not save {Path}", _filePath);
            }
        }
    }

    /// <summary>A result and when it was computed.</summary>
    internal sealed class Entry
    {
        /// <summary>Gets or sets when the result was computed (UTC).</summary>
        public DateTime At { get; set; }

        /// <summary>Gets or sets the result.</summary>
        public TValue? Value { get; set; }
    }
}
