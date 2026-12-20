using System.Numerics.Tensors;
using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders.Limiters;

/// <summary>
/// A hard clipping limiter that chops off signals exceeding the ceiling.
/// </summary>
/// <remarks>
/// This is the most basic form of limiting.
/// Pros: Zero CPU usage, Zero latency, Perfectly transparent below threshold.
/// Cons: Introduces harsh digital distortion (aliasing) when limiting occurs.
/// Best used as a safety net where limiting is rarely expected to happen.
/// </remarks>
public sealed class HardClipper : LimiterBase
{
    private float _ceiling = 1.0f;

    public HardClipper(ISampleProvider source, float ceiling = 0.99f) : base(source)
    {
        Ceiling = ceiling;
    }

    public float Ceiling
    {
        get => _ceiling;
        set => _ceiling = Math.Clamp(value, 0.1f, 1.0f);
    }

    protected override void Process(Span<float> buffer)
    {
        float ceiling = _ceiling;
        TensorPrimitives.Clamp(buffer, -ceiling, ceiling, buffer);
    }
}
