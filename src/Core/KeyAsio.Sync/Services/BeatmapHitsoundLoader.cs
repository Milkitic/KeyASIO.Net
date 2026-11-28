using Coosu.Beatmap;
using KeyAsio.Common;
using KeyAsio.Configuration;
using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Plugins.Contracts.Sync;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.Services;

public class BeatmapHitsoundLoader
{
    private const int PrecacheWindowMs = 13000;
    private const int PrecacheStepMs = 10000;
    private const int PrecacheLookbehindMs = 1000;

    private readonly ILogger<BeatmapHitsoundLoader> _logger;
    private readonly AppSettings _appSettings;
    private readonly GameplayAudioService _gameplayAudioService;

    private readonly List<SampleEvent> _keyList = new();
    private readonly List<PlaybackEvent> _playbackList = new();
    private int _nextCachingTime;

    public BeatmapHitsoundLoader(ILogger<BeatmapHitsoundLoader> logger, AppSettings appSettings,
        GameplayAudioService gameplayAudioService)
    {
        _logger = logger;
        _appSettings = appSettings;
        _gameplayAudioService = gameplayAudioService;
    }

    public IReadOnlyList<PlaybackEvent> PlaybackList => _playbackList;
    public List<SampleEvent> KeyList => _keyList;

    public Task<OsuFile?> InitializeNodeListsAsync(string folder, string diffFilename,
        IHitsoundSequencer hitsoundSequencer, Mods playMods, IBeatmapResourceCatalog? resourceCatalog = null,
        CancellationToken cancellationToken = default)
        => InitializeNodeListsAsync(folder, diffFilename, _ => hitsoundSequencer, playMods, resourceCatalog,
            cancellationToken);

    public async Task<OsuFile?> InitializeNodeListsAsync(string folder, string diffFilename,
        Func<OsuFile, IHitsoundSequencer> sequencerResolver, Mods playMods,
        IBeatmapResourceCatalog? resourceCatalog = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var beatmapSetContext = resourceCatalog != null
            ? new BeatmapSetContext(resourceCatalog)
            : new BeatmapSetContext(folder);
        using (DebugUtils.CreateTimer("InitFolder", _logger))
        {
            await beatmapSetContext.InitializeAsync(diffFilename,
                ignoreWaveFiles: _appSettings.Sync.Filters.DisableBeatmapHitsounds).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (beatmapSetContext.OsuFiles.Count <= 0)
        {
            _logger.LogWarning("There is no available beatmaps after scanning. Directory: {Folder}; File: {Filename}",
                folder, diffFilename);
            return null;
        }

        var osuFile = beatmapSetContext.OsuFiles[0];

        using var _ = DebugUtils.CreateTimer("InitAudio", _logger);
        var hitsoundList = await beatmapSetContext.GetHitsoundNodesAsync(osuFile).ConfigureAwait(false);

        // Preserve osu!stable black-box settle delay before finalizing beatmap load, while allowing cancellation.
        await Task.Delay(100, cancellationToken).ConfigureAwait(false);

        var isNightcore = playMods != Mods.Unknown && (playMods & Mods.Nightcore) != 0;
        if (isNightcore || _appSettings.Sync.Playback.NightcoreBeats)
        {
            if (isNightcore)
            {
                _logger.LogInformation("Current Mods: {PlayMods}", playMods);
            }

            var list = NightcoreBeatGenerator.GetHitsoundNodes(osuFile, TimeSpan.Zero);
            hitsoundList.AddRange(list);
            hitsoundList = hitsoundList.OrderBy(k => k.Offset).ToList();
        }

        var hitsoundSequencer = sequencerResolver(osuFile);
        var nextKeyList = new List<SampleEvent>();
        var nextPlaybackList = new List<PlaybackEvent>();
        hitsoundSequencer.FillAudioList(hitsoundList, nextKeyList, nextPlaybackList);

        cancellationToken.ThrowIfCancellationRequested();

        _keyList.Clear();
        _keyList.AddRange(nextKeyList);
        _playbackList.Clear();
        _playbackList.AddRange(nextPlaybackList);
        return osuFile;
    }

    public void CacheAllHitsounds()
    {
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(0, int.MaxValue, _keyList);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(0, int.MaxValue, _playbackList);
    }

    public void ResetNodes(IHitsoundSequencer hitsoundSequencer, int playTime)
    {
        hitsoundSequencer.SeekTo(playTime); // slow
        var (cacheStart, cacheEnd, nextCachingTime) = CalculateInitialPrecacheWindow(playTime);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(cacheStart, cacheEnd, _keyList);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(cacheStart, cacheEnd, _playbackList);
        _nextCachingTime = nextCachingTime;
    }

    public void AdvanceCachingWindow(int newMs)
    {
        if (newMs > _nextCachingTime)
        {
            var windowStart = _nextCachingTime;
            var windowEnd = Math.Max(_nextCachingTime, newMs) + PrecacheWindowMs;
            AddAudioCacheInBackground(windowStart, windowEnd, _keyList);
            AddAudioCacheInBackground(windowStart, windowEnd, _playbackList);
            _nextCachingTime = Math.Max(_nextCachingTime + PrecacheStepMs, newMs + PrecacheStepMs);
        }
    }

    internal static (int CacheStart, int CacheEnd, int NextCachingTime) CalculateInitialPrecacheWindow(int playTime)
    {
        if (playTime <= 0)
        {
            return (Math.Min(0, playTime), PrecacheWindowMs, PrecacheStepMs);
        }

        var cacheStart = Math.Max(0, playTime - PrecacheLookbehindMs);
        return (cacheStart, playTime + PrecacheWindowMs, playTime + PrecacheStepMs);
    }

    private void AddAudioCacheInBackground(int startTime, int endTime, IEnumerable<PlaybackEvent> playableNodes)
    {
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(startTime, endTime, playableNodes);
    }
}
