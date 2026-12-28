namespace KeyAsio.Core.Audio.Broadcast;

public sealed class ObsAudioTapSink : IDisposable
{
    private readonly SharedMemoryAudioRingBuffer[] _buffers;
    private readonly Lock _lock = new();
    private volatile bool _enabled;
    private bool _active;
    private int _sampleRate;
    private int _channels;
    private bool _disposed;

    public ObsAudioTapSink(string? mapNamePrefix = null)
    {
        _buffers =
        [
            new SharedMemoryAudioRingBuffer(SharedMemoryAudioRingBuffer.GetMapName(ObsAudioChannel.Master, mapNamePrefix)),
            new SharedMemoryAudioRingBuffer(SharedMemoryAudioRingBuffer.GetMapName(ObsAudioChannel.Effects, mapNamePrefix)),
            new SharedMemoryAudioRingBuffer(SharedMemoryAudioRingBuffer.GetMapName(ObsAudioChannel.Music, mapNamePrefix))
        ];
    }

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            lock (_lock)
            {
                if (_disposed || _enabled == value)
                    return;

                if (value)
                {
                    if (!OperatingSystem.IsWindows())
                        return;

                    for (int i = 0; i < _buffers.Length; i++)
                    {
                        var buffer = _buffers[i];
                        bool wasOpened = buffer.IsOpened;
                        if (!buffer.EnsureOpened())
                            return;

                        if (!wasOpened && _sampleRate > 0 && _channels > 0)
                            buffer.ConfigureFormat(_sampleRate, _channels);

                        buffer.SetActive(_active);
                    }

                    _enabled = true;
                }
                else
                {
                    _enabled = false;
                    for (int i = 0; i < _buffers.Length; i++)
                    {
                        _buffers[i].SetActive(false);
                    }
                }
            }
        }
    }

    public void ConfigureFormat(int sampleRate, int channels)
    {
        if (sampleRate <= 0 || channels <= 0 || channels > 8)
            return;

        lock (_lock)
        {
            if (_disposed)
                return;

            _sampleRate = sampleRate;
            _channels = channels;

            for (int i = 0; i < _buffers.Length; i++)
            {
                if (_buffers[i].IsOpened)
                {
                    _buffers[i].ConfigureFormat(sampleRate, channels);
                    _buffers[i].SetActive(_active && _enabled);
                }
            }
        }
    }

    public void SetDeviceActive(bool active)
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _active = active;
            bool shouldBeActive = active && _enabled;
            for (int i = 0; i < _buffers.Length; i++)
            {
                if (_buffers[i].IsOpened)
                {
                    _buffers[i].SetActive(shouldBeActive);
                }
            }
        }
    }

    public void Write(ObsAudioChannel channel, ReadOnlySpan<float> interleavedSamples)
    {
        if (!_enabled)
            return;

        var index = (int)channel;
        if ((uint)index >= (uint)_buffers.Length)
            return;

        _buffers[index].Write(interleavedSamples);
    }

    internal string GetMapName(ObsAudioChannel channel) => _buffers[(int)channel].MapName;

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _enabled = false;
            _active = false;

            for (int i = 0; i < _buffers.Length; i++)
            {
                _buffers[i].Dispose();
            }
        }
    }
}
