using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public sealed class LastKnownResultCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lkrc-" + Guid.NewGuid().ToString("N"));

    public LastKnownResultCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public async Task ConcurrentFirstRequests_ShareOneComputation()
    {
        var cache = new LastKnownResultCache<Box>("c.json", TimeSpan.FromMinutes(5));
        var calls = 0;
        Box Slow()
        {
            Interlocked.Increment(ref calls);
            Thread.Sleep(300);
            return new Box { N = 1 };
        }

        var results = await Task.WhenAll(
            cache.GetAsync("k", _dir, Slow, NullLogger.Instance),
            cache.GetAsync("k", _dir, Slow, NullLogger.Instance),
            cache.GetAsync("k", _dir, Slow, NullLogger.Instance));

        Assert.Equal(1, calls);
        Assert.All(results, r => Assert.Equal(1, r!.N));
    }

    [Fact]
    public async Task OldResult_IsReturnedRightAway_AndRecomputedInBackground()
    {
        var cache = new LastKnownResultCache<Box>("c.json", TimeSpan.Zero);
        await cache.GetAsync("k", _dir, () => new Box { N = 1 }, NullLogger.Instance);

        using var release = new ManualResetEventSlim();
        var watch = Stopwatch.StartNew();
        var old = await cache.GetAsync(
            "k",
            _dir,
            () =>
            {
                release.Wait(TimeSpan.FromSeconds(10));
                return new Box { N = 2 };
            },
            NullLogger.Instance);
        watch.Stop();

        Assert.Equal(1, old!.N);
        Assert.True(watch.ElapsedMilliseconds < 1000, $"waited {watch.ElapsedMilliseconds} ms");

        release.Set();
        Box? fresh = null;
        for (var i = 0; i < 50 && fresh?.N != 2; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            fresh = await cache.GetAsync("k", _dir, () => new Box { N = 2 }, NullLogger.Instance);
        }

        Assert.Equal(2, fresh!.N);
    }

    [Fact]
    public async Task Results_SurviveARestart()
    {
        var first = new LastKnownResultCache<Box>("c.json", TimeSpan.FromMinutes(5));
        await first.GetAsync("k", _dir, () => new Box { N = 7 }, NullLogger.Instance);

        // A new instance is what the server has after a restart
        var afterRestart = new LastKnownResultCache<Box>("c.json", TimeSpan.FromMinutes(5));
        var calls = 0;
        var value = await afterRestart.GetAsync("k", _dir, () => new Box { N = ++calls }, NullLogger.Instance);

        Assert.Equal(7, value!.N);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Force_WaitsForAFreshResult()
    {
        var cache = new LastKnownResultCache<Box>("c.json", TimeSpan.FromMinutes(5));
        await cache.GetAsync("k", _dir, () => new Box { N = 1 }, NullLogger.Instance);

        var value = await cache.GetAsync("k", _dir, () => new Box { N = 2 }, NullLogger.Instance, force: true);

        Assert.Equal(2, value!.N);
    }

    [Fact]
    public async Task DamagedFile_OnlyMeansComputing()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "c.json"), "{ not json", TestContext.Current.CancellationToken);
        var cache = new LastKnownResultCache<Box>("c.json", TimeSpan.FromMinutes(5));

        var value = await cache.GetAsync("k", _dir, () => new Box { N = 3 }, NullLogger.Instance);

        Assert.Equal(3, value!.N);
    }

    [Fact]
    public async Task FailedComputation_KeepsThePreviousResult()
    {
        var cache = new LastKnownResultCache<Box>("c.json", TimeSpan.FromMinutes(5));
        await cache.GetAsync("k", _dir, () => new Box { N = 1 }, NullLogger.Instance);

        var value = await cache.GetAsync("k", _dir, () => throw new InvalidOperationException("db busy"), NullLogger.Instance, force: true);

        Assert.Equal(1, value!.N);
    }

    public sealed class Box
    {
        public int N { get; set; }
    }
}
