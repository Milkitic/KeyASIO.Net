using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders.Limiters;

public class DynamicLimiterProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private ISampleProvider? _currentLimiter;

    public DynamicLimiterProvider(ISampleProvider source, LimiterType initialType)
    {
        _source = source;
        UpdateLimiter(initialType);
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        // Keep a single limiter for this block without holding a lock across the entire mix.
        return (Volatile.Read(ref _currentLimiter) ?? _source).Read(buffer);
    }

    public void UpdateLimiter(LimiterType type)
    {
        Volatile.Write(ref _currentLimiter, CreateLimiterProvider(_source, type));
    }

    private static ISampleProvider? CreateLimiterProvider(ISampleProvider source, LimiterType limiterType)
    {
        return limiterType switch
        {
            LimiterType.Off => null,
            LimiterType.Peak => SamplePeakLimiter.FastPreset(source),
            LimiterType.Soft => new RationalSoftClipper(source),
            LimiterType.Hard => new HardClipper(source),
            _ => SamplePeakLimiter.FastPreset(source)
        };
    }
}
