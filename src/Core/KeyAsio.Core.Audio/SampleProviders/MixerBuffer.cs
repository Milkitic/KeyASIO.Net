using System.Numerics.Tensors;
using NAudio.Utils;
using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

internal static class MixerBuffer
{
    // As in NAudio 3 MixingSampleProvider, add only the overlap and copy the new tail.
    // The first live input can write straight to the output, even for a single-source mix.
    public static int Mix(ISampleProvider source, Span<float> output, ref float[] scratch, ref int written)
    {
        if (written == 0)
        {
            int read = source.Read(output);
            if (read > 0) written = read;
            return read;
        }

        scratch = BufferHelpers.Ensure(scratch, output.Length);
        int samples = source.Read(scratch.AsSpan(0, output.Length));
        if (samples <= 0) return samples;

        int overlap = Math.Min(written, samples);
        TensorPrimitives.Add(output[..overlap], scratch.AsSpan(0, overlap), output[..overlap]);
        if (samples > written)
        {
            scratch.AsSpan(written, samples - written).CopyTo(output[written..]);
            written = samples;
        }

        return samples;
    }
}
