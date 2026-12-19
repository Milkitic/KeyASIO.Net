using KeyAsio.Core.Audio.SampleProviders;
using NAudio.Wave;

namespace KeyAsio.UnitTests.Music;

public sealed class ContinuousFadeInOutSampleProviderTests
{
    [Fact]
    public void BeginFadeOut_DuringFadeIn_ContinuesFromCurrentGain()
    {
        var provider = new ContinuousFadeInOutSampleProvider(new ConstantSampleProvider(), initiallySilent: true);
        provider.BeginFadeIn(100);

        var fadeIn = new float[51];
        Assert.Equal(fadeIn.Length, provider.Read(fadeIn, 0, fadeIn.Length));

        provider.BeginFadeOut(100);
        var fadeOut = new float[3];
        Assert.Equal(fadeOut.Length, provider.Read(fadeOut, 0, fadeOut.Length));

        Assert.Equal(fadeIn[^1], fadeOut[0], precision: 5);
        Assert.True(fadeOut[1] < fadeOut[0]);
        Assert.True(fadeOut[2] < fadeOut[1]);
    }

    [Fact]
    public void BeginFadeIn_DuringFadeOut_ContinuesFromCurrentGain()
    {
        var provider = new ContinuousFadeInOutSampleProvider(new ConstantSampleProvider());
        provider.BeginFadeOut(100);

        var fadeOut = new float[51];
        Assert.Equal(fadeOut.Length, provider.Read(fadeOut, 0, fadeOut.Length));

        provider.BeginFadeIn(100);
        var fadeIn = new float[3];
        Assert.Equal(fadeIn.Length, provider.Read(fadeIn, 0, fadeIn.Length));

        Assert.Equal(fadeOut[^1], fadeIn[0], precision: 5);
        Assert.True(fadeIn[1] > fadeIn[0]);
        Assert.True(fadeIn[2] > fadeIn[1]);
    }

    private sealed class ConstantSampleProvider : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(1000, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Fill(buffer, 1f, offset, count);
            return count;
        }
    }
}
