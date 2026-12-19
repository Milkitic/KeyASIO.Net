using KeyAsio.Plugins.Contracts.Sync;

namespace KeyAsio.Sync.States;

public interface IGameState
{
    Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from);
    void Exit(SyncSessionContext ctx, OsuMemoryStatus to) { }
    void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused) { }
    void OnComboChanged(SyncSessionContext ctx, int oldCombo, int newCombo) { }
}
