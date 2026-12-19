using System.Diagnostics;
using Coosu.Beatmap.Sections.GamePlay;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Sync.Abstractions;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Music;
using KeyAsio.Sync.Services;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.States;

public class PlayingState : IGameState
{
    private static readonly long s_hitsoundSyncIntervalTicks = Stopwatch.Frequency / 1000; // 1000hz

    private const int MusicPauseThreshold = 5;
    private const double OsuSourceOffsetMilliseconds = 24.5;
    private const int LegacyBeatmapOffsetMilliseconds = 24;

    private readonly AppSettingsSync _settings;
    private readonly SynchronizedMusicPlayer _music;
    private readonly ILogger<PlayingState> _logger;
    private readonly IPlaybackEngine _playbackEngine;
    private readonly BeatmapHitsoundLoader _beatmapHitsoundLoader;
    private readonly SfxPlaybackService _sfxPlaybackService;
    private readonly IPlaybackRuntimeState _runtimeState;
    private readonly GameplaySessionManager _gameplaySessionManager;
    private readonly GameplayAudioService _gameplayAudioService;
    private readonly List<PlaybackInfo> _playbackBuffer = new(64);

    private int _stationaryTicks;
    private long _lastHitsoundSyncTimestamp;
    private bool? _lastIsReplay;
    private bool _wasAudioPaused;

    public PlayingState(
        ILogger<PlayingState> logger,
        AppSettings appSettings,
        IPlaybackEngine playbackEngine,
        BeatmapHitsoundLoader beatmapHitsoundLoader,
        SfxPlaybackService sfxPlaybackService,
        IPlaybackRuntimeState runtimeState,
        GameplaySessionManager gameplaySessionManager,
        GameplayAudioService gameplayAudioService,
        SynchronizedMusicPlayer music)
    {
        _settings = appSettings.Sync;
        _music = music;
        _logger = logger;
        _playbackEngine = playbackEngine;
        _beatmapHitsoundLoader = beatmapHitsoundLoader;
        _sfxPlaybackService = sfxPlaybackService;
        _runtimeState = runtimeState;
        _gameplaySessionManager = gameplaySessionManager;
        _gameplayAudioService = gameplayAudioService;
    }

    public async Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
    {
        _lastHitsoundSyncTimestamp = 0;
        _stationaryTicks = 0;
        _wasAudioPaused = false;
        if (ctx.Beatmap == default)
        {
            // Beatmap is required to start; keep silent if absent
            return;
        }

        await _gameplaySessionManager.StartAsync(ctx.Beatmap.FilenameFull?.Trim(), ctx.Beatmap.Filename?.Trim());
    }

    public void Exit(SyncSessionContext ctx, OsuMemoryStatus to)
    {
        if (to != OsuMemoryStatus.ResultsScreen) _music.ClearAudio();
    }

    public void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused)
    {
        if (!ctx.IsStarted) return;

        if (_lastIsReplay != ctx.IsReplay)
        {
            _logger.LogInformation("IsReplay status changed: {Old} -> {New} (Mods: {Mods})", _lastIsReplay,
                ctx.IsReplay, ctx.PlayMods);
            _lastIsReplay = ctx.IsReplay;
        }

        // Retry: song time moved backward during playing
        if (prevMs > currMs)
        {
            OnRetry(ctx);
            return;
        }

        // A frozen clock can also mean a short interpolation correction. Wait for
        // consecutive stationary ticks before dropping the music input.
        if (prevMs != currMs) _stationaryTicks = 0;
        else if (_stationaryTicks < MusicPauseThreshold) _stationaryTicks++;

        if (!_settings.EnableMixSync || !_settings.EnableSync || _playbackEngine.CurrentDevice == null ||
            _stationaryTicks >= MusicPauseThreshold)
        {
            _music.ClearAudio();
        }
        else if (ctx.LastUpdateTimestamp - _lastHitsoundSyncTimestamp >= s_hitsoundSyncIntervalTicks)
        {
            SyncMusic(ctx, currMs);
        }

        // Pause/resume loop audio on edge transitions
        if (isAudioPaused != _wasAudioPaused)
        {
            if (isAudioPaused)
            {
                _sfxPlaybackService.PauseAllLoops(_playbackEngine.EffectMixer);
            }
            else
            {
                _sfxPlaybackService.ResumeAllLoops(_playbackEngine.EffectMixer);
            }

            _wasAudioPaused = isAudioPaused;
        }

        // Skip hitsound sync while paused to avoid timing-window responses
        if (isAudioPaused) return;

        var timestamp = ctx.LastUpdateTimestamp;

        // Logic for Hitsounds
        if (timestamp - _lastHitsoundSyncTimestamp >= s_hitsoundSyncIntervalTicks)
        {
            try
            {
                SyncHitsounds(ctx, currMs);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error syncing hitsounds.");
            }

            _lastHitsoundSyncTimestamp = timestamp;
        }
    }

    public void OnComboChanged(SyncSessionContext ctx, int oldCombo, int newCombo)
    {
        if (_settings.Filters.DisableComboBreakSfx) return;
        if (!ctx.IsStarted) return;
        if (!ShouldPlayComboBreak(ctx.ClientType, ctx.Score, oldCombo, newCombo)) return;

        if (_gameplayAudioService.TryGetCachedAudio("combobreak", out var cachedAudio))
        {
            _sfxPlaybackService.PlayEffectsAudio(cachedAudio, 1, 0);
        }
    }

    internal static bool ShouldPlayComboBreak(GameClientType clientType, int score, int oldCombo, int newCombo)
    {
        if (clientType == GameClientType.Lazer)
            return newCombo == 0 && oldCombo > 20;

        // Stable memory values can be transient or stale. Preserve the original score guard and
        // decrease-based condition instead of applying lazer's event-driven combo semantics.
        return score != 0 && newCombo < oldCombo && oldCombo >= 20;
    }

    private void SyncMusic(SyncSessionContext ctx, int playTime)
    {
        if (_gameplaySessionManager.OsuFile is not { } beatmap ||
            _gameplayAudioService.GetCachedMusic() is not { Length: > 0 } audio)
        {
            _music.ClearAudio();
            return;
        }

        try
        {
            _music.Offset = OsuSourceOffsetMilliseconds + (beatmap.Version < 5 ? LegacyBeatmapOffsetMilliseconds : 0);
            _music.BeatmapOffset = ctx.OsuStatus == OsuMemoryStatus.Playing ? ctx.BeatmapOffset : 0;
            _music.PlayMods = ctx.PlayMods;
            _music.SyncAudio(audio, playTime);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Error syncing music.");
        }
    }

    private void OnRetry(SyncSessionContext ctx)
    {
        _stationaryTicks = 0;
        _music.ClearAudio();
        _wasAudioPaused = false;
        var mixer = _playbackEngine.EffectMixer;
        _sfxPlaybackService.ClearAllLoops(mixer);
        mixer?.RemoveAllMixerInputs();
        _beatmapHitsoundLoader.ResetNodes(_gameplaySessionManager.CurrentHitsoundSequencer, ctx.PlayTime);
    }

    private void SyncHitsounds(SyncSessionContext ctx, int newMs)
    {
        _beatmapHitsoundLoader.AdvanceCachingWindow(newMs);
        PlayAutoPlaybackIfNeeded(ctx);
        PlayManualPlaybackIfNeeded(ctx);
    }

    private void PlayAutoPlaybackIfNeeded(SyncSessionContext ctx)
    {
        if (!_runtimeState.AutoMode &&
            (ctx.PlayMods & Mods.Autoplay) == 0 &&
            (ctx.PlayMods & Mods.Relax) == 0 &&
            !ctx.IsReplay) return;

        _playbackBuffer.Clear();
        _gameplaySessionManager.CurrentHitsoundSequencer.ProcessAutoPlay(_playbackBuffer, false);

        var count = _playbackBuffer.Count;
        for (int i = 0; i < count; i++)
        {
            var playbackObject = _playbackBuffer[i];
            _sfxPlaybackService.DispatchPlayback(playbackObject);
        }
    }

    private void PlayManualPlaybackIfNeeded(SyncSessionContext ctx)
    {
        _playbackBuffer.Clear();
        _gameplaySessionManager.CurrentHitsoundSequencer.ProcessAutoPlay(_playbackBuffer, true);

        var count = _playbackBuffer.Count;
        for (int i = 0; i < count; i++)
        {
            var playbackObject = _playbackBuffer[i];
            if (_gameplaySessionManager.OsuFile?.General?.Mode == GameMode.Mania &&
                playbackObject.PlaybackEvent is SampleEvent { Layer: SampleLayer.Sampling })
            {
                _sfxPlaybackService.DispatchPlayback(playbackObject,
                    playbackObject.PlaybackEvent.Volume * 0.866666666f);
                continue;
            }

            _sfxPlaybackService.DispatchPlayback(playbackObject);
        }
    }
}
