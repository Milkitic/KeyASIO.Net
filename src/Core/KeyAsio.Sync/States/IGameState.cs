using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Sources;

namespace KeyAsio.Sync.States;

public interface IGameState
{
    Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from);

    Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from, CancellationToken cancellationToken)
        => EnterAsync(ctx, from);

    void Exit(SyncSessionContext ctx, OsuMemoryStatus to);

    void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused);

    void OnComboChanged(SyncSessionContext ctx, int oldCombo, int newCombo);
    void OnBeatmapChanged(SyncSessionContext ctx, BeatmapIdentifier beatmap);
    void OnModsChanged(SyncSessionContext ctx, Mods oldMods, Mods newMods);
}
