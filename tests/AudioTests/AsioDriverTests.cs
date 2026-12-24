using KeyAsio.Asio;
using KeyAsio.Core.Audio;
using NAudio.Wave;
using NAudio.Wave.Asio;
using NAudioAsioFakeDriverTest;

namespace AudioTests;

// FakeAsioDriver has process-wide state. Keep its checks in the same xUnit collection.
public sealed class AsioDriverTests
{
    [Fact]
    public void UpstreamAsioDriverChecksPassWithoutHardware()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;
        var log = new List<string>();
        int failures = FakeAsioDriverChecks.Run(log.Add);
        Assert.True(failures == 0, string.Join(Environment.NewLine, log));
    }

    [Theory]
    [InlineData(true, 512, 64, 128)]
    [InlineData(false, 512, 512, 512)]
    [InlineData(false, 0, FakeAsioDriver.PreferredBufferSize, FakeAsioDriver.PreferredBufferSize)]
    public void PlaybackUsesCurrentLimitsAfterSampleRateChangeAndReset(
        bool minimum, int manualFrames, int expectedAtStart, int expectedAfterReset)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;

        var driver = new PlaybackDriver(new AsioDriver(FakeAsioDriver.Create()));
        try
        {
            var settings = new DeviceDescription
            {
                WavePlayerType = WavePlayerType.ASIO,
                UseMinimumLatency = minimum,
                ForceASIOBufferSize = (ushort)manualFrames
            };
            var source = new SilenceProvider(WaveFormat.CreateIeeeFloatWaveFormat(96000, 2));
            var options = AsioWavePlayer.CreatePlaybackOptions(driver, settings, source);

            // AsioDevice sets the rate after receiving the options. Simulate the new reported minimum.
            driver.SetSampleRate(source.WaveFormat.SampleRate);
            driver.Capabilities.BufferMinSize = 64;
            Assert.Equal(expectedAtStart, CreateBuffers());
            Assert.Equal(expectedAtStart, FakeAsioDriver.CreateBuffersSize);

            // Reinitialize replays the same options after DisposeBuffers refreshes capabilities.
            driver.DisposeBuffers();
            driver.Capabilities.BufferMinSize = 128;
            Assert.Equal(expectedAfterReset, CreateBuffers());
            Assert.Equal(expectedAfterReset, FakeAsioDriver.CreateBuffersSize);

            int CreateBuffers() => options.BufferSize is int frames
                ? driver.CreateBuffers(2, 0, frames)
                : driver.CreateBuffers(2, 0, useMaxBufferSize: false);
        }
        finally
        {
            driver.ReleaseDriver();
            FakeAsioDriver.Destroy();
        }
    }
}
