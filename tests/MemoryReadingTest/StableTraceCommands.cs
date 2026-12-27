using System.Threading.Channels;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace MemoryReadingTest;

internal static class StableTraceCommands
{
    public static async Task RecordAsync(string path)
    {
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        var writer = new StableTrace.Writer(output);
        var queue = Channel.CreateBounded<StableMemorySample>(new BoundedChannelOptions(8192)
        {
            SingleReader = true,
            SingleWriter = true
        });
        var drain = Task.Run(async () =>
        {
            await foreach (var sample in queue.Reader.ReadAllAsync()) writer.Write(sample);
        });
        var scan = AppBootstrapper.InitServices().GetRequiredService<MemoryScan>();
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
            Console.WriteLine("Recording stable polls. Press Ctrl+C to finish.");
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

    public static void Replay(string path)
    {
        using var input = File.OpenText(path);
        var replay = new StableReplay();
        var ctx = replay.Context;
        int count = 0;
        foreach (var sample in StableTrace.Read(input))
        {
            count++;
            var old = ctx.OsuStatus;
            var time = replay.Step(sample);
            Console.WriteLine($"{sample.AtMs,7}ms {replay.Decision,-22} raw={sample.RawStatus}/{sample.General?.StatusAfter} " +
                              $"{old} -> {ctx.OsuStatus} map={ctx.Beatmap.Filename} mods={ctx.PlayMods} " +
                              $"audio={sample.AudioTime} predicted={time} paused={ctx.IsAudioPaused} " +
                              $"retries={sample.General?.Retries} replay={ctx.IsReplay} " +
                              $"score={ctx.Score} combo={ctx.Combo} errors={ctx.HitErrors.Index}");
        }
        if (count == 0) throw new InvalidDataException("The trace contains no samples.");
    }
}
