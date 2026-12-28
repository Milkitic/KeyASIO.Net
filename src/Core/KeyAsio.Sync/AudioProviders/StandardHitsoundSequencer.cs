using System.Runtime.CompilerServices;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Services;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.AudioProviders;

public class StandardHitsoundSequencer : IHitsoundSequencer
{
    private const int AudioLatencyTolerance = 200;

    private readonly ILogger<StandardHitsoundSequencer> _logger;
    private readonly AppSettings _appSettings;
    private readonly SyncSessionContext _syncSessionContext;
    private readonly IPlaybackEngine _playbackEngine;
    private readonly GameplayAudioService _gameplayAudioService;
    private readonly GameplaySessionManager _gameplaySessionManager;

    private readonly Lock _hitGate = new();
    private Queue<SampleEvent> _hitQueue = new();
    private readonly List<SampleEvent> _lastGroup = new(4);
    private int _lastPressTime;
    private Queue<PlaybackEvent> _playbackQueue = new();

    public StandardHitsoundSequencer(ILogger<StandardHitsoundSequencer> logger,
        AppSettings appSettings,
        SyncSessionContext syncSessionContext,
        IPlaybackEngine playbackEngine,
        GameplayAudioService gameplayAudioService,
        GameplaySessionManager gameplaySessionManager)
    {
        _logger = logger;
        _appSettings = appSettings;
        _syncSessionContext = syncSessionContext;
        _playbackEngine = playbackEngine;
        _gameplayAudioService = gameplayAudioService;
        _gameplaySessionManager = gameplaySessionManager;
    }

    public int KeyThresholdMilliseconds { get; set; } = 100;

    private bool IsManualStable => _syncSessionContext.ClientType == GameClientType.Stable &&
        !_syncSessionContext.IsReplay && (_syncSessionContext.PlayMods & (Mods.Autoplay | Mods.Relax)) == 0;

    private int LateThreshold()
    {
        if (!IsManualStable || _gameplaySessionManager.OsuFile?.Difficulty is not { } difficulty)
            return KeyThresholdMilliseconds;

        // stable accepts |error| < round(200 - 10 * OD). PlayTime already runs at the modded rate.
        double od = difficulty.OverallDifficulty;
        var mods = _syncSessionContext.PlayMods;
        if ((mods & Mods.HardRock) != 0) od *= 1.4;
        if ((mods & Mods.Easy) != 0) od *= 0.5;
        return Math.Max(KeyThresholdMilliseconds, (int)Math.Round(200 - 10 * Math.Clamp(od, 0, 10)) - 1);
    }

    public void SeekTo(int playTime)
    {
        var threshold = LateThreshold();
        var hits = new Queue<SampleEvent>(_gameplaySessionManager.KeyList.Where(k => k.Offset >= playTime - threshold));
        lock (_hitGate)
        {
            _lastGroup.Clear();
            _hitQueue = hits;
        }
        _playbackQueue = new Queue<PlaybackEvent>(_gameplaySessionManager.PlaybackList
            .Where(k => k.Offset >= playTime));
    }

    public void ProcessAutoPlay(List<PlaybackInfo> buffer, bool processHitQueueAsAuto)
    {
        if (!IsEngineReady()) return;

        if (processHitQueueAsAuto)
        {
            ProcessTimeBasedQueue(buffer, _playbackQueue, _syncSessionContext.PlayTime);
        }
        else
        {
            lock (_hitGate)
            {
                _lastGroup.Clear();
                ProcessTimeBasedQueue(buffer, _hitQueue, _syncSessionContext.PlayTime);
            }
        }
    }

    public void ProcessInteraction(List<PlaybackInfo> buffer, int keyIndex, int keyTotal)
    {
        if (!IsEngineReady()) return;

        lock (_hitGate)
        {
            var playTime = _syncSessionContext.PlayTime;
            var late = LateThreshold();
            if (CanRetryLastGroup(playTime, late))
            {
                foreach (var sample in _lastGroup) AddSample(buffer, sample);
                _logger.LogDebug("Retried object at {Offset} ms on press at {Time} ms", _lastGroup[0].Offset, playTime);
                _lastGroup.Clear();
                return;
            }

            _lastGroup.Clear();
            while (_hitQueue.TryPeek(out var node))
            {
                var diff = playTime - node.Offset;
                if (diff < -KeyThresholdMilliseconds)
                {
                    _logger.LogDebug("Early press at {Time} ms, next object at {Offset} ms", playTime, node.Offset);
                    return;
                }

                // All layers of an object share a GUID, including its normal and addition samples.
                do
                {
                    _lastGroup.Add(_hitQueue.Dequeue());
                } while (_hitQueue.TryPeek(out var next) && next.Guid == node.Guid);

                // Extending the late window must not take a press from an already due note.
                if (diff > late || (diff > KeyThresholdMilliseconds &&
                                    _hitQueue.TryPeek(out var following) && following.Offset <= playTime))
                {
                    _lastGroup.Clear();
                    continue;
                }

                _lastPressTime = playTime;
                foreach (var sample in _lastGroup) AddSample(buffer, sample);
                return;
            }

            _logger.LogDebug("Press at {Time} ms with no remaining objects", playTime);
        }
    }

    private bool CanRetryLastGroup(int playTime, int late)
    {
        if (_lastGroup.Count == 0 || !IsManualStable) return false;

        // A press outside the circle can play a sound without advancing stable's hit list.
        // Allow one correction on a later press, never wait for a memory poll on the input thread.
        const int pollTolerance = 10;
        var hit = _syncSessionContext.LastStableHit;
        if (hit == default || playTime - _lastPressTime <= 2 * pollTolerance) return false;
        var offset = _lastGroup[0].Offset;
        var diff = playTime - offset;
        if (diff < 0 || diff > late || (_hitQueue.TryPeek(out var next) && playTime >= next.Offset))
            return false;

        // Either the previous press is still unconfirmed or the poll for this very press
        // arrived before RawInput. In the latter case check the object using the hit error.
        return (hit.Time < _lastPressTime - pollTolerance && hit.EstimatedOffset < offset - pollTolerance) ||
               (Math.Abs(hit.Time - playTime) <= pollTolerance &&
                Math.Abs(hit.EstimatedOffset - offset) <= pollTolerance);
    }

    private void AddSample(List<PlaybackInfo> buffer, SampleEvent node)
    {
        if (_gameplayAudioService.TryGetAudioByNode(node, out var audio))
            buffer.Add(new PlaybackInfo(audio, node));
        else
            _logger.LogDebug("Uncached hit sample {Filename} at {Offset} ms", node.Filename, node.Offset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsEngineReady()
    {
        if (_playbackEngine.CurrentDevice == null)
        {
            _logger.LogWarning("Engine not ready.");
            return false;
        }

        if (!_syncSessionContext.IsStarted)
        {
            _logger.LogInformation("Game hasn't started.");
            return false;
        }

        return true;
    }

    public void FillAudioList(IReadOnlyList<PlaybackEvent> nodeList, List<SampleEvent> keyList,
        List<PlaybackEvent> playbackList)
    {
        var secondaryCache = new List<SampleEvent>();
        var options = _appSettings.Sync;

        foreach (var hitsoundNode in nodeList)
        {
            if (hitsoundNode is not SampleEvent playableNode)
            {
                if (hitsoundNode is ControlEvent controlNode &&
                    controlNode.ControlEventType != ControlEventType.Balance &&
                    controlNode.ControlEventType != ControlEventType.None &&
                    !options.Filters.DisableSliderTicksAndSlides)
                {
                    playbackList.Add(controlNode);
                }

                continue;
            }

            switch (playableNode.Layer)
            {
                case SampleLayer.Primary:
                    CheckSecondary();
                    secondaryCache.Clear();
                    keyList.Add(playableNode);
                    break;
                case SampleLayer.Secondary:
                    if (options.Playback.TailPlaybackBehavior == SliderTailPlaybackBehavior.Normal)
                        playbackList.Add(playableNode);
                    else if (options.Playback.TailPlaybackBehavior == SliderTailPlaybackBehavior.KeepReverse)
                        secondaryCache.Add(playableNode);
                    break;
                case SampleLayer.Effects:
                    if (!options.Filters.DisableSliderTicksAndSlides)
                        playbackList.Add(playableNode);
                    break;
                case SampleLayer.Sampling:
                    if (!options.Filters.DisableStoryboardSamples)
                        playbackList.Add(playableNode);
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        CheckSecondary();

        void CheckSecondary()
        {
            if (secondaryCache.Count <= 1) return;
            playbackList.AddRange(secondaryCache);
        }
    }

    private void ProcessTimeBasedQueue<T>(List<PlaybackInfo> buffer, Queue<T> queue, int playTime)
        where T : PlaybackEvent
    {
        while (queue.TryPeek(out var node))
        {
            if (playTime < node.Offset)
            {
                // 时间未到
                break;
            }

            bool mustDispatchControlSignal = node is ControlEvent
            {
                ControlEventType: ControlEventType.LoopStop or ControlEventType.Volume or ControlEventType.Balance
            };

            // LoopStop/Volume/Balance 是控制信号，绝不能因为延迟或缓存未命中被丢弃
            if (mustDispatchControlSignal)
            {
                buffer.Add(new PlaybackInfo(null, node));
            }

            // 其他事件仍遵循延迟容忍窗口
            else if (playTime < node.Offset + AudioLatencyTolerance)
            {
                if (_gameplayAudioService.TryGetAudioByNode(node, out var cachedSound))
                {
                    buffer.Add(new PlaybackInfo(cachedSound, node));
                }
            }

            // 无论是否播放（播放了 or 超时了 or 找不到资源），只要时间到了就移除
            queue.Dequeue();
        }
    }
}
