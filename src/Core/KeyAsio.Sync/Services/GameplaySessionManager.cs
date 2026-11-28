using System.Runtime;
using System.Runtime.CompilerServices;
using Coosu.Beatmap;
using Coosu.Beatmap.Sections.GamePlay;
using KeyAsio.Common;
using KeyAsio.Core.Audio;
using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Sync.Events;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.Services;

public class GameplaySessionManager
{
    private readonly ILogger<GameplaySessionManager> _logger;
    private readonly GameplayAudioService _gameplayAudioService;
    private readonly IPlaybackEngine _audioEngine;
    private readonly SyncSessionContext _syncSessionContext;
    private readonly BeatmapHitsoundLoader _beatmapHitsoundLoader;
    private readonly SfxPlaybackService _sfxPlaybackService;

    public event SignalEventHandler? SessionStopped;

    private readonly Dictionary<GameMode, IHitsoundSequencer> _audioProviderDictionary = new();
    private OsuFile? _osuFile;
    private IHitsoundSequencer? _cachedHitsoundSequencer;
    private string? _lastCachedFolder;
    private GCLatencyMode _oldLatencyMode;
    private bool _isLowLatencyModeActive;
    private long _sessionVersion;
    private int? _lastResetPlayTime;

    public GameplaySessionManager(ILogger<GameplaySessionManager> logger,
        GameplayAudioService gameplayAudioService,
        IPlaybackEngine audioEngine,
        SyncSessionContext syncSessionContext,
        BeatmapHitsoundLoader beatmapHitsoundLoader,
        SfxPlaybackService sfxPlaybackService)
    {
        _logger = logger;
        _gameplayAudioService = gameplayAudioService;
        _audioEngine = audioEngine;
        _syncSessionContext = syncSessionContext;
        _beatmapHitsoundLoader = beatmapHitsoundLoader;
        _sfxPlaybackService = sfxPlaybackService;
    }

    public OsuFile? OsuFile
    {
        get => _osuFile;
        internal set
        {
            _osuFile = value;
            UpdateCachedSequencer();
        }
    }

    public string? AudioFilename { get; internal set; }
    public string? BeatmapFolder { get; private set; }
    public int? LastResetPlayTime => _lastResetPlayTime;
    public IReadOnlyList<PlaybackEvent> PlaybackList => _beatmapHitsoundLoader.PlaybackList;
    public List<SampleEvent> KeyList => _beatmapHitsoundLoader.KeyList;

    public void InitializeProviders(IHitsoundSequencer standardHitsoundSequencer,
        IHitsoundSequencer taikoHitsoundSequencer,
        IHitsoundSequencer catchHitsoundSequencer,
        IHitsoundSequencer maniaHitsoundSequencer)
    {
        _audioProviderDictionary[GameMode.Circle] = standardHitsoundSequencer;
        _audioProviderDictionary[GameMode.Taiko] = taikoHitsoundSequencer;
        _audioProviderDictionary[GameMode.Catch] = catchHitsoundSequencer;
        _audioProviderDictionary[GameMode.Mania] = maniaHitsoundSequencer;
        UpdateCachedSequencer();
    }

    public IHitsoundSequencer CurrentHitsoundSequencer
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _cachedHitsoundSequencer ?? _audioProviderDictionary[GameMode.Circle];
    }

    private void UpdateCachedSequencer()
    {
        if (_audioProviderDictionary.Count == 0) return;

        _cachedHitsoundSequencer = ResolveSequencerForBeatmap(_osuFile);
    }

    internal IHitsoundSequencer ResolveSequencerForBeatmap(OsuFile? osuFile)
    {
        if (osuFile == null)
        {
            return _audioProviderDictionary[GameMode.Circle];
        }

        return osuFile.General != null && _audioProviderDictionary.TryGetValue(osuFile.General.Mode, out var sequencer)
            ? sequencer
            : _audioProviderDictionary[GameMode.Circle];
    }

    public async Task StartAsync(string? beatmapFilenameFull, string? beatmapFilename,
        CancellationToken cancellationToken = default)
    {
        var sessionVersion = Interlocked.Increment(ref _sessionVersion);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.LogInformation("Start playing.");
            _syncSessionContext.IsStarted = false;
            OsuFile = null;
            _lastResetPlayTime = null;

            var resourceCatalog = _syncSessionContext.BeatmapResourceCatalog;
            var folder = ResolveBeatmapFolder(beatmapFilenameFull, beatmapFilename, resourceCatalog);
            if (folder == null)
            {
                throw new DirectoryNotFoundException("Failed to determine the beatmap directory.");
            }

            if (beatmapFilename == null)
            {
                throw new ArgumentNullException(nameof(beatmapFilename), "Beatmap filename cannot be null.");
            }

            var osuFile = await _beatmapHitsoundLoader.InitializeNodeListsAsync(
                folder,
                beatmapFilename,
                ResolveSequencerForBeatmap,
                _syncSessionContext.PlayMods,
                resourceCatalog,
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentSession(sessionVersion))
            {
                _logger.LogDebug("Ignoring stale gameplay session start (version {Version}).", sessionVersion);
                return;
            }

            if (osuFile == null)
            {
                _syncSessionContext.IsStarted = false;
                return;
            }

            OsuFile = osuFile;
            AudioFilename = osuFile.General?.AudioFilename;
            BeatmapFolder = folder;

            var cacheContextKey = resourceCatalog != null
                ? $"{resourceCatalog.CacheKey}|{beatmapFilename}"
                : folder;

            PerformCache(folder, AudioFilename, resourceCatalog, cacheContextKey);

            // Set IsStarted BEFORE ResetNodes so background hitsound precaching passes the IsStarted guard.
            _syncSessionContext.IsStarted = true;
            ResetNodes(_syncSessionContext.PlayTime);

            EnterLowLatencyMode();
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("Gameplay session start canceled (version {Version}).", sessionVersion);
        }
        catch (Exception ex)
        {
            if (IsCurrentSession(sessionVersion))
            {
                _syncSessionContext.IsStarted = false;
            }

            _logger.LogError(ex, "Error while starting a beatmap. Filename: {BeatmapFilename}. FilenameReal: {OsuFile}",
                beatmapFilename, OsuFile);
        }
    }

    private static string? ResolveBeatmapFolder(string? beatmapFilenameFull, string? beatmapFilename,
        IBeatmapResourceCatalog? resourceCatalog)
    {
        if (beatmapFilename != null && resourceCatalog?.TryResolve(beatmapFilename, out var mappedBeatmap) == true)
        {
            return Path.GetDirectoryName(mappedBeatmap.Path);
        }

        return beatmapFilenameFull != null
            ? Path.GetDirectoryName(beatmapFilenameFull)
            : resourceCatalog?.RootPath;
    }

    private void PerformCache(string newFolder, string? audioFilename, IBeatmapResourceCatalog? resourceCatalog,
        string cacheContextKey)
    {
        if (_lastCachedFolder != null && _lastCachedFolder != cacheContextKey)
        {
            _logger.LogInformation("Cleaning caches caused by folder changing.");
            _gameplayAudioService.ClearCaches();
        }

        _lastCachedFolder = cacheContextKey;

        if (_audioEngine.CurrentDevice == null)
        {
            _logger.LogWarning($"AudioEngine is null, stop adding cache.");
            return;
        }

        _gameplayAudioService.SetContext(newFolder, audioFilename, resourceCatalog);
        _gameplayAudioService.PrecacheMusicAndSkinInBackground();
    }

    public void Stop()
    {
        Interlocked.Increment(ref _sessionVersion);
        ExitLowLatencyMode();

        _logger.LogInformation("Stop playing.");
        _syncSessionContext.IsStarted = false;
        _lastResetPlayTime = null;
        var mixer = _audioEngine.EffectMixer;
        _sfxPlaybackService.ClearAllLoops(mixer);
        mixer?.RemoveAllMixerInputs();

        SessionStopped?.Invoke();

        _syncSessionContext.BaseMemoryTime = 0;
        _syncSessionContext.Combo = 0;
    }

    internal void RecordResetPlayTime(int playTime)
    {
        _lastResetPlayTime = playTime;
    }

    private void ResetNodes(int playTime)
    {
        _beatmapHitsoundLoader.ResetNodes(CurrentHitsoundSequencer, playTime);
        _lastResetPlayTime = playTime;
    }

    private bool IsCurrentSession(long sessionVersion) => Volatile.Read(ref _sessionVersion) == sessionVersion;

    private void EnterLowLatencyMode()
    {
        if (!_isLowLatencyModeActive)
        {
            _oldLatencyMode = GCSettings.LatencyMode;
        }

        if (!RuntimeInfo.IsSatori)
        {
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            _logger.LogInformation("GC LatencyMode set to SustainedLowLatency");
        }
        else
        {
            GCSettings.LatencyMode = GCLatencyMode.LowLatency;
            _logger.LogInformation("GC LatencyMode set to LowLatency (Satori)");
        }

        _isLowLatencyModeActive = true;
    }

    private void ExitLowLatencyMode()
    {
        if (!_isLowLatencyModeActive)
        {
            return;
        }

        GCSettings.LatencyMode = _oldLatencyMode;
        _isLowLatencyModeActive = false;
        _logger.LogInformation("GC LatencyMode restored to {Mode}", _oldLatencyMode);
    }
}
