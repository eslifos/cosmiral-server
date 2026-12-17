using System;
using System.IO;
using Emby.Server.Implementations.MusicHub;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.MusicHub;

public sealed class MusicSoundListeningTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("cosmiral-sonido").FullName;

    public void Dispose() => Directory.Delete(_data, true);

    [Fact]
    public void Read_NoAnalysisOnThisMachine()
        => Assert.Null(MusicSoundListening.Read(_data));

    [Fact]
    public void Read_TheStatusTheScriptWrites()
    {
        // As sonido/estado.sh writes it
        File.WriteAllText(Path.Combine(_data, MusicSoundListening.StatusFile), "{\"State\":\"Running\",\"Songs\":69670,\"Analyzed\":3559,\"Updated\":\"2026-12-17T15:07:00Z\"}\n");

        var status = MusicSoundListening.Read(_data);

        Assert.NotNull(status);
        Assert.Equal("Running", status.State);
        Assert.False(status.Done);
        Assert.Equal(5.1, status.Percent, 1);
        Assert.Equal(new DateTime(2026, 12, 17, 15, 7, 0, DateTimeKind.Utc), status.Updated.ToUniversalTime());
    }

    [Fact]
    public void Read_AHalfWrittenFileIsNoStatus()
    {
        File.WriteAllText(Path.Combine(_data, MusicSoundListening.StatusFile), "{\"State\":\"Run");
        Assert.Null(MusicSoundListening.Read(_data));
    }

    [Fact]
    public void Request_WaitsUntilTheAnalysisTakesIt()
    {
        MusicSoundListening.Request(_data);
        Assert.True(MusicSoundListening.Requested(_data));

        File.Delete(Path.Combine(_data, MusicSoundListening.RequestFile));
        Assert.False(MusicSoundListening.Requested(_data));
    }
}
