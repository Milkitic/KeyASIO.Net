using System.Diagnostics;
using KeyAsio.Services;

namespace KeyAsio.PublishTests;

internal static class PortableUpdateChecks
{
    // Exercise the actual trimmed WinExe up to the commit point without launching the desktop UI.
    public static void CheckHandoff(string executable)
    {
        var app = Directory.CreateTempSubdirectory("KeyASIO portable test ");
        var workspace = PortableUpdate.CreateWorkspace();
        try
        {
            var target = Path.Combine(app.FullName, "KeyASIO.exe");
            var source = Path.Combine(workspace.FullName, "KeyASIO.exe");
            File.Copy(Environment.ProcessPath!, target);
            File.Copy(executable, source);
            using var original = Process.Start(new ProcessStartInfo(target)
            {
                ArgumentList = { "--wait-for-update-test" },
                WorkingDirectory = app.FullName,
                UseShellExecute = false,
                RedirectStandardInput = true,
                CreateNoWindow = true
            })!;
            try
            {
                var start = PortableUpdate.CreateStartInfo(source);
                start.ArgumentList[1] = original.Id.ToString();
                using var helper = Process.Start(start)!;
                try
                {
                    var status = helper.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60))
                        .GetAwaiter().GetResult();
                    if (status != "ready" || app.GetFiles("*.tmp") is not [var staged] ||
                        staged.Length != new FileInfo(source).Length)
                        throw new InvalidDataException($"Portable handoff failed. Helper response was '{status}'.");
                }
                finally
                {
                    CloseInputAndWait(helper);
                }

                if (original.HasExited || app.GetFiles().Length != 1 || !File.Exists(target))
                    throw new InvalidDataException("Canceling the update disturbed the running application.");
            }
            finally
            {
                CloseInputAndWait(original);
            }
            Console.WriteLine("Portable update staging and cancellation passed.");
        }
        finally
        {
            workspace.Delete(recursive: true);
            app.Delete(recursive: true);
        }
    }

    private static void CloseInputAndWait(Process process)
    {
        process.StandardInput.Close();
        if (process.WaitForExit(10000)) return;
        process.Kill();
        process.WaitForExit();
        throw new TimeoutException("Update test process did not exit.");
    }
}
