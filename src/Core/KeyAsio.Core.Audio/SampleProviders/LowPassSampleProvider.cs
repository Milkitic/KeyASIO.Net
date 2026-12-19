using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

public sealed class LowPassSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _sourceProvider;
    private readonly int _sampleRate;
    private readonly int _channels;

    private readonly EnhancedBiQuadFilter[]? _channelFilters;
    private readonly StereoEnhancedBiQuadFilter? _stereoFilter;

    private readonly Lock _lockObject = new();

    public LowPassSampleProvider(ISampleProvider sourceProvider, int frequency, float qValue = 0.707f)
    {
        _sourceProvider = sourceProvider ?? throw new ArgumentNullException(nameof(sourceProvider));

        _sampleRate = sourceProvider.WaveFormat.SampleRate;
        _channels = sourceProvider.WaveFormat.Channels;

        Frequency = frequency;
        QValue = qValue;

        if (_channels == 2)
        {
            _stereoFilter = new StereoEnhancedBiQuadFilter();
        }
        else
        {
            _channelFilters = new EnhancedBiQuadFilter[_channels];
            for (int i = 0; i < _channels; i++)
            {
                _channelFilters[i] = new EnhancedBiQuadFilter();
            }
        }

        UpdateFilterCoefficients();
    }

    public int Frequency { get; private set; }
    public float QValue { get; private set; }

    public WaveFormat WaveFormat => _sourceProvider.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int samplesRead = _sourceProvider.Read(buffer, offset, count);
        if (samplesRead == 0) return 0;

        lock (_lockObject)
        {
            if (_channels == 2)
            {
                var span = buffer.AsSpan(offset, samplesRead);
                _stereoFilter!.ProcessBlock(span, span);
            }
            else if (_channels == 1)
            {
                var span = buffer.AsSpan(offset, samplesRead);
                _channelFilters![0].ProcessBlock(span, span);
            }
            else
            {
                for (int i = 0; i < samplesRead; i += _channels)
                {
                    for (int c = 0; c < _channels; c++)
                    {
                        if (i + c < samplesRead)
                        {
                            buffer[offset + i + c] = _channelFilters![c].Transform(buffer[offset + i + c]);
                        }
                    }
                }
            }
        }

        return samplesRead;
    }

    public void SetFrequency(int frequency)
    {
        lock (_lockObject)
        {
            Frequency = frequency;
            UpdateFilterCoefficients();
        }
    }

    private void UpdateFilterCoefficients()
    {
        if (_stereoFilter != null)
        {
            _stereoFilter.SetLowPass(_sampleRate, Frequency, QValue);
        }
        else
        {
            for (int c = 0; c < _channels; c++)
            {
                _channelFilters![c].SetLowPass(_sampleRate, Frequency, QValue);
            }
        }
    }
}
