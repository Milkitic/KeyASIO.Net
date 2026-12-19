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

    public int Read(float[] buffer, int offset, int count)
    {
        var samplesRead = _source.Read(buffer, offset, count);
        lock (_stateLock) ApplyGain(buffer, offset, samplesRead);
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

    private void ApplyGain(float[] buffer, int offset, int samplesRead)
    {
        int channels = WaveFormat.Channels;
        int sample = 0;
        while (sample < samplesRead)
        {
            if (_isFading)
            {
                float progress = _fadeFramePosition / (float)_fadeFrameCount;
                _currentGain = _fadeStartGain + (_fadeTargetGain - _fadeStartGain) * progress;
            }

            int frameSamples = Math.Min(channels, samplesRead - sample);
            if (_currentGain == 0f)
            {
                Array.Clear(buffer, offset + sample, frameSamples);
            }
            else if (_currentGain != 1f)
            {
                for (int channel = 0; channel < frameSamples; channel++)
                {
                    buffer[offset + sample + channel] *= _currentGain;
                }
            }

            sample += frameSamples;
            if (!_isFading) continue;

            _fadeFramePosition++;
            if (_fadeFramePosition < _fadeFrameCount) continue;

            _currentGain = _fadeTargetGain;
            _isFading = false;
        }
    }
}
