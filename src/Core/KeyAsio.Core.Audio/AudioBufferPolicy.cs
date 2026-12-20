using System.Numerics;
using NAudio.Wave;

namespace KeyAsio.Core.Audio;

internal static class AudioBufferPolicy
{
    public static int? AsioFrames(DeviceDescription device, int minimum, int maximum, int granularity)
    {
        if (!device.UseMinimumLatency)
            return device.ForceASIOBufferSize == 0 ? null : device.ForceASIOBufferSize;

        if (minimum <= 0 || maximum < minimum) return null;
        // ASIO uses -1 for powers of two. Other step sizes start at the driver's minimum.
        long frames = granularity == -1 ? BitOperations.RoundUpToPowerOf2((uint)minimum) : minimum;
        return frames <= maximum ? (int)frames : null;
    }

    public static bool RequestMinimumPeriod(DeviceDescription device) =>
        device.UseMinimumLatency || device.Latency == 0;

    public static int WasapiMilliseconds(DeviceDescription device, long minimumPeriod = 0)
    {
        if (!RequestMinimumPeriod(device)) return device.Latency;

        // WithLowLatency chooses the engine period itself. The value here is only used
        // on standard shared-mode fallback. A zero timeout can spin the event loop.
        if (!device.IsExclusive) return 10;

        // IAudioClient reports 100 ns ticks. WasapiPlayer requests whole milliseconds.
        return minimumPeriod > 0
            ? (int)Math.Ceiling(minimumPeriod / (double)TimeSpan.TicksPerMillisecond)
            : 3;
    }

    /// <summary>
    /// Estimates a safe scratch-buffer capacity for a device callback. The extra headroom covers
    /// the integer millisecond precision exposed by <see cref="IWaveLatency.AverageLatency"/>.
    /// </summary>
    public static int RealtimePreallocationFrames(TimeSpan averageLatency, int sampleRate)
    {
        if (sampleRate <= 0 || averageLatency <= TimeSpan.Zero) return 0;

        int measuredFrames = (int)Math.Ceiling(averageLatency.TotalSeconds * sampleRate);
        int headroomFrames = (int)Math.Ceiling(sampleRate * 2d / 1000d);
        int minimumFrames = (int)Math.Ceiling(sampleRate * 20d / 1000d);
        return Math.Max(measuredFrames + headroomFrames, minimumFrames);
    }
}
