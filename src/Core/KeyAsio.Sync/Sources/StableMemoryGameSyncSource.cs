using KeyAsio.Configuration.Models;

namespace KeyAsio.Sync.Sources;

public sealed class StableMemoryGameSyncSource : IGameSyncSource
{
    private readonly MemoryScan? _memoryScan;
    private readonly MemoryReadObject _memory;
    private readonly GameSyncSnapshot _snapshot;
    private readonly Lock _snapshotLock = new();
    private bool _started;
    private bool _memoryScanSuppressed;
    private int _generalInterval;
    private int _timingInterval;

    public StableMemoryGameSyncSource(MemoryScan memoryScan) : this(memoryScan.MemoryReadObject)
    {
        _memoryScan = memoryScan;
    }

    // Manual input for deterministic replay. No process discovery or background tasks.
    internal StableMemoryGameSyncSource(MemoryReadObject memory)
    {
        _memory = memory;
        _snapshot = new GameSyncSnapshot { ClientType = ClientType };
        UpdateSnapshot();
        CurrentSnapshot = _snapshot;
    }

    public string Name => "osu!stable memory";
    public GameClientType ClientType => GameClientType.Stable;
    public int Priority => 0;
    public bool IsAvailable => _started;
    public GameSyncSnapshot CurrentSnapshot { get; private set; }

    public event Action<IGameSyncSource, bool>? AvailabilityChanged;
    public event Action<IGameSyncSource, GameSyncSnapshot>? SnapshotReceived;

    public void ConfigureIntervals(int generalInterval, int timingInterval)
    {
        _generalInterval = generalInterval;
        _timingInterval = timingInterval;

        if (_started)
        {
            _memoryScan?.UpdateIntervals(generalInterval, timingInterval);
        }
    }

    public void SetMemoryScanSuppressed(bool suppressed)
    {
        // Lazer can suppress the reader from its IPC thread during an in-flight scan.
        lock (_snapshotLock)
        {
            if (_memoryScanSuppressed == suppressed) return;

            _memoryScanSuppressed = suppressed;
            _memoryScan?.SetScanSuppressed(suppressed);

            if (suppressed)
            {
                _snapshot.ResetToNotRunning(ClientType);
                SnapshotReceived?.Invoke(this, _snapshot);
            }
        }
    }

    public void Start()
    {
        if (_started) return;

        _memory.FrameChanged += PublishSnapshot;
        _started = true;
        PublishSnapshot();
        _memoryScan?.Start(_generalInterval, _timingInterval);
        AvailabilityChanged?.Invoke(this, true);
    }

    public async Task StopAsync()
    {
        if (!_started) return;

        if (_memoryScan != null) await _memoryScan.StopAsync();
        _started = false;
        _memory.FrameChanged -= PublishSnapshot;
        _snapshot.ResetToNotRunning(ClientType);
        AvailabilityChanged?.Invoke(this, false);
    }

    private void PublishSnapshot()
    {
        lock (_snapshotLock)
        {
            if (!_started || _memoryScanSuppressed) return;
            UpdateSnapshot();
            SnapshotReceived?.Invoke(this, _snapshot);
        }
    }

    private void UpdateSnapshot()
    {
        var memory = _memory;
        var snapshot = _snapshot;
        snapshot.ProcessId = memory.ProcessId;
        snapshot.Username = memory.PlayerName;
        snapshot.PlayMods = memory.Mods;
        snapshot.IsReplay = memory.IsReplay;
        snapshot.Score = memory.Score;
        snapshot.Combo = memory.Combo;
        snapshot.Statistics = memory.Statistics;
        snapshot.HitErrors = memory.HitErrors;
        snapshot.Beatmap = memory.BeatmapIdentifier;
        snapshot.BeatmapResourceCatalog = null;
        snapshot.PlayTime = memory.PlayingTime;
        snapshot.ClockPending = memory.ClockPending;
        snapshot.Status = memory.OsuStatus;
    }
}
