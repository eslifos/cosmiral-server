using System;
using MediaBrowser.MediaEncoding.Subtitles;
using Xunit;

namespace Jellyfin.MediaEncoding.Subtitles.Tests;

public class SubtitleExtractionIdleTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 22, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NobodyWants_AfterTheIdleLimitWithoutRequests_Stops()
        => Assert.True(SubtitleEncoder.NobodyWants(Now - SubtitleEncoder.ExtractionIdleLimit - TimeSpan.FromSeconds(1), 0, Now));

    [Fact]
    public void NobodyWants_APlayerAskedLately_GoesOn()
        => Assert.False(SubtitleEncoder.NobodyWants(Now - TimeSpan.FromSeconds(15), 0, Now));

    [Fact]
    public void NobodyWants_ARequestWaitsForTheWholeFile_GoesOn()
        => Assert.False(SubtitleEncoder.NobodyWants(Now - TimeSpan.FromHours(1), 1, Now));

    [Fact]
    public void NobodyWants_NeverAsked_Stops()
        => Assert.True(SubtitleEncoder.NobodyWants(DateTime.MinValue, 0, Now));
}
