using System;
using Emby.Server.Implementations.Home;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Home;

public class HomeSnapshotRecentDelayTests
{
    private static readonly long _start = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc).Ticks;

    private static TimeSpan DelayAfter(double minutes) => HomeSnapshotService.RecentDelay(_start, _start + TimeSpan.FromMinutes(minutes).Ticks);

    [Fact]
    public void FirstChange_WaitsAQuietMinute()
        => Assert.Equal(TimeSpan.FromMinutes(1), DelayAfter(0));

    [Fact]
    public void ChangesKeepComing_TheWaitShrinksTowardsTheLimit()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), DelayAfter(3));
        Assert.Equal(TimeSpan.FromSeconds(30), DelayAfter(4.5));
    }

    [Fact]
    public void ChangesNeverStop_TheRowsArePreparedAnyway()
    {
        // Metadata refreshes every few seconds used to push the wait forever: new episodes stayed out all day
        Assert.Equal(TimeSpan.Zero, DelayAfter(5));
        Assert.Equal(TimeSpan.Zero, DelayAfter(600));
    }
}
