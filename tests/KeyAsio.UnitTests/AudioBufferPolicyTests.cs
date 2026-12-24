using Avalonia.Headless.XUnit;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Serialization;
using KeyAsio.Core.Audio;
using KeyAsio.Services;
using KeyAsio.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NAudio.Wave;

namespace KeyAsio.UnitTests;

public sealed class AudioBufferPolicyTests
{
    [Theory]
    [InlineData(32, 2048, 32)]
    [InlineData(48, 512, 48)]
    [InlineData(96, 96, 96)]
    [InlineData(48, 50, 48)]
    [InlineData(0, 256, null)]
    [InlineData(256, 128, null)]
    public void MinimumAsioBufferHonorsDriverLimits(int min, int max, int? expected)
    {
        var device = new DeviceDescription
        {
            WavePlayerType = WavePlayerType.ASIO,
            UseMinimumLatency = true,
            ForceASIOBufferSize = 128
        };
        Assert.Equal(expected, AudioBufferPolicy.AsioFrames(device, min, max));
        Assert.Equal(128, AudioBufferPolicy.AsioFrames(device with { UseMinimumLatency = false }, min, max));
        Assert.Null(AudioBufferPolicy.AsioFrames(new DeviceDescription(), min, max));
    }

    [Theory]
    [InlineData(false, false, 0, 30000, 10)]
    [InlineData(false, false, 24, 30000, 24)]
    [InlineData(false, true, 24, 30000, 10)]
    [InlineData(true, true, 20, 30001, 4)]
    [InlineData(true, true, 20, 30000, 3)]
    [InlineData(true, true, 20, 0, 3)]
    [InlineData(true, false, 0, 10000, 1)]
    [InlineData(true, false, 7, 30000, 7)]
    public void WasapiUsesWholeMillisecondsWithoutZeroTimeout(bool exclusive, bool automatic,
        int target, long period, int expected)
    {
        var device = DeviceDescription.WasapiDefault with
        {
            Latency = target, UseMinimumLatency = automatic, IsExclusive = exclusive
        };
        Assert.Equal(expected, AudioBufferPolicy.WasapiMilliseconds(device, period));
        Assert.Equal(automatic || target == 0, AudioBufferPolicy.RequestMinimumPeriod(device));
    }

    [Theory]
    [InlineData(2, 48000, 960)]
    [InlineData(10, 44100, 882)]
    [InlineData(200, 44100, 8909)]
    public void RealtimePreallocationAddsHeadroomBeforeTheCallback(int latencyMs, int sampleRate,
        int expectedFrames)
    {
        Assert.Equal(expectedFrames,
            AudioBufferPolicy.RealtimePreallocationFrames(TimeSpan.FromMilliseconds(latencyMs), sampleRate));
    }

    [Fact]
    public void DeviceComparisonDistinguishesOptionsAndIgnoresRuntimeFeedback()
    {
        var device = DeviceDescription.WasapiDefault;
        Assert.False(DeviceComparer.AreSettingsEqual(device, device with { UseMinimumLatency = true }));
        Assert.False(DeviceComparer.AreSettingsEqual(device, device with { WasapiRawMode = true }));
        Assert.True(DeviceComparer.AreSettingsEqual(device, device with { WasapiLowLatencyActive = true, WasapiLatencyMs = 5 }));
        var asio = new DeviceDescription { WavePlayerType = WavePlayerType.ASIO };
        Assert.False(DeviceComparer.AreSettingsEqual(asio, asio with { UseMinimumLatency = true }));
        Assert.True(DeviceComparer.AreSettingsEqual(asio, asio with { AsioFramesPerBuffer = 64, AsioActualSamples = 96 }));
    }

    [Fact]
    public void ExistingYamlKeepsManualSettingsAndRoundTripsNewOptions()
    {
        var converter = MyYamlConfigurationConverter.Instance;
        var settings = (AppSettings)converter.DeserializeSettings("""
            audio:
              sampleRate: 48000
              playbackDevice:
                wavePlayerType: WASAPI
                latency: 17
            """, typeof(AppSettings));
        var device = Assert.IsType<DeviceDescription>(settings.Audio.PlaybackDevice);
        Assert.False(device.UseMinimumLatency);
        Assert.False(device.WasapiRawMode);
        settings.Audio.PlaybackDevice = device with { UseMinimumLatency = true, WasapiRawMode = true };
        string yaml = converter.SerializeSettings(settings);
        Assert.DoesNotContain("wasapiLatencyMs", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("wasapiLowLatencyActive", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("friendlyName", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("asioFramesPerBuffer", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("asioActualSamples", yaml, StringComparison.OrdinalIgnoreCase);
        string yamlBeforeRuntime = yaml;
        var saved = (AppSettings)converter.DeserializeSettings(yaml, typeof(AppSettings));
        Assert.True(saved.Audio.PlaybackDevice is { UseMinimumLatency: true, WasapiRawMode: true, Latency: 17 });
        Assert.Equal(48000, saved.Audio.SampleRate);
        Assert.True(yamlBeforeRuntime.Contains("useMinimumLatency", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task SampleRateSelectionFollowsWholeMillisecondsAndTheActiveDevice()
    {
        var device = DeviceDescription.WasapiDefault;
        var other = device with { DeviceId = "other" };
        var settings = new AppSettings();
        settings.Audio.PlaybackDevice = device with { Latency = 15 };
        settings.Audio.SampleRate = 44100;
        var manager = new Mock<IAudioDeviceManager>();
        manager.Setup(m => m.GetCachedAvailableDevicesAsync()).ReturnsAsync([device, other]);
        var engine = new Mock<IPlaybackEngine>();
        var operations = new Mock<IAudioDeviceOperationCoordinator>();
        var fallback = device with { WasapiLowLatencyUnavailableReason = "IAudioClient3 unavailable" };
        operations.Setup(m => m.ApplyAsync(device, 44100, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                engine.SetupGet(e => e.CurrentDeviceDescription).Returns(fallback);
                engine.Raise(e => e.DeviceStarted += null, fallback);
            })
            .ReturnsAsync(new AudioDeviceOperationResult(true, fallback));
        var vm = new AudioSettingsViewModel(NullLogger<AudioSettingsViewModel>.Instance, settings,
            manager.Object, engine.Object, operations.Object);
        var states = new List<bool>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.UsesMixRate)) states.Add(vm.UsesMixRate);
        };

        vm.TargetBufferSize = 0.5;
        vm.TargetBufferSize = 1;
        vm.TargetBufferSize = 0;
        Assert.Equal([true, false, true], states);
        await vm.ApplyAudioSettings();
        Assert.False(vm.UsesMixRate);
        Assert.False(states[^1]);
        Assert.False(vm.HasUnsavedAudioChanges);
        Assert.Null(vm.FallbackMixRateDisplay);

        engine.SetupGet(e => e.SourceWaveFormat).Returns(new WaveFormat(44100, 2));
        engine.SetupGet(e => e.EngineWaveFormat).Returns(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
        Assert.Contains("48000 Hz", vm.FallbackMixRateDisplay);
        Assert.False(vm.UsesMixRate);

        var active = device with { WasapiLowLatencyActive = true };
        engine.SetupGet(e => e.CurrentDeviceDescription).Returns(active);
        engine.Raise(e => e.DeviceStarted += null, active);
        Assert.True(states[^1]);
        Assert.Null(vm.FallbackMixRateDisplay);
        Assert.Contains("48000 Hz", vm.MixRateDisplay);
        vm.SelectedAudioDevice = other;
        Assert.True(vm.UsesMixRate);
        Assert.DoesNotContain("48000 Hz", vm.MixRateDisplay);
        Assert.Equal(44100, vm.SelectedSampleRate);
    }

    [AvaloniaFact]
    public async Task SettingsPreviewAndApplyUseTheSameDeviceOptions()
    {
        var manager = new Mock<IAudioDeviceManager>();
        var operations = new Mock<IAudioDeviceOperationCoordinator>();
        var settings = new AppSettings();
        settings.Audio.PlaybackDevice = DeviceDescription.WasapiDefault with { Latency = 15 };
        settings.Audio.SampleRate = 48000;
        manager.Setup(m => m.GetCachedAvailableDevicesAsync()).ReturnsAsync([DeviceDescription.WasapiDefault]);
        operations.Setup(m => m.ApplyAsync(It.IsAny<DeviceDescription>(), 48000, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AudioDeviceOperationResult(true, settings.Audio.PlaybackDevice));
        var vm = new AudioSettingsViewModel(NullLogger<AudioSettingsViewModel>.Instance, settings,
            manager.Object, Mock.Of<IPlaybackEngine>(), operations.Object);
        Assert.False(vm.HasUnsavedAudioChanges);
        vm.UseMinimumLatency = true;
        Assert.True(vm.HasUnsavedAudioChanges);
        Assert.True(vm.UsesMixRate);
        vm.IsExclusiveMode = true;
        Assert.False(vm.UsesMixRate);
        vm.IsExclusiveMode = false;
        vm.WasapiRawMode = true;
        await vm.ApplyAudioSettings();
        operations.Verify(m => m.ApplyAsync(It.Is<DeviceDescription>(d =>
            d.UseMinimumLatency && d.WasapiRawMode && !d.IsExclusive && d.Latency == 15),
            48000, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(vm.HasUnsavedAudioChanges);
        vm.UseMinimumLatency = false;
        Assert.Equal(15, vm.TargetBufferSize);
        Assert.True(vm.HasUnsavedAudioChanges);
    }
}
