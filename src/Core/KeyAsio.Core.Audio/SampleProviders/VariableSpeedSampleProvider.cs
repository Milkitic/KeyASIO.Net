using ManagedSoundTouch;
using NAudio.Wave;

namespace KeyAsio.Core.Audio.SampleProviders;

public sealed class VariableSpeedSampleProvider : ISampleProvider, IDisposable
{
    private readonly CachedAudioProvider _sourceProvider;
    private readonly SoundProcessor _soundProcessor = new();
    private readonly IPlaybackPositionClock _positionClock;
    private readonly Lock _gate = new();
    private readonly float[] _sourceReadBuffer;
    private readonly float[] _soundTouchReadBuffer;
    private readonly int _channelCount;

    private VariableSpeedOptions _currentOptions;
    private float _playbackRate = 1.0f;
    private float _tempoCorrection = 1.0f;
    private bool _disposed;

    public VariableSpeedSampleProvider(
        CachedAudioProvider sourceProvider,
        int readDurationMilliseconds,
        VariableSpeedOptions variableSpeedOptions,
        TimeSpan initialSourcePosition)
        : this(
            sourceProvider,
            readDurationMilliseconds,
            variableSpeedOptions,
            CreatePositionClock(sourceProvider, initialSourcePosition))
    {
    }

    internal VariableSpeedSampleProvider(
        CachedAudioProvider sourceProvider,
        int readDurationMilliseconds,
        VariableSpeedOptions variableSpeedOptions,
        IPlaybackPositionClock positionClock)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);
        ArgumentNullException.ThrowIfNull(positionClock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(readDurationMilliseconds);

        _sourceProvider = sourceProvider;
        _positionClock = positionClock;
        _currentOptions = variableSpeedOptions;
        _soundProcessor.SetSampleRate(WaveFormat.SampleRate);
        _channelCount = WaveFormat.Channels;
        _soundProcessor.SetChannels(_channelCount);
        ApplyPlaybackParameters();
        ApplyProcessingOptions(variableSpeedOptions);

        _sourceReadBuffer = new float[
            WaveFormat.SampleRate * _channelCount * readDurationMilliseconds / 1000];
        _soundTouchReadBuffer = new float[_sourceReadBuffer.Length * 10];
    }

    public WaveFormat WaveFormat => _sourceProvider.WaveFormat;

    public VariableSpeedOptions CurrentOptions
    {
        get
        {
            lock (_gate)
            {
                return _currentOptions;
            }
        }
    }

    public float PlaybackRate
    {
        get
        {
            lock (_gate)
            {
                return _playbackRate;
            }
        }
    }

    public float TempoCorrection
    {
        get
        {
            lock (_gate)
            {
                return _tempoCorrection;
            }
        }
    }

    public TimeSpan PlaybackPosition => _positionClock.Position;

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            if (_disposed) return 0;

            var alignedCount = count - count % _channelCount;
            if (alignedCount <= 0) return 0;

            var samplesRead = 0;
            var reachedEndOfSource = false;
            var maxOutputFrames = _soundTouchReadBuffer.Length / _channelCount;
            while (samplesRead < alignedCount)
            {
                if (_soundProcessor.NumSamples == 0)
                {
                    var readFromSource = _sourceProvider.Read(
                        _sourceReadBuffer,
                        0,
                        _sourceReadBuffer.Length);
                    if (readFromSource > 0)
                    {
                        _soundProcessor.PutSamples(_sourceReadBuffer, readFromSource / _channelCount);
                    }
                    else
                    {
                        reachedEndOfSource = true;
                        _soundProcessor.Flush();
                    }
                }

                var desiredSampleFrames = Math.Min(
                    (alignedCount - samplesRead) / _channelCount,
                    maxOutputFrames);
                if (desiredSampleFrames <= 0) break;

                var received = _soundProcessor.ReceiveSamples(
                                   _soundTouchReadBuffer,
                                   desiredSampleFrames) *
                               _channelCount;
                Array.Copy(_soundTouchReadBuffer, 0, buffer, offset + samplesRead, received);
                samplesRead += received;

                if (received == 0 && reachedEndOfSource) break;
            }

            if (samplesRead > 0)
            {
                _positionClock.ReportOutput(
                    samplesRead / _channelCount,
                    _playbackRate * _tempoCorrection);
            }

            return samplesRead;
        }
    }

    public void ConfigurePlayback(
        float playbackRate,
        float tempoCorrection,
        VariableSpeedOptions variableSpeedOptions)
    {
        ValidateRate(playbackRate, nameof(playbackRate));
        ValidateRate(tempoCorrection, nameof(tempoCorrection));

        lock (_gate)
        {
            ThrowIfDisposed();
            if (_playbackRate.Equals(playbackRate) &&
                _tempoCorrection.Equals(tempoCorrection) &&
                _currentOptions.Equals(variableSpeedOptions))
            {
                return;
            }

            var processingOptionsChanged = !_currentOptions.Equals(variableSpeedOptions);
            _currentOptions = variableSpeedOptions;
            _playbackRate = playbackRate;
            _tempoCorrection = tempoCorrection;
            ApplyPlaybackParameters();
            if (processingOptionsChanged)
            {
                ApplyProcessingOptions(variableSpeedOptions);
            }
        }
    }

    public void Seek(TimeSpan sourcePosition)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _sourceProvider.PlayTime = sourcePosition;
            _soundProcessor.Clear();
            _positionClock.Reset(_sourceProvider.PlayTime);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _soundProcessor.Dispose();
        }
    }

    private void ApplyPlaybackParameters()
    {
        if (_currentOptions.KeepTune)
        {
            _soundProcessor.SetRate(1.0);
            _soundProcessor.SetPitchOctaves(0f);
            _soundProcessor.SetTempo(_playbackRate * _tempoCorrection);
        }
        else
        {
            // Preserve the base rate's pitch change (Nightcore), but apply drift
            // correction through tempo so synchronization itself does not bend pitch.
            _soundProcessor.SetTempo(_tempoCorrection);
            _soundProcessor.SetPitchOctaves(0f);
            _soundProcessor.SetRate(_playbackRate);
        }
    }

    private static IPlaybackPositionClock CreatePositionClock(
        CachedAudioProvider sourceProvider,
        TimeSpan initialSourcePosition)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);
        return new BufferedPlaybackPositionClock(
            sourceProvider.WaveFormat.SampleRate,
            initialSourcePosition);
    }

    private void ApplyProcessingOptions(VariableSpeedOptions variableSpeedOptions)
    {
        _soundProcessor.SetUseAntiAliasing(variableSpeedOptions.UseAntiAliasing);
        _soundProcessor.SetUseQuickSeek(variableSpeedOptions.UseQuickSeek);
    }

    private static void ValidateRate(float value, string parameterName)
    {
        if (!float.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                "Playback rates must be finite and positive.");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
