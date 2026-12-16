using System;
using System.IO;
using Emby.Server.Implementations.Home;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Home;

public class HiddenNextUpTests
{
    [Fact]
    public void HideUndoAndKeepAfterARestart()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "nextup-hidden.json");
        try
        {
            var user = Guid.NewGuid();
            var other = Guid.NewGuid();
            var episode = Guid.NewGuid();
            var hidden = new HiddenNextUp(path, NullLogger.Instance);

            hidden.Set(user, episode, true);
            Assert.Contains(episode, hidden.Of(user));
            Assert.Empty(hidden.Of(other));

            // The server starts again: still hidden
            Assert.Contains(episode, new HiddenNextUp(path, NullLogger.Instance).Of(user));

            // Undo
            hidden.Set(user, episode, false);
            Assert.Empty(hidden.Of(user));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void KeepsOnlyTheLastOnes()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "nextup-hidden.json");
        try
        {
            var user = Guid.NewGuid();
            var hidden = new HiddenNextUp(path, NullLogger.Instance);
            var first = Guid.NewGuid();
            hidden.Set(user, first, true);
            for (var i = 0; i < 200; i++)
            {
                hidden.Set(user, Guid.NewGuid(), true);
            }

            Assert.Equal(200, hidden.Of(user).Count);
            Assert.DoesNotContain(first, hidden.Of(user));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void ADamagedFileIsNotAnError()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "nextup-hidden.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, "{ not json");
            Assert.Empty(new HiddenNextUp(path, NullLogger.Instance).Of(Guid.NewGuid()));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }
}
