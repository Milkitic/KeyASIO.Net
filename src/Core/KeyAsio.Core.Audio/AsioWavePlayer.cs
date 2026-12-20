using System.Runtime.Versioning;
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
    }

    internal AsioDevice Device { get; }

    public int FramesPerBuffer => Device.FramesPerBuffer;
    public void ShowControlPanel() => Device.ShowControlPanel();

    public void Init(IWaveProvider waveProvider)
    {
        var caps = Device.Capabilities;
        Device.InitPlayback(new AsioPlaybackOptions
        {
            Source = waveProvider,
            BufferSize = AudioBufferPolicy.AsioFrames(_settings, caps.BufferMinSize, caps.BufferMaxSize,
                caps.BufferGranularity)
        });
        OutputWaveFormat = waveProvider.WaveFormat;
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

    public event EventHandler<StoppedEventArgs>? PlaybackStopped
    {
        add => Device.Stopped += value;
        remove => Device.Stopped -= value;
    }

    public void Play()
    {
        if (Device.State != AsioDeviceState.Running) Device.Start();
        _paused = false;
    }

    public void Pause()
    {
        if (Device.State != AsioDeviceState.Running) return;
        Device.Stop();
        _paused = true;
    }

    public void Stop()
    {
        Device.Stop();
        _paused = false;
    }

    public void Dispose() => Device.Dispose();
}
