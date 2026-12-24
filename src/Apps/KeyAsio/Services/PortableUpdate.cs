using System.Diagnostics;
using KeyAsio.Lang;

namespace KeyAsio.Services;

internal static class PortableUpdate
{
    private const string Apply = "--apply-update";
    private const string Cleanup = "--cleanup-update";
    private const string Prefix = "KeyAsioUpdate_";

    private static string Workspace(Guid id) => Path.Combine(Path.GetTempPath(), $"{Prefix}{id:N}");

    internal static DirectoryInfo CreateWorkspace() => Directory.CreateDirectory(Workspace(Guid.NewGuid()));

    internal static ProcessStartInfo CreateStartInfo(string executable) => new(executable)
    {
        ArgumentList = { Apply, Environment.ProcessId.ToString() },
        WorkingDirectory = Path.GetDirectoryName(executable)!,
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        CreateNoWindow = true
    };

    // Keep the UI alive until the new single-file host has started and staged a local replacement.
    internal static async Task StartAsync(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        using var helper = Process.Start(start) ?? throw new InvalidOperationException("Update could not start.");
        try
        {
            var status = await helper.StandardOutput.ReadLineAsync()
                .WaitAsync(TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            if (status != "ready") throw new IOException(status ?? "The updater exited before it was ready.");
            cancellationToken.ThrowIfCancellationRequested();
            await helper.StandardInput.WriteLineAsync("apply").ConfigureAwait(false);
        }
        catch
        {
            // Closing stdin cancels the handoff, including when the helper is still copying.
            helper.StandardInput.Close();
            if (!helper.WaitForExit(5000))
            {
                helper.Kill();
                await helper.WaitForExitAsync().ConfigureAwait(false);
            }
            throw;
        }
    }

    // This must run before configuration, the single-instance mutex and the UI host.
    internal static bool HandleCommand(string[] args)
    {
        if (args is [Cleanup, var token] && Guid.TryParseExact(token, "N", out var id))
        {
            RemoveWorkspace(id);
            return false;
        }

        if (args is not [Apply, ..]) return false;
        Environment.ExitCode = 1;
        if (args is not [_, var value] || !int.TryParse(value, out var pid) || pid <= 0 ||
            pid == Environment.ProcessId || !Console.IsInputRedirected || !Console.IsOutputRedirected)
            return true;

        var committed = false;
        try
        {
            var source = Environment.ProcessPath!;
            var folder = new DirectoryInfo(AppContext.BaseDirectory).Name;
            if (!folder.StartsWith(Prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(folder[Prefix.Length..], "N", out var updateId) ||
                !string.Equals(source, Path.Combine(Workspace(updateId), "KeyASIO.exe"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid update workspace.");

            // Derive the destination from the live process, never from a path supplied on the command line.
            using var parent = Process.GetProcessById(pid);
            var target = parent.MainModule?.FileName;
            if (target == null || !string.Equals(Path.GetFileName(target), "KeyASIO.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid update target.");

            var staged = Path.Combine(Path.GetDirectoryName(target)!, $".KeyASIO-{updateId:N}.tmp");
            try
            {
                File.Copy(source, staged);
                Console.WriteLine("ready");
                if (Console.ReadLine() != "apply") return true;
                committed = true;
                if (!parent.WaitForExit(60000)) throw new TimeoutException("KeyASIO did not exit in time.");
                ReplaceAndRestart(staged, target, updateId);
                Environment.ExitCode = 0;
            }
            finally
            {
                File.Delete(staged);
            }
        }
        catch (Exception error)
        {
            if (!committed) Console.WriteLine(error.Message);
            else if (OperatingSystem.IsWindows()) MessageBox.Error(string.Format(SR.Update_Failed, error.Message));
        }

        return true;
    }

    internal static void ReplaceAndRestart(string staged, string target, Guid updateId)
    {
        var backup = staged + ".bak";
        File.Replace(staged, target, backup);
        try
        {
            var start = new ProcessStartInfo(target)
            {
                ArgumentList = { Cleanup, updateId.ToString("N") },
                WorkingDirectory = Path.GetDirectoryName(target)!,
                UseShellExecute = false
            };
            using var app = Process.Start(start) ?? throw new InvalidOperationException("KeyASIO could not restart.");
        }
        catch
        {
            File.Replace(backup, target, null);
            throw;
        }

        File.Delete(backup);
    }

    private static void RemoveWorkspace(Guid id)
    {
        // The temporary EXE stays locked until the helper exits. Never delete unrelated files.
        var directory = Workspace(id);
        for (var attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                File.Delete(Path.Combine(directory, "KeyASIO.exe"));
                Directory.Delete(directory);
                return;
            }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
