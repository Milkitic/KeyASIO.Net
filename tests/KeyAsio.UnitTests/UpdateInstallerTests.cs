using System.IO.Compression;
using KeyAsio.Services;

namespace KeyAsio.UnitTests;

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("KeyAsioInstallerTests_");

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
