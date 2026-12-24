using System.Diagnostics;
using System.IO.Compression;
using KeyAsio.Common;
using KeyAsio.Lang;
using Microsoft.Win32;
using Octokit;
using FileMode = System.IO.FileMode;

namespace KeyAsio.Services;

internal static class UpdateInstaller
{
    // Inno Setup appends "_is1" to the per-user AppId in deploy/installer/KeyASIO.iss.
    private const string UninstallKey =
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\Milkitic.KeyASIO.win64_is1";

    public static async Task InstallAsync(Release release,
        IProgress<(string Status, double Percent)> progress, CancellationToken cancellationToken)
    {
        var installed = OperatingSystem.IsWindows() && IsInstalledDirectory(AppContext.BaseDirectory,
            Registry.GetValue(UninstallKey, "InstallLocation", null) as string);
        var architecture = Environment.Is64BitOperatingSystem ? "win64" : "win32";
        var asset = SelectAsset(release, architecture, RuntimeInfo.IsSatori, installed)
            ?? throw new InvalidOperationException(SR.Update_NoSuitableDownload);

        // Keep at most one completed setup in TEMP. It must outlive this process.
        var workspace = installed
            ? Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "KeyASIO"))
            : Directory.CreateTempSubdirectory("KeyAsioUpdate_");
        var download = Path.Combine(workspace.FullName, Path.GetRandomFileName());
        try
        {
            await DownloadAsync(asset, download, progress, cancellationToken).ConfigureAwait(false);
            if (!installed) progress.Report((SR.Update_Extracting, 100));
            var startInfo = await PrepareUpdateAsync(download, installed, AppContext.BaseDirectory, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!installed) progress.Report((SR.Update_Restarting, 100));
            using var updater = Process.Start(startInfo) ?? throw new InvalidOperationException("Update could not start.");
        }
        catch
        {
            if (installed) File.Delete(download);
            else workspace.Delete(recursive: true);
            throw;
        }
    }

    internal static bool IsInstalledDirectory(string directory, string? installLocation) =>
        !string.IsNullOrWhiteSpace(installLocation) &&
        string.Equals(Path.TrimEndingDirectorySeparator(directory), Path.TrimEndingDirectorySeparator(installLocation),
            StringComparison.OrdinalIgnoreCase);

    internal static ReleaseAsset? SelectAsset(Release release, string architecture, bool isSatori, bool installed)
    {
        var runtime = isSatori ? "satori" : "stock";
        var package = installed ? "setup.exe" : "portable.zip";
        var name = $"KeyAsio.Net-{release.TagName}-{architecture}-{runtime}-{package}";
        return release.Assets.FirstOrDefault(asset => string.Equals(asset.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task DownloadAsync(ReleaseAsset asset, string destination,
        IProgress<(string Status, double Percent)> progress, CancellationToken cancellationToken)
    {
        if (asset.Size <= 0) throw new InvalidDataException(SR.Update_NoSuitableDownload);
        progress.Report((SR.Update_Downloading, 0));
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        using var response = await client.GetAsync(asset.BrowserDownloadUrl,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        var timer = Stopwatch.StartNew();
        var buffer = new byte[81920];
        int count;
        while ((count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (output.Position + count > asset.Size) throw new InvalidDataException(SR.Update_NoSuitableDownload);
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            if (timer.ElapsedMilliseconds < 100) continue;
            progress.Report((SR.Update_Downloading, output.Position * 100d / asset.Size));
            timer.Restart();
        }

        if (output.Position != asset.Size) throw new InvalidDataException(SR.Update_NoSuitableDownload);
        progress.Report((SR.Update_Downloading, 100));
    }

    internal static async Task<ProcessStartInfo> PrepareUpdateAsync(string download, bool installed, string appDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = Path.GetDirectoryName(download)!;
        if (installed)
        {
            var setup = Path.Combine(workspace, "KeyASIO-setup.exe");
            File.Move(download, setup, overwrite: true);
            return new ProcessStartInfo(setup) { WorkingDirectory = workspace, UseShellExecute = false };
        }

        using (var archive = ZipFile.OpenRead(download))
        {
            if (archive.Entries is not [{ FullName: "KeyASIO.exe", Length: > 0 } entry])
                throw new InvalidDataException(SR.Update_NoSuitableDownload);
            await entry.ExtractToFileAsync(Path.Combine(workspace, "KeyASIO.exe"), cancellationToken)
                .ConfigureAwait(false);
        }

        File.Delete(download);
        var scriptPath = Path.Combine(workspace, "install.ps1");
        const string script = """
            param([int]$ProcessId, [string]$Destination)
            $ErrorActionPreference = 'Stop'
            try {
                $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
                if ($process) { $process.WaitForExit() }
                $target = Join-Path $Destination 'KeyASIO.exe'
                $staged = Join-Path $Destination ([IO.Path]::GetRandomFileName())
                $backup = "$staged.bak"
                [IO.File]::Copy((Join-Path $PSScriptRoot 'KeyASIO.exe'), $staged)
                [IO.File]::Replace($staged, $target, $backup)
                try {
                    $start = [Diagnostics.ProcessStartInfo]::new($target)
                    $start.WorkingDirectory = $Destination
                    $start.UseShellExecute = $false
                    [Diagnostics.Process]::Start($start).Dispose()
                } catch {
                    [IO.File]::Replace($backup, $target, $staged)
                    throw
                }
                [IO.File]::Delete($backup)
            } finally {
                if ($staged) { [IO.File]::Delete($staged) }
                if ((Split-Path $PSScriptRoot -Parent) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
                    (Split-Path $PSScriptRoot -Leaf) -like 'KeyAsioUpdate_*') {
                    Remove-Item -LiteralPath $PSScriptRoot -Recurse -Force
                }
            }
            """;
        await File.WriteAllTextAsync(scriptPath, script, cancellationToken).ConfigureAwait(false);

        return new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath,
                Environment.ProcessId.ToString(), Path.TrimEndingDirectorySeparator(appDirectory)
            },
            UseShellExecute = false,
            CreateNoWindow = true
        };
    }
}
