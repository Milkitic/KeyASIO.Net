using System.Diagnostics;
using KeyAsio.Core.Memory.Utils;
using KeyAsio.Sync.AudioProviders;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Services;

namespace KeyAsio.Sync;

public sealed class SyncController : IDisposable
{
    private readonly SyncSessionContext _syncSessionContext;
    private readonly GameStateMachine _stateMachine;

    public SyncController(
        SyncSessionContext syncSessionContext,
        GameStateMachine stateMachine,
        GameplaySessionManager session,
        StandardHitsoundSequencer standard,
        TaikoHitsoundSequencer taiko,
        CatchHitsoundSequencer catchSequencer,
        ManiaHitsoundSequencer mania)
    {
        _syncSessionContext = syncSessionContext;
        _stateMachine = stateMachine;
        session.InitializeProviders(standard, taiko, catchSequencer, mania);
    }

    private CancellationTokenSource? _syncLoopCts;

    public void Start()
    {
        if (_syncLoopCts != null) return;
        _syncLoopCts = new CancellationTokenSource();
        var token = _syncLoopCts.Token;

        _syncSessionContext.OnComboChanged = OnComboChanged;
        _syncSessionContext.OnStatusChanged = OnStatusChanged;
        if (_syncSessionContext.OsuStatus != OsuMemoryStatus.Unknown)
            _ = OnStatusChanged(OsuMemoryStatus.NotRunning, _syncSessionContext.OsuStatus);
        Task.Factory.StartNew(() => RunSyncLoop(token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Stop()
    {
        if (_syncLoopCts == null) return;
        _syncSessionContext.OnComboChanged = null;
        _syncSessionContext.OnStatusChanged = null;
        _syncLoopCts.Cancel();
        _syncLoopCts.Dispose();
        _syncLoopCts = null;

        _ = OnStatusChanged(_syncSessionContext.OsuStatus, OsuMemoryStatus.NotRunning);
    }

    private void RunSyncLoop(CancellationToken token)
    {
        using var highPrecisionTimerScope = new HighPrecisionTimerScope();

        const long intervalMs = 2; // 500Hz
        var stopwatch = Stopwatch.StartNew();
        var nextTrigger = stopwatch.ElapsedMilliseconds;
        var oldTime = _syncSessionContext.PlayTime;

        while (!token.IsCancellationRequested)
        {
            var current = stopwatch.ElapsedMilliseconds;
            var wait = nextTrigger - current;

            if (wait > 0)
            {
                Thread.Sleep(Math.Max(0, (int)wait));
            }

            var newTime = _syncSessionContext.PlayTime;
            _stateMachine.Tick(_syncSessionContext, oldTime, newTime);
            oldTime = newTime;

            nextTrigger += intervalMs;

            if (stopwatch.ElapsedMilliseconds > nextTrigger + 50)
            {
                nextTrigger = stopwatch.ElapsedMilliseconds;
            }
        }
    }

    private Task OnComboChanged(int oldCombo, int newCombo)
    {
        _stateMachine.OnComboChanged(_syncSessionContext, oldCombo, newCombo);
        return Task.CompletedTask;
    }

    private Task OnStatusChanged(OsuMemoryStatus oldStatus, OsuMemoryStatus newStatus) =>
        _stateMachine.TransitionToAsync(_syncSessionContext, oldStatus, newStatus);

    public void Dispose()
    {
        Stop();
    }
}
