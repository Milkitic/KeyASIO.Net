using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using KeyAsio.Common;
using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Core.OsuAudio.Utils;
using KeyAsio.Sync.Abstractions;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

namespace KeyAsio.Sync.Services;

public class GameplayAudioService : IGameplayAudioCache, IDisposable
{
    private const string BeatmapCacheIdentifier = "default";
    private const string UserCacheIdentifier = "internal";

    private static readonly string[] s_skinAudioFiles = ["combobreak"];

    private OsuAudioFileCache _osuAudioFileCache = new();
    private volatile AudioMappings _mappings = new();

    private sealed class AudioMappings
    {
        public readonly ConcurrentDictionary<PlaybackEvent, CachedAudio> ByNode = new();
        public readonly ConcurrentDictionary<string, CachedAudio> ByFilename = new();
    }

    private readonly ILogger<GameplayAudioService> _logger;
    private readonly SyncSessionContext _syncSessionContext;
    private readonly AppSettings _appSettings;
    private readonly IPlaybackEngine _playbackEngine;
    private readonly AudioCacheManager _audioCacheManager;
    private readonly IPlaybackRuntimeState _runtimeState;
    private readonly ISkinResourceProvider _skinResources;
    private string? _beatmapFolder;
    private string? _musicPath;
    private int _musicCacheRequested;
    private IBeatmapResourceCatalog? _beatmapResourceCatalog;

    private readonly AsyncSequentialWorker _cachingWorker;
    private readonly AsyncSequentialWorker _skinCachingWorker;

    public GameplayAudioService(ILogger<GameplayAudioService> logger,
        SyncSessionContext syncSessionContext,
        AppSettings appSettings,
        IPlaybackEngine playbackEngine,
        AudioCacheManager audioCacheManager,
        IPlaybackRuntimeState runtimeState,
        ISkinResourceProvider skinResources)
    {
        _logger = logger;
        _syncSessionContext = syncSessionContext;
        _appSettings = appSettings;
        _playbackEngine = playbackEngine;
        _audioCacheManager = audioCacheManager;
        _runtimeState = runtimeState;
        _skinResources = skinResources;

        _cachingWorker = new AsyncSequentialWorker(_logger, "GameplayAudioServiceWorker");
        _skinCachingWorker = new AsyncSequentialWorker(_logger, "GameplaySkinAudioServiceWorker");
        _runtimeState.SelectedSkinChanged += OnSelectedSkinChanged;
        _skinResources.ResourcesChanged += OnSkinResourcesChanged;
    }

    private void OnSelectedSkinChanged()
    {
        _logger.LogInformation("Skin changed, clearing gameplay audio service caches.");
        ClearCaches();
        PrecacheSkinInBackground(invalidateExisting: true);
    }

    private void OnSkinResourcesChanged()
    {
        _logger.LogInformation("Skin resources changed, refreshing gameplay skin audio cache.");
        PrecacheSkinInBackground(invalidateExisting: true);
    }

    public void SetContext(string? beatmapFolder, string? audioFilename,
        IBeatmapResourceCatalog? beatmapResourceCatalog = null)
    {
        _beatmapFolder = beatmapFolder;
        _musicPath = ResolveMusicPath(beatmapFolder, audioFilename, beatmapResourceCatalog);
        Volatile.Write(ref _musicCacheRequested, 0);
        _beatmapResourceCatalog = beatmapResourceCatalog;
    }

    public void ClearCaches()
    {
        _osuAudioFileCache = new OsuAudioFileCache();
        _audioCacheManager.ClearAll();
        Volatile.Write(ref _musicCacheRequested, 0);
        // A worker may still be decoding for the previous device. Its results stay in its own maps.
        _mappings = new AudioMappings();
    }

    public bool TryGetAudioByNode(PlaybackEvent node, [NotNullWhen(true)] out CachedAudio? cachedAudio)
    {
        return _mappings.ByNode.TryGetValue(node, out cachedAudio);
    }

    public bool TryGetCachedAudio(string filenameWithoutExt, out CachedAudio? cachedAudio)
    {
        return _mappings.ByFilename.TryGetValue(filenameWithoutExt, out cachedAudio);
    }

    internal static string? ResolveMusicPath(string? folder, string? filename, IBeatmapResourceCatalog? catalog)
    {
        if (string.IsNullOrWhiteSpace(filename)) return null;
        if (catalog?.TryResolveAudio(filename, out var mapped) == true) return mapped.Path;
        return string.IsNullOrWhiteSpace(folder) ? null : Path.Combine(folder, filename);
    }

    internal CachedAudio? GetCachedMusic()
    {
        if (_musicPath is not { } path) return null;
        if (_audioCacheManager.TryGet(path, _playbackEngine.EngineWaveFormat, out var cached)) return cached;

        // A device or skin change invalidates cached PCM while the session can still be active.
        PrecacheMusicInBackground();
        return null;
    }

    public void PrecacheMusicAndSkinInBackground()
    {
        if (_beatmapFolder == null)
        {
            _logger.LogWarning("Beatmap folder is null, stop adding cache.");
            return;
        }

        if (_playbackEngine.CurrentDevice == null)
        {
            _logger.LogWarning("AudioEngine is null, stop adding cache.");
            return;
        }

        PrecacheSkinInBackground(invalidateExisting: false);
        if (_appSettings.Sync.EnableMixSync) PrecacheMusicInBackground();
    }

    private void PrecacheMusicInBackground()
    {
        if (_musicPath is not { } musicPath || _playbackEngine.CurrentDevice == null ||
            Interlocked.Exchange(ref _musicCacheRequested, 1) != 0) return;

        var waveFormat = _playbackEngine.EngineWaveFormat;
        _cachingWorker.Enqueue(async token =>
        {
            if (token.IsCancellationRequested) return;
            var (_, status) = await _audioCacheManager.GetOrCreateOrEmptyFromFileAsync(musicPath, waveFormat);
            if (status == CacheGetStatus.Failed)
                _logger.LogWarning("Caching music failed for {Path}", musicPath);
            else
                _logger.LogDebug("Music cache {Status} for {Path}", status, musicPath);
        });
    }

    private void PrecacheSkinInBackground(bool invalidateExisting)
    {
        if (_beatmapFolder == null || _playbackEngine.CurrentDevice == null)
        {
            return;
        }

        var folder = _beatmapFolder;
        var skinFolder = _runtimeState.SelectedSkinFolder;
        var mappings = _mappings;
        var waveFormat = _playbackEngine.EngineWaveFormat;

        _skinCachingWorker.Enqueue(async token =>
        {
            try
            {
                foreach (var skinAudioFile in s_skinAudioFiles)
                {
                    if (token.IsCancellationRequested || mappings != _mappings) break;

                    if (invalidateExisting)
                    {
                        mappings.ByFilename.TryRemove(skinAudioFile, out _);
                    }

                    await AddSkinCacheAsync(mappings, skinAudioFile, folder, skinFolder, waveFormat);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred during skin caching.");
            }
        });
    }

    public void PrecacheHitsoundsRangeInBackground(
        int startTime,
        int endTime,
        IEnumerable<PlaybackEvent> playableNodes,
        [CallerArgumentExpression("playableNodes")]
        string? expression = null)
    {
        if (_beatmapFolder == null)
        {
            _logger.LogWarning("Beatmap folder is null, stop adding cache.");
            return;
        }

        if (_playbackEngine.CurrentDevice == null)
        {
            _logger.LogWarning("AudioEngine is null, stop adding cache.");
            return;
        }

        if (playableNodes is System.Collections.IList { Count: 0 })
        {
            _logger.LogWarning($"{expression} has no hitsounds, stop adding cache.");
            return;
        }

        var folder = _beatmapFolder;
        var mappings = _mappings;
        var waveFormat = _playbackEngine.EngineWaveFormat;
        var skinFolder = _runtimeState.SelectedSkinFolder;

        _cachingWorker.Enqueue(async token =>
        {
            using var _ = DebugUtils.CreateTimer($"CacheAudio {startTime}~{endTime}", _logger);
            var nodesToCache = playableNodes.Where(k => k.Offset >= startTime && k.Offset < endTime).ToList();

            try
            {
                foreach (var node in nodesToCache)
                {
                    if (token.IsCancellationRequested || mappings != _mappings) break;
                    await AddHitsoundCacheAsync(mappings, node, folder, skinFolder, waveFormat);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred during hitsound caching.");
            }
        });
    }

    public Task<CachedAudio?> AddSkinCacheAsync(string filenameWithoutExt, string beatmapFolder,
        string skinFolder, WaveFormat waveFormat) =>
        AddSkinCacheAsync(_mappings, filenameWithoutExt, beatmapFolder, skinFolder, waveFormat);

    private async Task<CachedAudio?> AddSkinCacheAsync(
        AudioMappings mappings,
        string filenameWithoutExt,
        string beatmapFolder,
        string skinFolder,
        WaveFormat waveFormat)
    {
        if (mappings.ByFilename.TryGetValue(filenameWithoutExt, out var value)) return value;

        string category;
        var filename = _osuAudioFileCache.GetFileUntilFind(beatmapFolder, filenameWithoutExt, out var resourceOwner);

        CachedAudio? result;
        if (TryResolveBeatmapAudioPath(beatmapFolder, filenameWithoutExt, out var beatmapPath))
        {
            category = BeatmapCacheIdentifier;
            result = await LoadAndCacheAudioAsync(beatmapPath, category, waveFormat);
        }
        else if (resourceOwner == ResourceOwner.UserSkin)
        {
            category = UserCacheIdentifier;
            result = await ResolveAndLoadSkinAudioAsync(
                filenameWithoutExt,
                skinFolder,
                category,
                waveFormat,
                createEmptyWhenMissing: false);
        }
        else
        {
            category = BeatmapCacheIdentifier;
            var path = ResolveBeatmapFilePath(beatmapFolder, filename);
            result = await LoadAndCacheAudioAsync(path, category, waveFormat);
        }

        if (result != null)
        {
            mappings.ByFilename.TryAdd(filenameWithoutExt, result);
        }

        return result;
    }

    public Task AddHitsoundCacheAsync(PlaybackEvent playbackEvent, string beatmapFolder, string skinFolder,
        WaveFormat waveFormat) =>
        AddHitsoundCacheAsync(_mappings, playbackEvent, beatmapFolder, skinFolder, waveFormat);

    private async Task AddHitsoundCacheAsync(
        AudioMappings mappings,
        PlaybackEvent playbackEvent,
        string beatmapFolder,
        string skinFolder,
        WaveFormat waveFormat)
    {
        if (!_syncSessionContext.IsStarted)
        {
            _logger.LogWarning("Isn't started, stop adding cache.");
            return;
        }

        if (playbackEvent.Filename == null)
        {
            if (playbackEvent is SampleEvent)
            {
                _logger.LogWarning("Filename is null, add null cache.");
            }

            var cacheResult = await _audioCacheManager.GetOrCreateEmptyAsync("null", waveFormat);
            mappings.ByNode.TryAdd(playbackEvent, cacheResult.CachedAudio!);
            return;
        }

        string category;
        CachedAudio result;

        if (playbackEvent.ResourceOwner == ResourceOwner.UserSkin)
        {
            category = UserCacheIdentifier;
            result = (await ResolveAndLoadSkinAudioAsync(
                playbackEvent.Filename,
                skinFolder,
                category,
                waveFormat,
                createEmptyWhenMissing: true))!;
        }
        else
        {
            category = BeatmapCacheIdentifier;
            var path = ResolveBeatmapFilePath(beatmapFolder, playbackEvent.Filename);
            result = await LoadAndCacheAudioAsync(path, category, waveFormat);
        }

        mappings.ByNode.TryAdd(playbackEvent, result);
        mappings.ByFilename.TryAdd(playbackEvent.Filename, result);
    }

    private string ResolveBeatmapFilePath(string beatmapFolder, string filename)
    {
        if (_beatmapResourceCatalog?.TryResolve(filename, out var mappedFile) == true)
        {
            return mappedFile.Path;
        }

        return Path.Combine(beatmapFolder, filename);
    }

    private bool TryResolveBeatmapAudioPath(string beatmapFolder, string filenameWithoutExt, out string path)
    {
        if (_beatmapResourceCatalog?.TryResolveAudio(filenameWithoutExt, out var mappedFile) == true)
        {
            path = mappedFile.Path;
            return true;
        }

        var filename = _osuAudioFileCache.GetFileUntilFind(beatmapFolder, filenameWithoutExt, out var resourceOwner);
        if (resourceOwner == ResourceOwner.Beatmap)
        {
            path = ResolveBeatmapFilePath(beatmapFolder, filename);
            return true;
        }

        path = string.Empty;
        return false;
    }

    private async Task<CachedAudio?> ResolveAndLoadSkinAudioAsync(
        string filenameKey,
        string skinFolder,
        string category,
        WaveFormat waveFormat,
        bool createEmptyWhenMissing)
    {
        var filename = _osuAudioFileCache.GetFileUntilFind(skinFolder, filenameKey, out var resourceOwner);
        if (resourceOwner == ResourceOwner.Beatmap) // Here means file exists in skin folder
        {
            var path = Path.Combine(skinFolder, filename);
            return await LoadAndCacheAudioAsync(path, category, waveFormat);
        }

        if (skinFolder == "{internal}")
        {
            var dynamicKey = $"internal://dynamic/{filenameKey}";
            return _audioCacheManager.CreateDynamic(dynamicKey, waveFormat);
        }

        // Lazer user skins: resolve via the skin's resource catalog (file-to-path mappings
        // received from the lazer IPC). The skinFolder is a virtual key, not a real directory.
        if (_skinResources.TryGetSkinCatalog(skinFolder, out var skinCatalog) &&
            skinCatalog.TryResolveAudio(filenameKey, out var skinResource))
        {
            return await LoadAndCacheAudioAsync(skinResource.Path, category, waveFormat);
        }

        // Lazer built-in skins: use per-skin extracted resources with classic → triangles fallback.
        // For custom lazer skins that didn't have the sample, fall back to classic sounds.
        var lazerSkinFolder = skinFolder.StartsWith("{lazer-", StringComparison.OrdinalIgnoreCase)
            ? skinFolder
            : "{lazer-classic}";
        if (_skinResources.TryGetLazerResource(lazerSkinFolder, filenameKey, out var lazerBytes))
        {
            var key = $"lazer://{lazerSkinFolder}/{filenameKey}";
            using var stream = new MemoryStream(lazerBytes);
            return await LoadAndCacheAudioFromStreamAsync(key, stream, category, waveFormat);
        }

        // Stable fallback (osu!gameplay.dll resources)
        if (_skinResources.TryGetStableResource(filenameKey, out var bytes))
        {
            var key = $"internal://{filenameKey}";
            using var stream = new MemoryStream(bytes);
            return await LoadAndCacheAudioFromStreamAsync(key, stream, category, waveFormat);
        }

        _logger.LogWarning("Skin audio not found in skin or resources: {FilenameKey}", filenameKey);
        if (!createEmptyWhenMissing)
        {
            return null;
        }

        var empty = await _audioCacheManager.GetOrCreateEmptyAsync(filenameKey, waveFormat, category);
        return empty.CachedAudio!;
    }

    private async Task<CachedAudio> LoadAndCacheAudioFromStreamAsync(string key, Stream stream, string category,
        WaveFormat waveFormat)
    {
        var (result, status) = await _audioCacheManager.GetOrCreateOrEmptyAsync(key, stream, waveFormat, category);
        if (status == CacheGetStatus.Failed)
        {
            _logger.LogWarning("Caching effect failed: {Key}", key);
        }
        else if (status == CacheGetStatus.Hit)
        {
            _logger.LogTrace("Got effect cache: {Key}", key);
        }
        else if (status == CacheGetStatus.Created)
        {
            _logger.LogDebug("Cached effect: {Key}", key);
        }

        return result!;
    }

    private async Task<CachedAudio> LoadAndCacheAudioAsync(string path, string category, WaveFormat waveFormat)
    {
        var (result, status) = await _audioCacheManager.GetOrCreateOrEmptyFromFileAsync(path, waveFormat, category);
        if (status == CacheGetStatus.Failed)
        {
            var file = (File.Exists(path) ? path : "FileNotFound");
            _logger.LogWarning("Caching effect failed: {File}", file);
        }
        else if (status == CacheGetStatus.Hit)
        {
            _logger.LogTrace("Got effect cache: {Path}", path);
        }
        else if (status == CacheGetStatus.Created)
        {
            _logger.LogDebug("Cached effect: {Path}", path);
        }

        return result!;
    }

    public void Dispose()
    {
        _runtimeState.SelectedSkinChanged -= OnSelectedSkinChanged;
        _skinResources.ResourcesChanged -= OnSkinResourcesChanged;
        _cachingWorker.Dispose();
        _skinCachingWorker.Dispose();
    }
}
