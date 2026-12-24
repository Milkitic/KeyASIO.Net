using System.IO.Compression;
using KeyAsio.Services;

namespace KeyAsio.UnitTests;

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("KeyAsioInstallerTests_");

    [Theory]
    [InlineData(true, "satori")]
    [InlineData(false, "stock")]
    public void SelectAsset_PreservesRuntimeAcrossUpdates(bool satori, string runtime)
    {
        var release = new Octokit.Internal.SimpleJsonSerializer().Deserialize<Octokit.Release>("""
            {"assets":[
                {"name":"KeyAsio.Net-v1-win64.zip"},
                {"name":"KeyAsio.Net-v1-win64-stock.zip"},
                {"name":"KeyAsio.Net-v1-win64-satori.zip"},
                {"name":"KeyAsio.Net-v1-win64-stock-setup.exe"},
                {"name":"KeyAsio.Net-v1-win64-satori-setup.exe"},
                {"name":"KeyAsio.Net-v1-win64-stock-portable.zip"},
                {"name":"KeyAsio.Net-v1-win64-satori-portable.zip"}
            ]}
            """);

        Assert.Equal($"KeyAsio.Net-v1-win64-{runtime}-portable.zip",
            UpdateInstaller.SelectAsset(release.Assets, "win64", satori)?.Name);
        Assert.Equal($"KeyAsio.Net-v1-win64-{runtime}.zip",
            UpdateInstaller.SelectAsset(release.Assets.Take(3).ToArray(), "win64", satori)?.Name);
        Assert.Equal("KeyAsio.Net-v1-win64.zip",
            UpdateInstaller.SelectAsset([release.Assets[0]], "win64", satori)?.Name);
        Assert.Null(UpdateInstaller.SelectAsset([release.Assets[satori ? 1 : 2]], "win64", satori));
        Assert.Null(UpdateInstaller.SelectAsset(
            [release.Assets[3], release.Assets[4], release.Assets[satori ? 5 : 6]], "win64", satori));
        Assert.Null(UpdateInstaller.SelectAsset(release.Assets, "win32", satori));
    }

    [Fact]
    public async Task ExtractAsync_PreservesPackageDirectories()
    {
        var archive = CreatePackage("app/zh-Hans/KeyASIO.resources.dll");
        var destination = _workspace.CreateSubdirectory("extracted").FullName;

        await UpdateInstaller.ExtractAsync(archive, destination, TestContext.Current.CancellationToken);

        Assert.Equal("test", await File.ReadAllTextAsync(
            Path.Combine(destination, "app", "zh-Hans", "KeyASIO.resources.dll"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExtractAsync_RejectsFilesOutsidePackageDirectory()
    {
        var archive = CreatePackage("../outside.txt");
        var destination = _workspace.CreateSubdirectory("extracted").FullName;

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpdateInstaller.ExtractAsync(archive, destination, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(_workspace.FullName, "outside.txt")));
    }

    [Fact]
    public async Task ExtractAsync_OpensReleaseZipWithZstandard()
    {
        // Single content.txt created with the same 7z -tzip -mm=zstd settings as publish.yml.
        var archive = Path.Combine(_workspace.FullName, "zstd.zip");
        var destination = _workspace.CreateSubdirectory("extracted").FullName;
        var bytes = Convert.FromBase64String(
            "UEsDBBQAAABdAPR+k12TKX8RGgAAALgLAAALAAAAY29udGVudC50eHQotS/9BBBtAAAwYXVkaW8gAQCvi1+KD/KHx1BLAQI/ABQAAABdAPR+k12TKX8RGgAAALgLAAALACQAAAAAAAAAIAAAAAAAAABjb250ZW50LnR4dAoAIAAAAAAAAQAYAN6rcFaOj90BAAAAAAAAAAAAAAAAAAAAAFBLBQYAAAAAAQABAF0AAABDAAAAAAA=");
        await File.WriteAllBytesAsync(archive, bytes, TestContext.Current.CancellationToken);
        await UpdateInstaller.ExtractAsync(archive, destination, TestContext.Current.CancellationToken);
        Assert.Equal(3000, new FileInfo(Path.Combine(destination, "content.txt")).Length);
    }

    private string CreatePackage(string entry)
    {
        var path = Path.Combine(_workspace.FullName, "update.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
        writer.Write("test");
        return path;
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
