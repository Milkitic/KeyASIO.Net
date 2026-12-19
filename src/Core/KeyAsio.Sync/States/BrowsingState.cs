using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Music;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;
using NAudio.Wave;

namespace KeyAsio.Sync.States;

public sealed class BrowsingState(
    GameplaySessionManager session,
    AppSettings settings,
    IPlaybackEngine engine,
    SongPreviewPlayer preview) : IGameState
{
    private const int PauseThreshold = 20;
    private int _stationaryTicks;
    private BeatmapIdentifier _selection;
    private string? _catalogKey;
    private IWavePlayer? _device;

    public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
    {
        session.Stop();
        return Task.CompletedTask;
    }

    public void Exit(SyncSessionContext ctx, OsuMemoryStatus to)
    {
        _selection = default;
        _catalogKey = null;
        _stationaryTicks = 0;
        _device = null;
        _ = to switch
        {
            OsuMemoryStatus.Playing or OsuMemoryStatus.BeatmapProcessing => preview.StopAsync(500, lowPass: true),
            OsuMemoryStatus.NotRunning => preview.StopAsync(2000),
            _ => preview.StopAsync(200)
        };
    }

    public void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused)
    {
        var device = engine.CurrentDevice;
        if (!settings.Sync.EnableMixSync || !settings.Sync.EnableSync || device == null || ctx.Beatmap == default ||
            ctx.OsuStatus is not (OsuMemoryStatus.MainView or OsuMemoryStatus.SongSelection
                or OsuMemoryStatus.EditSongSelection or OsuMemoryStatus.MultiSongSelection))
        {
            if (_selection != default)
            {
                _selection = default;
                _catalogKey = null;
                _device = null;
                _ = preview.StopAsync();
            }
            return;
        }

        var catalog = ctx.BeatmapResourceCatalog;
        if (_selection != ctx.Beatmap || _catalogKey != catalog?.CacheKey || _device != device)
        {
            if (_device != null && _device != device) _ = preview.StopAsync();
            _device = device;
            _selection = ctx.Beatmap;
            _catalogKey = catalog?.CacheKey;
            _stationaryTicks = 0;
            preview.SetPaused(false);
            _ = preview.SelectAsync(_selection, catalog);
            return;
        }

        if (prevMs != currMs)
        {
            if (_stationaryTicks == PauseThreshold) preview.SetPaused(false);
            _stationaryTicks = 0;
        }
        else if (_stationaryTicks < PauseThreshold && ++_stationaryTicks == PauseThreshold)
        {
            preview.SetPaused(true);
        }
    }
}
