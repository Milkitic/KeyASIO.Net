using System.Threading.Channels;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MemoryReadingTest;

internal static class StableTraceCommands
{
    public static async Task RecordAsync(string path, bool redactBeatmap)
    {
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        var writer = new StableTrace.Writer(output, redactBeatmap);
        var queue = Channel.CreateBounded<StableMemorySample>(new BoundedChannelOptions(8192)
        {
            SingleReader = true,
            SingleWriter = true
        });
        var drain = Task.Run(async () =>
        {
            await foreach (var sample in queue.Reader.ReadAllAsync()) writer.Write(sample);
        });
        using var services = AppBootstrapper.InitServices();
        var scan = new MemoryScan(services.GetRequiredService<ILogger<MemoryScan>>()) { CaptureDiagnostics = true };
        scan.MemoryReadObject.Sampled += sample =>
        {
            if (!queue.Writer.TryWrite(sample))
                queue.Writer.TryComplete(new IOException("Trace buffer full. Capture stopped to avoid missing polls."));
        };
        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.TrySetResult(); };
        Console.CancelKeyPress += cancel;
        try
        {
            scan.Start(50, 2);
            Console.WriteLine(redactBeatmap ? "Beatmap paths and hashes are hidden." : "Recording original beatmap paths and hashes.");
            Console.WriteLine("Recording stable gameplay. Press Ctrl+C to finish.");
            await Task.WhenAny(stop.Task, drain);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            await scan.StopAsync();
            queue.Writer.TryComplete();
            await drain;
        }
    }

    public static void Events(string path, string? mapPath = null)
    {
        using var input = File.OpenText(path);
        var timeline = new StableTimeline(Console.Out, mapPath);
        foreach (var sample in StableTrace.Read(input)) timeline.Step(sample);
        timeline.Finish();
    }

    public static void Replay(string path)
    {
        using var input = File.OpenText(path);
        var replay = new StableReplay();
        var ctx = replay.Context;
        int count = 0;
        bool imported = false;
        foreach (var sample in StableTrace.Read(input))
        {
            count++;
            if (sample.ReplayHeader != null)
            {
                imported = true;
                Console.WriteLine("Imported .osr. Game transitions and elapsed times are simulated. Live score and combo unavailable.");
            }
            var old = ctx.OsuStatus;
            var time = replay.Step(sample);
            Console.WriteLine($"{sample.AtMs,7}ms {replay.Decision,-22} raw={sample.RawStatus}/{sample.General?.StatusAfter} " +
                              $"{old} -> {ctx.OsuStatus} map={ctx.Beatmap.Filename} mods={ctx.PlayMods} " +
                              $"audio={sample.AudioTime} predicted={time} paused={ctx.IsAudioPaused} " +
                              $"retries={sample.General?.Retries} replay={ctx.IsReplay} " +
                              (imported ? "score=n/a combo=n/a errors=n/a " :
                                  $"score={ctx.Score} combo={ctx.Combo} errors={ctx.HitErrors.Index} ") +
                              $"hp={sample.Play?.Health} input={sample.Input?.Frames.Length} objects={sample.ObjectStarts?.Length}");
        }
        if (count == 0) throw new InvalidDataException("The trace contains no samples.");
    }
}
