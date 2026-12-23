using KeyAsio.Core.Audio;
using Moq;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace KeyAsio.UnitTests;

public sealed class AudioEngineDeviceTests
{
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, "Raw mode requires IAudioClient2, which this device does not support.")]
    [InlineData(true, "Setting client properties requires IAudioClient2, which this device does not support.")]
    [InlineData(false, "Device unavailable")]
    public void OnlyRawModeRejectionRetriesOnAFreshClient(bool rawUnsupported, string? message)
    {
        if (!OperatingSystem.IsWindows()) return;

        var settings = DeviceDescription.WasapiDefault with
        {
            DeviceId = "selected", UseMinimumLatency = true, WasapiRawMode = true, Latency = 12
        };
        var fallback = settings with { WasapiRawMode = false };
        Exception error = message != null
            ? new InvalidOperationException(message)
            : new CoreAudioException(rawUnsupported
                ? AudioClientErrorCode.RawModeUnsupported
                : AudioClientErrorCode.DeviceInvalidated);
        var manager = new Mock<IAudioDeviceManager>();
        var first = new Mock<IWavePlayer>();
        first.Setup(p => p.Init(It.IsAny<IWaveProvider>())).Throws(error);
        var second = new Mock<IWavePlayer>();
        manager.Setup(m => m.CreateDevice(settings, It.IsAny<SynchronizationContext>())).Returns((first.Object, settings));
        manager.Setup(m => m.CreateDevice(fallback, It.IsAny<SynchronizationContext>())).Returns((second.Object, fallback));
        using var engine = new AudioEngine(manager.Object);

        if (rawUnsupported)
        {
            engine.StartDevice(settings);
            Assert.Same(second.Object, engine.CurrentDevice);
            Assert.True(engine.CurrentDeviceDescription is
                { WasapiRawMode: true, WasapiRawModeUnavailable: true, UseMinimumLatency: true });
            Assert.True(DeviceComparer.AreSettingsEqual(settings, engine.CurrentDeviceDescription));
            second.Verify(p => p.Play(), Times.Once);
        }
        else
        {
            Assert.Same(error, Assert.Throws(error.GetType(), () => engine.StartDevice(settings)));
            Assert.Null(engine.CurrentDevice);
            manager.Verify(m => m.CreateDevice(fallback, It.IsAny<SynchronizationContext>()), Times.Never);
        }

        first.Verify(p => p.Dispose(), Times.Once);
    }

    [Fact]
    public void CannotRestartAnEngineBeingDisposed()
    {
        if (!OperatingSystem.IsWindows()) return;

        var manager = new Mock<IAudioDeviceManager>();
        var player = new Mock<IWavePlayer>();
        var settings = DeviceDescription.WasapiDefault;
        manager.Setup(m => m.CreateDevice(settings, It.IsAny<SynchronizationContext>())).Returns((player.Object, settings));
        using var engine = new AudioEngine(manager.Object);
        engine.StartDevice(settings);
        engine.DeviceStopped += () => Assert.Throws<ObjectDisposedException>(() => engine.StartDevice(settings));
        engine.Dispose();

        Assert.Null(engine.CurrentDevice);
        Assert.Throws<ObjectDisposedException>(() => engine.StartDevice(settings));
        player.Verify(p => p.Dispose(), Times.Once);
    }

    [Fact]
    public async Task BackgroundStartPropagatesInitFailureAndReusesStaOnRetry()
    {
        if (!OperatingSystem.IsWindows()) return;

        var failure = new InvalidOperationException("Device unavailable");
        Thread? initThread = null;
        var failed = new Mock<IWavePlayer>();
        failed.Setup(p => p.Init(It.IsAny<IWaveProvider>()))
            .Callback(() => initThread = Thread.CurrentThread)
            .Throws(failure);
        var retry = new Mock<IWavePlayer>();
        retry.Setup(p => p.Init(It.IsAny<IWaveProvider>()))
            .Callback(() => Assert.Same(initThread, Thread.CurrentThread));
        var device = DeviceDescription.WasapiDefault;
        var manager = new Mock<IAudioDeviceManager>();
        manager.SetupSequence(m => m.CreateDevice(device, It.IsAny<SynchronizationContext>()))
            .Returns((failed.Object, device))
            .Returns((retry.Object, device));

        var cancellation = TestContext.Current.CancellationToken;
        await Task.Run(() =>
        {
            using var engine = new AudioEngine(manager.Object);
            Exception? reported = null;
            engine.DeviceError += error => reported = error;
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => engine.StartDevice(device)));
            Assert.Same(failure, reported);
            Assert.Null(engine.CurrentDevice);
            failed.Verify(p => p.Dispose(), Times.Once);
            failed.Verify(p => p.Play(), Times.Never);

            engine.StartDevice(device);
            Assert.Same(retry.Object, engine.CurrentDevice);
            retry.Verify(p => p.Init(It.IsAny<IWaveProvider>()), Times.Once);
            retry.Verify(p => p.Play(), Times.Once);
            Assert.Equal(ApartmentState.STA, initThread?.GetApartmentState());
        }, cancellation).WaitAsync(TimeSpan.FromSeconds(10), cancellation);

        Assert.False(initThread!.IsAlive);
        retry.Verify(p => p.Dispose(), Times.Once);
    }
}
