using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.States;

namespace KeyAsio.Sync;

public class GameStateMachine
{
    private readonly Dictionary<OsuMemoryStatus, IGameState> _states;
    private readonly OsuMemoryStatus _fallbackStatus;
    private IGameState? _current;
    private int _currentStatus = (int)OsuMemoryStatus.NotRunning;

    public IGameState? Current => Volatile.Read(ref _current);
    public OsuMemoryStatus CurrentStatus => (OsuMemoryStatus)Volatile.Read(ref _currentStatus);

    public GameStateMachine(Dictionary<OsuMemoryStatus, IGameState> states)
        : this(states, OsuMemoryStatus.SongSelection)
    {
    }

    public GameStateMachine(Dictionary<OsuMemoryStatus, IGameState> states, OsuMemoryStatus fallbackStatus)
    {
        _states = states;
        _fallbackStatus = fallbackStatus;
    }

    public async Task TransitionToAsync(SyncSessionContext ctx, OsuMemoryStatus next,
        CancellationToken cancellationToken = default)
    {
        var from = CurrentStatus;
        if (!TryResolveTarget(next, out var resolvedStatus, out var target))
        {
            return;
        }

        ExitCurrent(ctx, next);
        await EnterTargetAsync(ctx, from, resolvedStatus, target, cancellationToken).ConfigureAwait(false);
    }

    public void ExitCurrent(SyncSessionContext ctx, OsuMemoryStatus next)
    {
        var previous = Interlocked.Exchange(ref _current, null);
        previous?.Exit(ctx, next);
        Volatile.Write(ref _currentStatus, (int)next);
    }

    public async Task EnterFromAsync(SyncSessionContext ctx, OsuMemoryStatus from, OsuMemoryStatus next,
        CancellationToken cancellationToken = default)
    {
        if (!TryResolveTarget(next, out var resolvedStatus, out var target))
        {
            return;
        }

        await EnterTargetAsync(ctx, from, resolvedStatus, target, cancellationToken).ConfigureAwait(false);
    }

    private bool TryResolveTarget(OsuMemoryStatus requestedStatus, out OsuMemoryStatus resolvedStatus,
        out IGameState target)
    {
        if (_states.TryGetValue(requestedStatus, out target!))
        {
            resolvedStatus = requestedStatus;
            return true;
        }

        // Unmapped statuses (e.g. MultiRoom, BeatmapProcessing, Unknown) fall back to browsing/song selection.
        if (_states.TryGetValue(_fallbackStatus, out target!))
        {
            resolvedStatus = _fallbackStatus;
            return true;
        }

        resolvedStatus = requestedStatus;
        target = null!;
        return false;
    }

    private async Task EnterTargetAsync(SyncSessionContext ctx, OsuMemoryStatus from, OsuMemoryStatus resolvedStatus,
        IGameState target, CancellationToken cancellationToken)
    {
        Volatile.Write(ref _current, target);
        Volatile.Write(ref _currentStatus, (int)resolvedStatus);
        await target.EnterAsync(ctx, from, cancellationToken).ConfigureAwait(false);
    }
}
