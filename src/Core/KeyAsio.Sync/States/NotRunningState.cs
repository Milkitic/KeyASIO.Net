using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;

namespace KeyAsio.Sync.States;

public class NotRunningState : IGameState
{
    private readonly GameplaySessionManager? _gameplaySessionManager;

    public NotRunningState()
        : this(null)
    {
    }

    public NotRunningState(GameplaySessionManager? gameplaySessionManager)
    {
        _gameplaySessionManager = gameplaySessionManager;
    }

    public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
    {
        if (ctx.IsStarted)
        {
            _gameplaySessionManager?.Stop();
        }

        return Task.CompletedTask;
    }

    public void Exit(SyncSessionContext ctx, OsuMemoryStatus to)
    {
    }

    public void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused)
    {
    }

    public void OnComboChanged(SyncSessionContext ctx, int oldCombo, int newCombo)
    {
    }

    public void OnBeatmapChanged(SyncSessionContext ctx, BeatmapIdentifier beatmap)
    {
    }

    public void OnModsChanged(SyncSessionContext ctx, Mods oldMods, Mods newMods)
    {
    }
}
