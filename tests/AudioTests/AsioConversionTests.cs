using System.Runtime.InteropServices;
using KeyAsio.Asio;
using NAudio.Wave;
using NAudio.Wave.Asio;

namespace AudioTests;

public sealed class AsioConversionTests
{
    [Fact]
    public void UpstreamAsioDriverChecksPassWithoutHardware()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;
        var log = new List<string>();
        int failures = NAudioAsioFakeDriverTest.FakeAsioDriverChecks.Run(log.Add);
        Assert.True(failures == 0, string.Join(Environment.NewLine, log));
    }

    [Theory]
    [InlineData(AsioSampleType.Int16LSB)]
    [InlineData(AsioSampleType.Int32LSB)]
    [InlineData(AsioSampleType.Float32LSB)]
    [InlineData(AsioSampleType.Int24LSB)]
    public void StereoConversionMatchesReleaseIncludingClippingAndTails(AsioSampleType type)
    {
        if (!OperatingSystem.IsWindows()) return;
        var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var reference = AsioSampleConvertor.SelectSampleConvertor(format, type);
        var converter = StereoSampleConverter.SelectSampleConvertor(format, type);

        var random = new Random(42);
        float[] input = new float[2 * 257];
        for (int i = 0; i < input.Length; i++) input[i] = random.NextSingle() * 2.5f - 1.25f;
        float[] edges = [1, -1, 0.5f, -0.5f, -2, 2, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0];
        edges.CopyTo(input, 0);

        foreach (int frames in new[] { 0, 1, 3, 4, 5, 7, 8, 127, 256, 257 })
        {
            var expected = Convert(reference, input, frames);
            var actual = Convert(converter, input, frames);
            Assert.Equal(expected.Left, actual.Left);
            Assert.Equal(expected.Right, actual.Right);
        }
    }

    [Fact]
    public void OtherInputFormatsUseTheOriginalConverters()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var format in new[] { new WaveFormat(44100, 16, 2), WaveFormat.CreateIeeeFloatWaveFormat(44100, 6) })
        {
            Assert.Equal(AsioSampleConvertor.SelectSampleConvertor(format, AsioSampleType.Int32LSB),
                StereoSampleConverter.SelectSampleConvertor(format, AsioSampleType.Int32LSB));
        }
    }

    private static (byte[] Left, byte[] Right) Convert(AsioSampleConvertor.SampleConvertor convert, float[] input, int frames)
    {
        byte[] left = new byte[input.Length * 2 + 8];
        byte[] right = new byte[left.Length];
        left.AsSpan().Fill(0x11);
        right.AsSpan().Fill(0x22);
        var source = GCHandle.Alloc(input, GCHandleType.Pinned);
        var first = GCHandle.Alloc(left, GCHandleType.Pinned);
        var second = GCHandle.Alloc(right, GCHandleType.Pinned);
        try
        {
            convert(source.AddrOfPinnedObject(), [first.AddrOfPinnedObject(), second.AddrOfPinnedObject()], 2, frames);
            return (left, right);
        }
        finally
        {
            second.Free();
            first.Free();
            source.Free();
        }
    }
}
