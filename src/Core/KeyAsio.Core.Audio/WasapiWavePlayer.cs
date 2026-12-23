using System.Runtime.Versioning;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace KeyAsio.Core.Audio;

/// <summary>NAudio borrows the endpoint for client recreation throughout the player's lifetime.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WasapiWavePlayer(WasapiPlayer player, MMDevice endpoint)
    : IWavePlayer, IWaveLatency, IWavePosition, IAsyncDisposable
{
    private MMDevice? _endpoint = endpoint;
    internal WasapiPlayer Player { get; } = player;

    public WaveFormat OutputWaveFormat => Player.OutputWaveFormat;
    public PlaybackState PlaybackState => Player.PlaybackState;
    public TimeSpan AverageLatency => Player.AverageLatency;
    public TimeSpan CurrentLatency => Player.CurrentLatency;
    public long GetPosition() => Player.GetPosition();
    public float Volume
    {
        get => Player.Volume;
        set => Player.Volume = value;
    }

    public event EventHandler<StoppedEventArgs>? PlaybackStopped
    {
        add => Player.PlaybackStopped += value;
        remove => Player.PlaybackStopped -= value;
    }

    public void Init(IWaveProvider waveProvider) => Player.Init(waveProvider);
    public void Play() => Player.Play();
    public void Pause() => Player.Pause();
    public void Stop() => Player.Stop();

    public void Dispose()
    {
        using var owned = Interlocked.Exchange(ref _endpoint, null);
        if (owned != null) Player.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        using var owned = Interlocked.Exchange(ref _endpoint, null);
        if (owned != null) await Player.DisposeAsync().ConfigureAwait(false);
    }
}
