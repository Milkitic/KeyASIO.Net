using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders.Limiters;

/// <summary>
/// Base class for limiter implementations.
/// Handles the common ISampleProvider boilerplate.
/// </summary>
public abstract class LimiterBase : ISampleProvider
{
    protected readonly ISampleProvider Source;

    protected LimiterBase(ISampleProvider source)
    {
        Source = source;
    }

    public WaveFormat WaveFormat => Source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        int samplesRead = Source.Read(buffer);
        if (samplesRead <= 0) return samplesRead;

        Process(buffer[..samplesRead]);
        return samplesRead;
    }

    /// <summary>
    /// Processes the audio buffer in-place.
    /// </summary>
    /// <param name="buffer">The buffer containing audio samples.</param>
    protected abstract void Process(Span<float> buffer);
}
