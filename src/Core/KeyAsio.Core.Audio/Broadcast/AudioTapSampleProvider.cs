using NAudio.Wave;

namespace KeyAsio.Core.Audio.Broadcast;

internal sealed class AudioTapSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly ObsAudioTapSink _sink;
    private readonly ObsAudioChannel _channel;

    public AudioTapSampleProvider(ISampleProvider source, ObsAudioTapSink sink, ObsAudioChannel channel)
    {
        _source = source;
        _sink = sink;
        _channel = channel;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        int read = _source.Read(buffer);
        if (read > 0 && _sink.IsEnabled)
        {
            _sink.Write(_channel, buffer[..read]);
        }

        return read;
    }
}
