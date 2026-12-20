using KeyAsio.Core.Audio;
using Moq;
using NAudio.Wave;

namespace KeyAsio.UnitTests;

public sealed class AudioEngineDeviceTests
{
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
