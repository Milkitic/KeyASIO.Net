using System.Runtime.Versioning;
using KeyAsio.Asio;
using NAudio.Wave;

namespace KeyAsio.Core.Audio;

/// <summary>Adapts the playback-only part of AsioDevice to the engine's IWavePlayer contract.</summary>
[SupportedOSPlatform("windows")]
public sealed class AsioWavePlayer : IWavePlayer
{
    private readonly DeviceDescription _settings;
    private bool _paused;

    internal AsioWavePlayer(DeviceDescription description)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("An STA thread is required to open the ASIO driver.");

        _settings = description;
        Device = AsioDevice.Open(description.DeviceId ?? throw new ArgumentException("Missing ASIO driver name."));
        Device.Stopped += OnDeviceStopped;
    }

    internal AsioDevice Device { get; }

    public int FramesPerBuffer => Device.FramesPerBuffer;
    public void ShowControlPanel() => Device.ShowControlPanel();

    public void Init(IWaveProvider waveProvider)
    {
        Device.InitPlayback(CreatePlaybackOptions(Device.UnderlyingDriver, _settings, waveProvider));
        OutputWaveFormat = waveProvider.WaveFormat;
    }

    internal static AsioPlaybackOptions CreatePlaybackOptions(
        PlaybackDriver driver, DeviceDescription settings, IWaveProvider source)
    {
        // NAudio snapshots BufferSize for every reset. Leave it unset so the driver selects it each time.
        driver.SelectBufferSize = caps =>
            AudioBufferPolicy.AsioFrames(settings, caps.BufferMinSize, caps.BufferMaxSize);
        return new AsioPlaybackOptions { Source = source };
    }

    internal DeviceDescription GetDescription(DeviceDescription description)
    {
        int samples = Device.OutputLatencySamples;
        return description with
        {
            AsioFramesPerBuffer = Device.FramesPerBuffer,
            AsioActualSamples = samples,
            AsioLatencyMs = samples * 1000d / OutputWaveFormat.SampleRate
        };
    }

    public WaveFormat OutputWaveFormat { get; private set; } = null!;
    public PlaybackState PlaybackState => Device.State == AsioDeviceState.Running
        ? PlaybackState.Playing
        : _paused ? PlaybackState.Paused : PlaybackState.Stopped;

    public float Volume
    {
        get => 1;
        set => throw new InvalidOperationException("Set the volume on the audio engine.");
    }

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    private void OnDeviceStopped(object? sender, StoppedEventArgs e) => PlaybackStopped?.Invoke(this, e);

    private void OnTemporaryStop(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null) OnDeviceStopped(sender, e);
    }

    // AsioDevice snapshots the handler before posting Stopped. Filter this stop even if
    // playback resumes before the posted callback runs, while still forwarding driver errors.
    private void StopTemporarily()
    {
        Device.Stopped -= OnDeviceStopped;
        Device.Stopped += OnTemporaryStop;
        try
        {
            Device.Stop();
        }
        finally
        {
            Device.Stopped -= OnTemporaryStop;
            Device.Stopped += OnDeviceStopped;
        }
    }

    internal void Reinitialize()
    {
        if (Device.State == AsioDeviceState.Running) StopTemporarily();
        Device.Reinitialize();
    }

    public void Play()
    {
        if (Device.State != AsioDeviceState.Running) Device.Start();
        _paused = false;
    }

    public void Pause()
    {
        if (Device.State != AsioDeviceState.Running) return;
        StopTemporarily();
        _paused = true;
    }

    public void Stop()
    {
        if (!_paused)
        {
            Device.Stop();
            return;
        }

        _paused = false;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Dispose() => Device.Dispose();
}
