using KeyAsio.Configuration.Models;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.States;

namespace KeyAsio.Sync;

public sealed class GameStateMachine(
    PlayingState playing, BrowsingState browsing, ResultsState results, NotRunningState offline)
{
    private readonly Lock _gate = new();
    private IGameState? _current;
    private bool _firstGameplayTick;

    internal static bool IsGameplay(GameClientType client, OsuMemoryStatus status) =>
        status == OsuMemoryStatus.Playing ||
        (client == GameClientType.Lazer && status == OsuMemoryStatus.BeatmapProcessing);

    internal static bool IsResults(OsuMemoryStatus status) => status is OsuMemoryStatus.ResultsScreen
        or OsuMemoryStatus.MultiResultsScreen or OsuMemoryStatus.TagCoopRanking or OsuMemoryStatus.TeamRanking;

    public Task TransitionToAsync(SyncSessionContext context, OsuMemoryStatus from, OsuMemoryStatus to)
    {
        IGameState target = to switch
        {
            _ when IsGameplay(context.ClientType, to) => playing,
            _ when IsResults(to) => results,
            OsuMemoryStatus.NotRunning or OsuMemoryStatus.Unknown or OsuMemoryStatus.GameShutdown => offline,
            _ => browsing
        };

        lock (_gate)
        {
            if (_current == target && target == browsing) return Task.CompletedTask;
            _current?.Exit(context, to);
            _current = target;
            _firstGameplayTick = target == playing;
            return target.EnterAsync(context, from);
        }
    }

    public void Tick(SyncSessionContext context, int previous, int current)
    {
        lock (_gate)
        {
            if (context.ClockPending) return;
            // The previous tick can belong to the preview or a different beatmap.
            if (_firstGameplayTick)
            {
                _firstGameplayTick = false;
                previous = current;
            }
            _current?.OnTick(context, previous, current, context.IsAudioPaused);
        }
    }

    public void OnComboChanged(SyncSessionContext context, int previous, int current)
    {
        lock (_gate) _current?.OnComboChanged(context, previous, current);
    }
}
