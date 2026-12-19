using Coosu.Beatmap;
using KeyAsio.Common;
using KeyAsio.Configuration;
using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Sync.Models;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.Services;

public class BeatmapHitsoundLoader
{
    private readonly ILogger<BeatmapHitsoundLoader> _logger;
    private readonly AppSettings _appSettings;
    private readonly GameplayAudioService _gameplayAudioService;

    private sealed record NodeLists(List<SampleEvent> Keys, List<PlaybackEvent> Playback);
    private NodeLists _nodes = new([], []);
    private int _nextCachingTime;

    public BeatmapHitsoundLoader(ILogger<BeatmapHitsoundLoader> logger, AppSettings appSettings,
        GameplayAudioService gameplayAudioService)
    {
        _logger = logger;
        _appSettings = appSettings;
        _gameplayAudioService = gameplayAudioService;
    }

    public IReadOnlyList<PlaybackEvent> PlaybackList => Volatile.Read(ref _nodes).Playback;
    public List<SampleEvent> KeyList => Volatile.Read(ref _nodes).Keys;

    public async Task<OsuFile?> InitializeNodeListsAsync(string folder, string diffFilename,
        IHitsoundSequencer hitsoundSequencer, Mods playMods, IBeatmapResourceCatalog? resourceCatalog = null)
    {
        // A new load can start before the previous one finishes. Its empty lists
        // also identify which load may publish completed events.
        var pending = new NodeLists([], []);
        Interlocked.Exchange(ref _nodes, pending);

        var beatmapSetContext = resourceCatalog != null
            ? new BeatmapSetContext(resourceCatalog)
            : new BeatmapSetContext(folder);
        using (DebugUtils.CreateTimer("InitFolder", _logger))
        {
            await beatmapSetContext.InitializeAsync(diffFilename,
                ignoreWaveFiles: _appSettings.Sync.Filters.DisableBeatmapHitsounds);
        }

        if (beatmapSetContext.OsuFiles.Count <= 0)
        {
            _logger.LogWarning("There is no available beatmaps after scanning. Directory: {Folder}; File: {Filename}",
                folder, diffFilename);
            return null;
        }

        var osuFile = beatmapSetContext.OsuFiles[0];

        using var _ = DebugUtils.CreateTimer("InitAudio", _logger);
        var hitsoundList = await beatmapSetContext.GetHitsoundNodesAsync(osuFile);
        await Task.Delay(100);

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

        var loaded = new NodeLists([], []);
        hitsoundSequencer.FillAudioList(hitsoundList, loaded.Keys, loaded.Playback);
        return ReferenceEquals(Interlocked.CompareExchange(ref _nodes, loaded, pending), pending)
            ? osuFile
            : null;
    }

    public void CacheAllHitsounds()
    {
        var nodes = Volatile.Read(ref _nodes);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(0, int.MaxValue, nodes.Keys);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(0, int.MaxValue, nodes.Playback);
    }

    public void ResetNodes(IHitsoundSequencer hitsoundSequencer, int playTime)
    {
        hitsoundSequencer.SeekTo(playTime); // slow
        var nodes = Volatile.Read(ref _nodes);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(0, 13000, nodes.Keys);
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(0, 13000, nodes.Playback);
        _nextCachingTime = 10000;
    }

    public void AdvanceCachingWindow(int newMs)
    {
        if (newMs > _nextCachingTime)
        {
            var nodes = Volatile.Read(ref _nodes);
            AddAudioCacheInBackground(_nextCachingTime, _nextCachingTime + 13000, nodes.Keys);
            AddAudioCacheInBackground(_nextCachingTime, _nextCachingTime + 13000, nodes.Playback);
            _nextCachingTime += 10000;
        }
    }

    private void AddAudioCacheInBackground(int startTime, int endTime, IEnumerable<PlaybackEvent> playableNodes)
    {
        _gameplayAudioService.PrecacheHitsoundsRangeInBackground(startTime, endTime, playableNodes);
    }
}
