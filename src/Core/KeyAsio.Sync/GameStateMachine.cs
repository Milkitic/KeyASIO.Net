using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.States;

namespace KeyAsio.Sync;

public sealed class GameStateMachine(
    PlayingState playing, BrowsingState browsing, ResultsState results, NotRunningState offline)
{
    private readonly Lock _gate = new();
    private IGameState? _current;

    public Task TransitionToAsync(SyncSessionContext context, OsuMemoryStatus from, OsuMemoryStatus to)
    {
        IGameState target = to switch
        {
            OsuMemoryStatus.Playing or OsuMemoryStatus.BeatmapProcessing => playing,
            OsuMemoryStatus.ResultsScreen => results,
            OsuMemoryStatus.NotRunning or OsuMemoryStatus.Unknown or OsuMemoryStatus.GameShutdown => offline,
            _ => browsing
        };

        lock (_gate)
        {
            if (_current == target && target == browsing) return Task.CompletedTask;
            _current?.Exit(context, to);
            _current = target;
            return target.EnterAsync(context, from);
        }
    }

    public void Tick(SyncSessionContext context, int previous, int current)
    {
        lock (_gate) _current?.OnTick(context, previous, current, context.IsAudioPaused);
    }

    public void OnComboChanged(SyncSessionContext context, int previous, int current)
    {
        lock (_gate) _current?.OnComboChanged(context, previous, current);
    }
}
