using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

/// <summary>
/// Applies linear fades while preserving the current gain when a fade is reversed.
/// </summary>
public sealed class ContinuousFadeInOutSampleProvider : ISampleProvider
{
    private readonly Lock _stateLock = new();
    private readonly ISampleProvider _source;

    private float _currentGain;
    private float _fadeStartGain;
    private float _fadeTargetGain;
    private int _fadeFramePosition;
    private int _fadeFrameCount;
    private bool _isFading;

    public ContinuousFadeInOutSampleProvider(ISampleProvider source, bool initiallySilent = false)
    {
        _source = source;
        _currentGain = initiallySilent ? 0f : 1f;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public void BeginFadeIn(double fadeDurationInMilliseconds)
    {
        BeginFade(1f, fadeDurationInMilliseconds);
    }

    public void BeginFadeOut(double fadeDurationInMilliseconds)
    {
        BeginFade(0f, fadeDurationInMilliseconds);
    }

    public int Read(Span<float> buffer)
    {
        var samplesRead = _source.Read(buffer);
        if (samplesRead <= 0) return samplesRead;
        lock (_stateLock) ApplyGain(buffer[..samplesRead]);
        return samplesRead;
    }

    private void BeginFade(float targetGain, double fadeDurationInMilliseconds)
    {
        lock (_stateLock)
        {
            int frameCount = (int)(fadeDurationInMilliseconds * WaveFormat.SampleRate / 1000d);
            if (frameCount <= 0)
            {
                _currentGain = targetGain;
                _isFading = false;
                return;
            }

            _fadeStartGain = _currentGain;
            _fadeTargetGain = targetGain;
            _fadeFramePosition = 0;
            _fadeFrameCount = frameCount;
            _isFading = true;
        }
    }

    private void ApplyGain(Span<float> buffer)
    {
        int channels = WaveFormat.Channels;
        int sample = 0;
        while (sample < buffer.Length)
        {
            if (!_isFading)
            {
                if (_currentGain == 0f) buffer[sample..].Clear();
                return;
            }

            float progress = _fadeFramePosition / (float)_fadeFrameCount;
            _currentGain = _fadeStartGain + (_fadeTargetGain - _fadeStartGain) * progress;

            int frameSamples = Math.Min(channels, buffer.Length - sample);
            if (_currentGain == 0f)
            {
                buffer.Slice(sample, frameSamples).Clear();
            }
            else if (_currentGain != 1f)
            {
                for (int channel = 0; channel < frameSamples; channel++)
                {
                    buffer[sample + channel] *= _currentGain;
                }
            }

            sample += frameSamples;

            _fadeFramePosition++;
            if (_fadeFramePosition < _fadeFrameCount) continue;

            _currentGain = _fadeTargetGain;
            _isFading = false;
        }
    }
}
