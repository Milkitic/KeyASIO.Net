using System;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using NAudio.Wave;
using NAudio.Wave.Asio;
using Upstream = NAudio.Wave.Asio.AsioSampleConvertor;

namespace KeyAsio.Asio;

// AsioDevice and AsioOut select once during Init. Retain NAudio's callback signature,
// generic converters and validation, specializing only the engine's stereo float path.
internal sealed class StereoSampleConverter : Upstream
{
    public new static SampleConvertor SelectSampleConvertor(WaveFormat waveFormat, AsioSampleType asioType)
    {
        if (Avx2.IsSupported && waveFormat is { Channels: 2, BitsPerSample: 32, Encoding: WaveFormatEncoding.IeeeFloat })
        {
            switch (asioType)
            {
                case AsioSampleType.Float32LSB: return ToFloat;
                case AsioSampleType.Int32LSB: return ToInt32;
                case AsioSampleType.Int16LSB: return ToInt16;
            }
        }

        return Upstream.SelectSampleConvertor(waveFormat, asioType);
    }

    private static unsafe Vector256<float> Split(float* input) =>
        Vector256.Shuffle(Vector256.Load(input), Vector256.Create(0, 2, 4, 6, 1, 3, 5, 7));

    private static unsafe void ToFloat(IntPtr input, IntPtr[] outputs, int channels, int frames)
    {
        var src = (float*)input;
        var left = (float*)outputs[0];
        var right = (float*)outputs[1];
        int i = 0;
        for (; i <= frames - 4; i += 4)
        {
            var split = Split(src + 2 * i);
            split.GetLower().Store(left + i);
            split.GetUpper().Store(right + i);
        }

        for (; i < frames; i++)
        {
            left[i] = src[2 * i];
            right[i] = src[2 * i + 1];
        }
    }

    // Match NAudio's double scaling and truncation, including full scale (+1f) and NaN.
    private static Vector128<int> Quantize(Vector128<float> values, double scale)
    {
        values = Vector128.Equals(values, values) & values;
        values = Vector128.Clamp(values, Vector128.Create(-1f), Vector128.Create(1f));
        return Avx.ConvertToVector128Int32WithTruncation(Avx.ConvertToVector256Double(values) * scale);
    }

    private static unsafe void ToInt32(IntPtr input, IntPtr[] outputs, int channels, int frames)
    {
        var src = (float*)input;
        var left = (int*)outputs[0];
        var right = (int*)outputs[1];
        int i = 0;
        for (; i <= frames - 4; i += 4)
        {
            var split = Split(src + 2 * i);
            Quantize(split.GetLower(), int.MaxValue).Store(left + i);
            Quantize(split.GetUpper(), int.MaxValue).Store(right + i);
        }

        for (; i < frames; i++)
        {
            left[i] = (int)(Math.Clamp((double)src[2 * i], -1, 1) * int.MaxValue);
            right[i] = (int)(Math.Clamp((double)src[2 * i + 1], -1, 1) * int.MaxValue);
        }
    }

    private static unsafe void ToInt16(IntPtr input, IntPtr[] outputs, int channels, int frames)
    {
        var src = (float*)input;
        var left = (short*)outputs[0];
        var right = (short*)outputs[1];
        int i = 0;
        for (; i <= frames - 4; i += 4)
        {
            var split = Split(src + 2 * i);
            var packed = Sse2.PackSignedSaturate(
                Quantize(split.GetLower(), short.MaxValue), Quantize(split.GetUpper(), short.MaxValue));
            packed.GetLower().Store(left + i);
            packed.GetUpper().Store(right + i);
        }

        for (; i < frames; i++)
        {
            left[i] = (short)(Math.Clamp((double)src[2 * i], -1, 1) * short.MaxValue);
            right[i] = (short)(Math.Clamp((double)src[2 * i + 1], -1, 1) * short.MaxValue);
        }
    }
}
