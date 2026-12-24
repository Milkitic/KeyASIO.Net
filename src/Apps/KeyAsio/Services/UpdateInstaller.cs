using System.Diagnostics;
using KeyAsio.Common;
using KeyAsio.Lang;
using Octokit;
using SharpCompress.Common;
using SharpCompress.Readers;
using FileMode = System.IO.FileMode;

namespace KeyAsio.Services;

internal static class UpdateInstaller
{
    public static async Task InstallAsync(Release release,
        IProgress<(string Status, double Percent)> progress, CancellationToken cancellationToken)
    {
        var architecture = Environment.Is64BitOperatingSystem ? "win64" : "win32";
        var asset = SelectAsset(release.Assets, architecture, RuntimeInfo.IsSatori)
            ?? throw new InvalidOperationException(SR.Update_NoSuitableDownload);

        var workspace = Directory.CreateTempSubdirectory("KeyAsioUpdate_");
        try
        {
            var archive = Path.Combine(workspace.FullName, "update" + Path.GetExtension(asset.Name));
            await DownloadAsync(asset.BrowserDownloadUrl, archive, progress, cancellationToken).ConfigureAwait(false);
            progress.Report((SR.Update_Extracting, 100));
            var directory = workspace.CreateSubdirectory("package").FullName;
            await ExtractAsync(archive, directory, cancellationToken).ConfigureAwait(false);

            var subDirectories = Directory.GetDirectories(directory);
            var source = Directory.GetFiles(directory).Length == 0 && subDirectories.Length == 1
                ? subDirectories[0]
                : directory;
            if (!File.Exists(Path.Combine(source, "KeyASIO.exe")))
                throw new InvalidDataException(SR.Update_NoSuitableDownload);

            cancellationToken.ThrowIfCancellationRequested();
            progress.Report((SR.Update_Restarting, 100));
            await RestartAsync(source, workspace.FullName, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            workspace.Delete(recursive: true);
            throw;
        }
    }

    internal static ReleaseAsset? SelectAsset(IReadOnlyList<ReleaseAsset> assets, string architecture, bool isSatori)
    {
        var runtime = isSatori ? "satori" : "stock";
        ReleaseAsset? Find(string suffix) => assets.FirstOrDefault(a => IsArchive(a.Name) &&
            Path.GetFileNameWithoutExtension(a.Name).EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

        // Prefer the current package name, then the two older ZIP naming schemes.
        return Find($"-{architecture}-{runtime}-portable")
            ?? Find($"-{architecture}-{runtime}")
            ?? Find($"-{architecture}");
    }

    private static async Task DownloadAsync(string url, string archive,
        IProgress<(string Status, double Percent)> progress, CancellationToken cancellationToken)
    {
        progress.Report((SR.Update_Downloading, 0));
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var length = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        var timer = Stopwatch.StartNew();
        var buffer = new byte[81920];
        int count;
        while ((count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            if (timer.ElapsedMilliseconds < 100 || length is not > 0) continue;
            progress.Report((SR.Update_Downloading, output.Position * 100d / length.Value));
            timer.Restart();
        }
    }

    internal static async Task ExtractAsync(string tempFile, string updateDirectory, CancellationToken cancellationToken)
    {
        await using (var reader = await ReaderFactory.OpenAsyncReader(tempFile, null, cancellationToken)
                         .ConfigureAwait(false))
        {
            var extractionOptions = new ExtractionOptions { ExtractFullPath = true, Overwrite = true };
            while (await reader.MoveToNextEntryAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.Entry.IsDirectory) continue;
                if (reader.Entry.LinkTarget != null || string.IsNullOrWhiteSpace(reader.Entry.Key))
                    throw new InvalidDataException(SR.Update_NoSuitableDownload);
                var relative = Path.GetRelativePath(updateDirectory, Path.GetFullPath(reader.Entry.Key, updateDirectory));
                if (Path.IsPathRooted(relative) || relative == ".." ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException(SR.Update_NoSuitableDownload);
                cancellationToken.ThrowIfCancellationRequested();
                await reader.WriteEntryToDirectoryAsync(updateDirectory, extractionOptions, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async Task RestartAsync(string source, string workspace, CancellationToken cancellationToken)
    {
        var scriptPath = Path.Combine(workspace, "install.ps1");
        const string script = """
            param([int]$ProcessId, [string]$Source, [string]$Destination)
            $ErrorActionPreference = 'Stop'
            $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
            if ($process) { $process.WaitForExit() }
            Get-ChildItem -LiteralPath $Source -Force | Copy-Item -Destination $Destination -Recurse -Force
            Start-Process -FilePath (Join-Path $Destination 'KeyASIO.exe') -WorkingDirectory $Destination
            if ((Split-Path $PSScriptRoot -Parent) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
                (Split-Path $PSScriptRoot -Leaf) -like 'KeyAsioUpdate_*') {
                Remove-Item -LiteralPath $PSScriptRoot -Recurse -Force
            }
            """;
        await File.WriteAllTextAsync(scriptPath, script, cancellationToken).ConfigureAwait(false);

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath,
                Environment.ProcessId.ToString(), source, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
            },
            UseShellExecute = false,
            CreateNoWindow = true
        };
        cancellationToken.ThrowIfCancellationRequested();
        using var installer = Process.Start(startInfo) ?? throw new InvalidOperationException("Update could not start.");
        Environment.Exit(0);
    }

    private static bool IsArchive(string name) =>
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
}
