using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.Audio.SampleProviders;
using KeyAsio.Sync.Models;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.Music;

public sealed class SynchronizedMusicPlayer : IDisposable
{
    private static readonly VariableSpeedOptions s_pitchChangingOptions = new(
        keepTune: false,
        useAntiAliasing: false,
        useQuickSeek: true);
    private static readonly VariableSpeedOptions s_pitchPreservingOptions = new(
        keepTune: true,
        useAntiAliasing: false,
        useQuickSeek: true);
    private static readonly PlaybackProfile s_normalProfile = new(
        Rate: 1f,
        PreservePitch: false,
        s_pitchChangingOptions);
    private static readonly PlaybackProfile s_nightcoreProfile = new(
        Rate: 1.5f,
        PreservePitch: false,
        s_pitchChangingOptions);
    private static readonly PlaybackProfile s_doubleTimeProfile = new(
        Rate: 1.5f,
        PreservePitch: true,
        s_pitchPreservingOptions);
    private static readonly PlaybackProfile s_halfTimeProfile = new(
        Rate: 0.75f,
        PreservePitch: true,
        s_pitchPreservingOptions);

    private readonly ILogger<SynchronizedMusicPlayer> _logger;
    private readonly IMusicPlaybackSink _audioEngine;
    private readonly PlaybackSynchronizationPolicy _synchronizationPolicy = new(PlaybackSynchronizationOptions.Default);

    private CachedAudio? _currentAudio;
    private VariableSpeedSampleProvider? _variableSampleProvider;
    private PlaybackProfile _activeProfile;
    private float _activeTempoCorrection = 1f;

    public SynchronizedMusicPlayer(
        ILogger<SynchronizedMusicPlayer> logger,
        IMusicPlaybackSink audioEngine)
    {
        _logger = logger;
        _audioEngine = audioEngine;
    }

    public double Offset { get; set; }
    public double BeatmapOffset { get; set; }
    public Mods PlayMods { get; set; }
    public float PreservePitchRateCompensationMilliseconds { get; set; } =
        PlaybackRateCompensation.DefaultPreservePitchCompensationMilliseconds;

    public void SyncAudio(CachedAudio audio, int playTime)
    {
        var profile = GetPlaybackProfile(PlayMods);
        var desiredPosition = GetDesiredSourcePosition(playTime, profile);
        if (desiredPosition < TimeSpan.Zero)
        {
            ClearAudio();
            return;
        }

        if (!ReferenceEquals(_currentAudio, audio))
        {
            ClearAudio();
            SetNewMixerInput(new CachedAudioProvider(audio) { ExcludeFromPool = true }, profile, desiredPosition);
            _currentAudio = audio;
            return;
        }

        UpdateCurrentMixerInput(profile, desiredPosition);
    }

    public void ResetPlaybackRate()
    {
        PlayMods = Mods.None;
        _variableSampleProvider?.ConfigurePlayback(1f, 1f, s_normalProfile.SpeedOptions);
        _activeProfile = s_normalProfile;
        _activeTempoCorrection = 1f;
    }

    public void Dispose() => ClearAudio();

    public void ClearAudio()
    {
        var variableSampleProvider = _variableSampleProvider;
        if (variableSampleProvider is not null)
        {
            _audioEngine.RemoveInput(variableSampleProvider);
            variableSampleProvider.Dispose();
        }

        _variableSampleProvider = null;
        _currentAudio = null;
        _activeProfile = default;
        _activeTempoCorrection = 1f;
    }

    private void SetNewMixerInput(CachedAudioProvider sampleProvider, PlaybackProfile profile, TimeSpan desiredPosition)
    {
        sampleProvider.PlayTime = desiredPosition;

        var variableSampleProvider = new VariableSpeedSampleProvider(
            sampleProvider,
            readDurationMilliseconds: 10,
            profile.SpeedOptions,
            sampleProvider.PlayTime);
        variableSampleProvider.ConfigurePlayback(
            profile.Rate,
            tempoCorrection: 1f,
            profile.SpeedOptions);

        _variableSampleProvider = variableSampleProvider;
        _activeProfile = profile;
        _activeTempoCorrection = 1f;
        _audioEngine.AddInput(variableSampleProvider);
    }

    private void UpdateCurrentMixerInput(PlaybackProfile profile, TimeSpan desiredPosition)
    {
        var variableSampleProvider = _variableSampleProvider!;
        var adjustment = _synchronizationPolicy.Calculate(
            variableSampleProvider.PlaybackPosition,
            desiredPosition);
        if (adjustment.RequiresSeek)
        {
            _logger.LogDebug(
                "Music drift {DriftMilliseconds:N2}ms exceeded {Threshold:N0}ms; forcing a seek",
                adjustment.DriftMilliseconds,
                _synchronizationPolicy.Options.HardSeekThresholdMilliseconds);
            variableSampleProvider.Seek(desiredPosition);
        }

        if (_activeProfile.Equals(profile) &&
            _activeTempoCorrection.Equals(adjustment.TempoCorrection))
        {
            return;
        }

        variableSampleProvider.ConfigurePlayback(
            profile.Rate,
            adjustment.TempoCorrection,
            profile.SpeedOptions);
        _activeProfile = profile;
        _activeTempoCorrection = adjustment.TempoCorrection;
    }

    private TimeSpan GetDesiredSourcePosition(int playTime, PlaybackProfile profile)
    {
        // lazer's gameplay clock contains the user-defined per-beatmap offset, while this player
        // reads the original audio file. Undo it before translating timeline time to source time.
        var offsetTimelinePosition = playTime + Offset - BeatmapOffset;
        return PlaybackRateCompensation.CalculateSourcePosition(
            offsetTimelinePosition,
            profile.Rate,
            profile.PreservePitch,
            PreservePitchRateCompensationMilliseconds);
    }

    private static PlaybackProfile GetPlaybackProfile(Mods playMods)
    {
        if (playMods != Mods.Unknown && (playMods & Mods.Nightcore) != 0)
        {
            return s_nightcoreProfile;
        }

        if (playMods != Mods.Unknown && (playMods & Mods.DoubleTime) != 0)
        {
            return s_doubleTimeProfile;
        }

        if (playMods != Mods.Unknown && (playMods & Mods.HalfTime) != 0)
        {
            return s_halfTimeProfile;
        }

        return s_normalProfile;
    }

    private readonly record struct PlaybackProfile(
        float Rate,
        bool PreservePitch,
        VariableSpeedOptions SpeedOptions);
}
