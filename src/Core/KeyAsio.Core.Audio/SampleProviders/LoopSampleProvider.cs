using KeyAsio.Core.Audio.Utils;
using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

public sealed class LoopSampleProvider : IRecyclableProvider, IPoolable
{
    private volatile bool _isPaused;

    public LoopSampleProvider()
    {
    }

    public LoopSampleProvider(CachedAudioProvider source)
    {
        Source = source;
    }

    public CachedAudioProvider? Source { get; set; }

    public bool EnableLooping { get; set; } = true;

    public bool IsPaused
    {
        get => _isPaused;
        set => _isPaused = value;
    }

    public WaveFormat WaveFormat => Source?.WaveFormat ?? throw new InvalidOperationException("Source not initialized");

    public ISampleProvider? ResetAndGetSource()
    {
        var child = Source;
        Reset();
        return child;
    }

    public int Read(Span<float> buffer)
    {
        if (buffer.IsEmpty) return 0;

        if (IsPaused)
        {
            buffer.Clear();
            return QueueMixingSampleProvider.SignalKeepAlive;
        }

        if (Source == null)
        {
            buffer.Clear();
            return buffer.Length;
        }

        int totalSamplesRead = 0;

        while (totalSamplesRead < buffer.Length)
        {
            int samplesRead = Source.Read(buffer[totalSamplesRead..]);

            if (samplesRead == 0)
            {
                if (!EnableLooping)
                {
                    break;
                }

                if (Source.PlayTime == TimeSpan.Zero)
                {
                    // Something wrong with the source stream
                    break;
                }

                // Begin loop
                Source.PlayTime = TimeSpan.Zero;
            }

            totalSamplesRead += samplesRead;
        }

        // In case of the edge case, clear the remaining buffer
        if (totalSamplesRead < buffer.Length)
        {
            buffer[totalSamplesRead..].Clear();
        }

        return totalSamplesRead;
    }

    public void Reset()
    {
        Source = null;
        EnableLooping = true;
        IsPaused = false;
    }

    public bool ExcludeFromPool { get; init; }
}
