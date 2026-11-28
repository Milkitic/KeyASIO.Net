using System.Diagnostics;
using Coosu.Beatmap.Sections.GamePlay;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Abstractions;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.States;

public class PlayingState : IGameState
{
    private static readonly long s_hitsoundSyncIntervalTicks = Stopwatch.Frequency / 1000; // 1000hz

    private readonly ILogger<PlayingState> _logger;
    private readonly IPlaybackEngine _playbackEngine;
    private readonly BeatmapHitsoundLoader _beatmapHitsoundLoader;
    private readonly SfxPlaybackService _sfxPlaybackService;
    private readonly IPlaybackRuntimeState _runtimeState;
    private readonly GameplaySessionManager _gameplaySessionManager;
    private readonly GameplayAudioService _gameplayAudioService;
    private readonly List<PlaybackInfo> _playbackBuffer = new(64);

    private long _lastHitsoundSyncTimestamp;
    private bool _disableComboBreakSfx;
    private bool? _lastIsReplay;
    private bool _wasAudioPaused;
    private int? _lastObservedPlayTime;

    public PlayingState(
        ILogger<PlayingState> logger,
        AppSettings appSettings,
        IPlaybackEngine playbackEngine,
        BeatmapHitsoundLoader beatmapHitsoundLoader,
        SfxPlaybackService sfxPlaybackService,
        IPlaybackRuntimeState runtimeState,
        GameplaySessionManager gameplaySessionManager,
        GameplayAudioService gameplayAudioService)
    {
        _logger = logger;
        _playbackEngine = playbackEngine;
        _beatmapHitsoundLoader = beatmapHitsoundLoader;
        _sfxPlaybackService = sfxPlaybackService;
        _runtimeState = runtimeState;
        _gameplaySessionManager = gameplaySessionManager;
        _gameplayAudioService = gameplayAudioService;

        _disableComboBreakSfx = appSettings.Sync.Filters.DisableComboBreakSfx;
        appSettings.Sync.Filters.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.Sync.Filters.DisableComboBreakSfx))
            {
                _disableComboBreakSfx = appSettings.Sync.Filters.DisableComboBreakSfx;
            }
        };
    }

    public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
        => EnterAsync(ctx, from, CancellationToken.None);

    public async Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from, CancellationToken cancellationToken)
    {
        ResetPlaybackTracking();
        if (ctx.Beatmap == default)
        {
            // Beatmap is required to start; keep silent if absent
            return;
        }

        await _gameplaySessionManager.StartAsync(
            ctx.Beatmap.FilenameFull?.Trim(),
            ctx.Beatmap.Filename?.Trim(),
            cancellationToken).ConfigureAwait(false);
    }

    public void Exit(SyncSessionContext ctx, OsuMemoryStatus to)
    {
        ResetPlaybackTracking();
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

        // Compare against the last time actually processed while started (or the time used when
        // StartAsync initialized queues), falling back to prevMs for direct/standalone ticks.
        var referencePrevMs = _lastObservedPlayTime ?? _gameplaySessionManager.LastResetPlayTime ?? prevMs;
        _lastObservedPlayTime = currMs;

        // Retry / seek: song time moved backward during playing
        if (ShouldTriggerRetry(referencePrevMs, currMs))
        {
            OnRetry(currMs);
            return;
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
        if (_lastHitsoundSyncTimestamp == 0 ||
            timestamp - _lastHitsoundSyncTimestamp >= s_hitsoundSyncIntervalTicks)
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
        if (_disableComboBreakSfx) return;
        if (!ctx.IsStarted) return;
        if (!ShouldPlayComboBreak(ctx.ClientType, ctx.Score, oldCombo, newCombo)) return;

        if (_gameplayAudioService.TryGetCachedAudio("combobreak", out var cachedAudio))
        {
            _sfxPlaybackService.PlayEffectsAudio(cachedAudio, 1, 0);
        }
    }

    internal static bool ShouldTriggerRetry(int previousMs, int currentMs) => previousMs > currentMs;

    internal static bool ShouldPlayComboBreak(GameClientType clientType, int score, int oldCombo, int newCombo)
    {
        if (clientType == GameClientType.Lazer)
            return newCombo == 0 && oldCombo > 20;

        // Stable memory values can be transient or stale. Preserve the original score guard and
        // decrease-based condition instead of applying lazer's event-driven combo semantics.
        return score != 0 && newCombo < oldCombo && oldCombo >= 20;
    }

    public void OnBeatmapChanged(SyncSessionContext ctx, BeatmapIdentifier beatmap)
    {
    }

    public void OnModsChanged(SyncSessionContext ctx, Mods oldMods, Mods newMods)
    {
    }

    private void ResetPlaybackTracking()
    {
        _lastHitsoundSyncTimestamp = 0;
        _wasAudioPaused = false;
        _lastObservedPlayTime = null;
    }

    private void OnRetry(int retryPlayTime)
    {
        _wasAudioPaused = false;
        _lastHitsoundSyncTimestamp = 0;
        _lastObservedPlayTime = retryPlayTime;

        var mixer = _playbackEngine.EffectMixer;
        _sfxPlaybackService.ClearAllLoops(mixer);
        mixer?.RemoveAllMixerInputs();

        _beatmapHitsoundLoader.ResetNodes(_gameplaySessionManager.CurrentHitsoundSequencer, retryPlayTime);
        _gameplaySessionManager.RecordResetPlayTime(retryPlayTime);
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
