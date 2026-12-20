using KeyAsio.Sync.Models;
using KeyAsio.Sync.Services;

namespace KeyAsio.Sync.States;

public sealed class NotRunningState(GameplaySessionManager session) : IGameState
{
    public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
    {
        session.Stop();
        return Task.CompletedTask;
    }
}
