using System.IO.Compression;
using KeyAsio.Services;
using Octokit.Internal;

namespace KeyAsio.UnitTests;

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("KeyAsioInstallerTests_");

    [Theory]
    [InlineData(false, false, "stock-portable.zip")]
    [InlineData(true, false, "satori-portable.zip")]
    [InlineData(false, true, "stock-setup.exe")]
    [InlineData(true, true, "satori-setup.exe")]
    public void SelectAsset_MatchesVersionRuntimeAndPackage(bool satori, bool installed, string suffix)
    {
        var release = new SimpleJsonSerializer().Deserialize<Octokit.Release>("""
            {"tag_name":"v4.0.0-beta.1","assets":[
                {"name":"KeyAsio.Net-v4.0.0-beta.1-win64-stock-setup.exe"},
                {"name":"KeyAsio.Net-v4.0.0-beta.1-win64-satori-setup.exe"},
                {"name":"KeyAsio.Net-v4.0.0-beta.1-win64-stock-portable.zip"},
                {"name":"KeyAsio.Net-v4.0.0-beta.1-win64-satori-portable.zip"}
            ]}
            """);

        Assert.Equal($"KeyAsio.Net-v4.0.0-beta.1-win64-{suffix}",
            UpdateInstaller.SelectAsset(release, "win64", satori, installed)?.Name);
        Assert.Null(UpdateInstaller.SelectAsset(release, "win32", satori, installed));
    }

    [Fact]
    public void SelectAsset_DoesNotFallBackToAnotherPackage()
    {
        var release = new SimpleJsonSerializer().Deserialize<Octokit.Release>("""
            {"tag_name":"v1.2.3","assets":[
                {"name":"KeyAsio.Net-v1.2.3-win64.zip"},
                {"name":"KeyAsio.Net-v1.2.3-win64-stock.zip"},
                {"name":"KeyAsio.Net-v1.2.3-win64-stock-portable.7z"},
                {"name":"KeyAsio.Net-v1.2.2-win64-stock-portable.zip"},
                {"name":"KeyAsio.Net-v1.2.3-win64-stock-setup.exe"},
                {"name":"KeyAsio.Net-v1.2.3-win64-satori-portable.zip"}
            ]}
            """);

        Assert.Null(UpdateInstaller.SelectAsset(release, "win64", isSatori: false, installed: false));
        Assert.Null(UpdateInstaller.SelectAsset(release, "win64", isSatori: true, installed: true));
    }

    [Fact]
    public void IsInstalledDirectory_OnlyMatchesTheRegisteredCopy()
    {
        var custom = Path.Combine(_workspace.FullName, "Custom Folder");
        Assert.True(UpdateInstaller.IsInstalledDirectory(custom, custom.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.False(UpdateInstaller.IsInstalledDirectory(custom, null));
        Assert.False(UpdateInstaller.IsInstalledDirectory(custom, ""));
        Assert.False(UpdateInstaller.IsInstalledDirectory(Path.Combine(custom, "portable"), custom));
    }

    [Fact]
    public async Task InstalledUpdate_LaunchesSetupDirectly()
    {
        var token = TestContext.Current.CancellationToken;
        var download = Path.Combine(_workspace.FullName, "download");
        await File.WriteAllTextAsync(download, "installer", token);

        var start = await UpdateInstaller.PrepareUpdateAsync(download, true, "unused", token);

        Assert.Equal(Path.Combine(_workspace.FullName, "KeyASIO-setup.exe"), start.FileName);
        Assert.Equal("installer", await File.ReadAllTextAsync(start.FileName, token));
        Assert.Empty(start.ArgumentList);
        Assert.Single(_workspace.GetFiles());
    }

    [Fact]
    public async Task PortableUpdate_StagesOnlyTheExecutableAndWaitsForExit()
    {
        var token = TestContext.Current.CancellationToken;
        var app = _workspace.CreateSubdirectory("portable copy").FullName;
        var executable = Path.Combine(app, "KeyASIO.exe");
        await File.WriteAllTextAsync(executable, "old", token);

        var start = await UpdateInstaller.PrepareUpdateAsync(CreatePackage("KeyASIO.exe"), false, app, token);

        Assert.Equal("old", await File.ReadAllTextAsync(executable, token));
        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(_workspace.FullName, "KeyASIO.exe"), token));
        Assert.EndsWith("powershell.exe", start.FileName);
        Assert.True(File.Exists(start.ArgumentList[^3]));
        Assert.Equal(Environment.ProcessId.ToString(), start.ArgumentList[^2]);
        Assert.Equal(app, start.ArgumentList[^1]);
    }

    [Theory]
    [InlineData("../KeyASIO.exe")]
    [InlineData("folder/KeyASIO.exe")]
    [InlineData("appsettings.yaml")]
    [InlineData("KeyASIO.exe", "appsettings.yaml")]
    [InlineData("KeyASIO.exe", "KeyASIO.exe")]
    public async Task PortableUpdate_RejectsUnexpectedContents(params string[] entries)
    {
        var download = CreatePackage(entries);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpdateInstaller.PrepareUpdateAsync(download, false, _workspace.FullName, TestContext.Current.CancellationToken));
        Assert.Single(_workspace.GetFiles());
    }

    private string CreatePackage(params string[] entries)
    {
        var path = Path.Combine(_workspace.FullName, "update.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write("new");
        }
        return path;
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
