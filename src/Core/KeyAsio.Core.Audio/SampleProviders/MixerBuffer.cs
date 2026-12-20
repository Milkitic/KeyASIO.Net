using System.Numerics.Tensors;
using NAudio.Utils;
using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

internal static class MixerBuffer
{
    public static Span<float> Prepare(ref float[] scratch, int inputs, int samples)
    {
        if (inputs < 2) return default;
        scratch = BufferHelpers.Ensure(scratch, samples);
        return scratch.AsSpan(0, samples);
    }

    // As in NAudio 3 MixingSampleProvider, add only the overlap and copy the new tail.
    // The first live input can write straight to the output, even for a single-source mix.
    public static int Mix(ISampleProvider source, Span<float> output, Span<float> scratch, ref int written)
    {
        if (written == 0)
        {
            int read = source.Read(output);
            if (read > 0) written = read;
            return read;
        }

        int samples = source.Read(scratch);
        if (samples <= 0) return samples;

        var src = scratch[..samples];
        var dest = output[..samples];
        if (samples <= written)
        {
            TensorPrimitives.Add(dest, src, dest);
        }
        else
        {
            TensorPrimitives.Add(dest[..written], src[..written], dest[..written]);
            src[written..].CopyTo(dest[written..]);
            written = samples;
        }

        return samples;
    }
}
