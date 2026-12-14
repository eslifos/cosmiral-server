using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Text;
using Emby.Server.Implementations.CosmiralUpdates;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralUpdates;

public sealed class CosmiralLinuxInstallTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cosmiral-install-" + Guid.NewGuid().ToString("N"));

    public CosmiralLinuxInstallTests() => Directory.CreateDirectory(_dir);

    private string App => Path.Combine(_dir, "cosmiral-app");

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Package_IsInstalledAndMarkedAsTheOneToStart()
    {
        var package = MakePackage("12.4.0-20", "12.4.0-20");
        var running = Path.Combine(_dir, "imagen", "server");

        CosmiralUpdateService.InstallLinuxPackage(package, App, "12.4.0-20", running);

        Assert.Equal("12.4.0-20", File.ReadAllText(Path.Combine(App, "actual")).Trim());
        Assert.True(File.Exists(Path.Combine(App, "versiones", "12.4.0-20", "server", "jellyfin")));
        Assert.True(File.Exists(Path.Combine(App, "versiones", "12.4.0-20", "web", "index.html")));
        Assert.Single(Directory.GetDirectories(Path.Combine(App, "versiones")));
    }

    [Fact]
    public void OlderCopies_AreRemoved_ButNotTheRunningOne()
    {
        CosmiralUpdateService.InstallLinuxPackage(MakePackage("12.4.0-20", "12.4.0-20"), App, "12.4.0-20", Path.Combine(_dir, "imagen", "server"));
        CosmiralUpdateService.InstallLinuxPackage(MakePackage("12.4.0-21", "12.4.0-21"), App, "12.4.0-21", Path.Combine(_dir, "imagen", "server"));
        var running = Path.Combine(App, "versiones", "12.4.0-21", "server");

        CosmiralUpdateService.InstallLinuxPackage(MakePackage("12.4.0-22", "12.4.0-22"), App, "12.4.0-22", running);

        var left = Directory.GetDirectories(Path.Combine(App, "versiones"));
        Assert.Equal(2, left.Length);
        Assert.Contains(left, d => Path.GetFileName(d) == "12.4.0-21");
        Assert.Contains(left, d => Path.GetFileName(d) == "12.4.0-22");
        Assert.Equal("12.4.0-22", File.ReadAllText(Path.Combine(App, "actual")).Trim());
    }

    [Fact]
    public void PackageOfAnotherVersion_IsRejected_AndNothingChanges()
    {
        CosmiralUpdateService.InstallLinuxPackage(MakePackage("12.4.0-20", "12.4.0-20"), App, "12.4.0-20", Path.Combine(_dir, "imagen", "server"));

        Assert.ThrowsAny<Exception>(() => CosmiralUpdateService.InstallLinuxPackage(MakePackage("12.4.0-21", "12.4.0-19"), App, "12.4.0-21", Path.Combine(_dir, "imagen", "server")));

        Assert.Equal("12.4.0-20", File.ReadAllText(Path.Combine(App, "actual")).Trim());
        Assert.Single(Directory.GetDirectories(Path.Combine(App, "versiones")));
    }

    [Fact]
    public void Changes_AreReadFromTheirSection()
    {
        const string Notes = "Cosmiral es...\r\n\r\n## Novedades\r\n- Panel: números al instante\r\n- Inicio: «Porque viste» solo en cada biblioteca\r\n\r\n**Docker:** `docker pull ...`\r\n- Servidor: https://github.com/x\r\n";

        Assert.Equal(["Panel: números al instante", "Inicio: «Porque viste» solo en cada biblioteca"], CosmiralUpdateService.ParseChanges(Notes));
        Assert.Empty(CosmiralUpdateService.ParseChanges("**Docker:** sin novedades\n- Servidor: https://github.com/x"));
        Assert.Empty(CosmiralUpdateService.ParseChanges(null));
    }

    /// <summary>A package like the release: one folder cosmiral-VERSION-linux-amd64 with server/, web/ and start.sh.</summary>
    private string MakePackage(string name, string versionInside)
    {
        var path = Path.Combine(_dir, $"cosmiral-{name}-linux-amd64.tar.gz");
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionLevel.Fastest);
        using var tar = new TarWriter(gzip, TarEntryFormat.Pax);
        var top = $"cosmiral-{name}-linux-amd64/";
        Add(tar, top + "server/cosmiral-version.txt", versionInside + "\n");
        Add(tar, top + "server/jellyfin", "#!/bin/sh\n");
        Add(tar, top + "web/index.html", "<html></html>");
        Add(tar, top + "start.sh", "#!/bin/sh\n");
        return path;
    }

    private static void Add(TarWriter tar, string name, string text)
    {
        var entry = new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) };
        tar.WriteEntry(entry);
    }
}
