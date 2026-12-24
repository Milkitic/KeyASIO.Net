using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

/// <summary>
/// Sample Provider to allow fading in and out.
/// <para>Modified from <seealso href="https://github.com/naudio/NAudio/blob/master/NAudio.Core/Wave/SampleProviders/FadeInOutSampleProvider.cs"/></para>
/// </summary>
public sealed class EnhancedFadeInOutSampleProvider : ISampleProvider
{
    enum FadeState
    {
        Silence,
        FadingIn,
        FullVolume,
        FadingOut,
    }

    private readonly Lock _lockObject = new();
    private readonly ISampleProvider _source;
    private int _fadeSamplePosition;
    private int _fadeSampleCount;
    private FadeState _fadeState;
    private float _currentMultiplier;

    /// <summary>
    /// Creates a new FadeInOutSampleProvider
    /// </summary>
    /// <param name="source">The source stream with the audio to be faded in or out</param>
    /// <param name="initiallySilent">If true, we start faded out</param>
    public EnhancedFadeInOutSampleProvider(ISampleProvider source, bool initiallySilent = false)
    {
        _source = source;
        _fadeState = initiallySilent ? FadeState.Silence : FadeState.FullVolume;
    }

    /// <summary>
    /// Requests that a fade-in begins (will start on the next call to Read)
    /// </summary>
    /// <param name="fadeDurationInMilliseconds">Duration of fade in milliseconds</param>
    public void BeginFadeIn(double fadeDurationInMilliseconds)
    {
        lock (_lockObject)
        {
            _fadeSampleCount = (int)(fadeDurationInMilliseconds * _source.WaveFormat.SampleRate / 1000);
            _fadeSamplePosition = (int)(_fadeSampleCount * _currentMultiplier);
            _fadeState = FadeState.FadingIn;
        }
    }

    /// <summary>
    /// Requests that a fade-out begins (will start on the next call to Read)
    /// </summary>
    /// <param name="fadeDurationInMilliseconds">Duration of fade in milliseconds</param>
    public void BeginFadeOut(double fadeDurationInMilliseconds)
    {
        lock (_lockObject)
        {
            _fadeSampleCount = (int)(fadeDurationInMilliseconds * _source.WaveFormat.SampleRate / 1000);
            _fadeSamplePosition = (int)(_fadeSampleCount * (1f - _currentMultiplier));
            _fadeState = FadeState.FadingOut;
        }
    }

    /// <summary>
    /// Reads samples from this sample provider
    /// </summary>
    /// <param name="buffer">Buffer to read into</param>
    /// <returns>Number of samples read</returns>
    public int Read(Span<float> buffer)
    {
        int sourceSamplesRead = _source.Read(buffer);
        if (sourceSamplesRead <= 0) return sourceSamplesRead;
        buffer = buffer[..sourceSamplesRead];
        lock (_lockObject)
        {
            if (_fadeState == FadeState.FadingIn)
            {
                FadeIn(buffer);
            }
            else if (_fadeState == FadeState.FadingOut)
            {
                FadeOut(buffer);
            }
            else if (_fadeState == FadeState.Silence)
            {
                buffer.Clear();
            }
        }

        return sourceSamplesRead;
    }

    private void FadeOut(Span<float> buffer)
    {
        int sample = 0;
        while (sample < buffer.Length)
        {
            float multiplier = 1.0f - (_fadeSamplePosition / (float)_fadeSampleCount);
            _currentMultiplier = 1f - multiplier;
            for (int ch = 0; ch < _source.WaveFormat.Channels && sample < buffer.Length; ch++)
            {
                buffer[sample++] *= multiplier;
            }
            _fadeSamplePosition++;
            if (_fadeSamplePosition > _fadeSampleCount)
            {
                _fadeState = FadeState.Silence;
                // clear out the end
                buffer[sample..].Clear();
                break;
            }
        }
    }

    private void FadeIn(Span<float> buffer)
    {
        int sample = 0;
        while (sample < buffer.Length)
        {
            float multiplier = (_fadeSamplePosition / (float)_fadeSampleCount);
            _currentMultiplier = multiplier;
            for (int ch = 0; ch < _source.WaveFormat.Channels && sample < buffer.Length; ch++)
            {
                buffer[sample++] *= multiplier;
            }
            _fadeSamplePosition++;
            if (_fadeSamplePosition > _fadeSampleCount)
            {
                _fadeState = FadeState.FullVolume;
                // no need to multiply any more
                break;
            }
        }
    }

    /// <summary>
    /// WaveFormat of this SampleProvider
    /// </summary>
    public WaveFormat WaveFormat => _source.WaveFormat;
}
