using KeyAsio.Sync.Events;
using KeyAsio.Sync.Models;

namespace KeyAsio.Sync.Sources;

/// <summary>
/// Single-writer state of the stable reader. Live polls and trace replay both call Apply.
/// Commit the complete frame before notifying any observer.
/// </summary>
public sealed class MemoryReadObject
{
    private readonly record struct Frame(
        int ProcessId,
        OsuMemoryStatus Status,
        int Time,
        BeatmapIdentifier Beatmap,
        string? PlayerName,
        Mods Mods,
        bool IsReplay,
        int Score,
        int Combo,
        SyncStatistics Statistics,
        SyncHitErrors HitErrors,
        bool ClockPending);

    private static readonly Frame Offline = new() { Status = OsuMemoryStatus.NotRunning, HitErrors = SyncHitErrors.Empty };
    private Frame _current = Offline;
    private string? _songsDirectory;
    private string? _folder;
    private int? _previewTime;
    private int? _firstPositiveTime;

    internal event Action<StableMemorySample>? Sampled;
    internal event Action? FrameChanged;
    public event ValueChangedEventHandler<string?>? PlayerNameChanged;
    public event ValueChangedEventHandler<int>? ComboChanged;
    public event ValueChangedEventHandler<int>? ScoreChanged;
    public event ValueChangedEventHandler<bool>? IsReplayChanged;
    public event ValueChangedEventHandler<OsuMemoryStatus>? OsuStatusChanged;
    public event ValueChangedEventHandler<int>? PlayingTimeChanged;
    public event ValueChangedEventHandler<Mods>? ModsChanged;
    public event ValueChangedEventHandler<int>? ProcessIdChanged;
    public event ValueChangedEventHandler<BeatmapIdentifier>? BeatmapIdentifierChanged;
    public event ValueChangedEventHandler<SyncStatistics>? StatisticsChanged;
    public event ValueChangedEventHandler<SyncHitErrors>? HitErrorsChanged;

    public string? PlayerName => _current.PlayerName;
    public int Combo => _current.Combo;
    public int Score => _current.Score;
    public bool IsReplay => _current.IsReplay;
    public OsuMemoryStatus OsuStatus => _current.Status;
    public int PlayingTime => _current.Time;
    internal bool ClockPending => _current.ClockPending;
    public Mods Mods => _current.Mods;
    public int ProcessId => _current.ProcessId;
    public SyncStatistics Statistics => _current.Statistics;
    public SyncHitErrors HitErrors => _current.HitErrors;
    public BeatmapIdentifier BeatmapIdentifier => _current.Beatmap;

    internal StableReadDecision Apply(in StableMemorySample sample)
    {
        Sampled?.Invoke(sample);
        if (sample.ProcessId == 0)
        {
            _songsDirectory = _folder = null;
            _previewTime = _firstPositiveTime = null;
            if (_current != Offline) Commit(Offline);
            return StableReadDecision.Disconnected;
        }

        if (!sample.IsConsistent)
            return sample.RawStatus == null || sample.General?.StatusAfter == null
                ? StableReadDecision.StatusUnavailable
                : StableReadDecision.ModeChangedDuringPoll;
        var previous = _current.ProcessId == sample.ProcessId ? _current : Offline;
        var status = sample.RawStatus is >= 0 and <= (int)OsuMemoryStatus.Charts
            ? (OsuMemoryStatus)sample.RawStatus.Value
            : OsuMemoryStatus.Unknown;
        var general = sample.General;
        if (general == null && status != previous.Status) return StableReadDecision.MissingGeneral;
        var decision = status == OsuMemoryStatus.Unknown ? StableReadDecision.InvalidMode : StableReadDecision.Updated;

        var beatmap = previous.Beatmap;
        if (general != null)
        {
            if (!string.IsNullOrWhiteSpace(general.SongsDirectory) &&
                !string.IsNullOrWhiteSpace(general.FolderName) &&
                !string.IsNullOrWhiteSpace(general.OsuFileName))
            {
                if (general.SongsDirectory != _songsDirectory || general.FolderName != _folder ||
                    general.OsuFileName != beatmap.Filename)
                {
                    _songsDirectory = general.SongsDirectory;
                    _folder = general.FolderName;
                    beatmap = new BeatmapIdentifier(Path.Combine(_songsDirectory, _folder), general.OsuFileName);
                }
            }
            else if (status != previous.Status ||
                     (general.OsuFileName == string.Empty && status != OsuMemoryStatus.Playing))
            {
                beatmap = default;
            }
        }

        // Preserve the previous clock across a short read during player construction.
        if (status != OsuMemoryStatus.Playing || previous.ProcessId != sample.ProcessId)
            _previewTime = null;
        else if (previous.Status is OsuMemoryStatus.MainView or OsuMemoryStatus.SongSelection
                 or OsuMemoryStatus.EditSongSelection or OsuMemoryStatus.MultiSongSelection)
            _previewTime = previous.Time > 0 ? previous.Time : null;

        // The mode is committed before the player is constructed. Do not start
        // gameplay with the selection screen's beatmap or its preview clock.
        if (status == OsuMemoryStatus.Playing && previous.Status != status &&
            (beatmap == default || sample.AudioTime == null))
        {
            decision = beatmap == default ? StableReadDecision.WaitingForBeatmap : StableReadDecision.WaitingForTime;
            status = OsuMemoryStatus.Unknown;
        }

        bool playing = status == OsuMemoryStatus.Playing;
        bool continuing = playing && previous.Status == status && previous.Beatmap == beatmap;
        var play = continuing ? previous : Offline;
        var data = sample.Play ?? new StablePlayData(general?.Score, general?.Combo, general?.ScoreProcessor,
            general?.ScoreV2);
        var score = data is { ScoreProcessor: not null and not 0, ScoreV2: > 0 }
            ? data.ScoreV2.Value
            : data.Score ?? play.Score;

        // Stable can publish Play while the previous preview is still driving AudioTime.
        // Allow preloading, but keep that clock and its final stray update out of gameplay.
        bool pending = playing && _previewTime.HasValue;
        if (!continuing) _firstPositiveTime = null;
        if (pending)
        {
            bool scored = score > 0 || data.Combo > 0 || sample.Statistics is { } stats && stats != SyncStatistics.Empty;
            bool advancing = sample.AudioTime > 0 && _firstPositiveTime < sample.AudioTime;
            pending = !scored && sample.AudioTime is not < 0 && !advancing;
            _firstPositiveTime = sample.AudioTime > 0 &&
                                 (sample.AudioTime < _previewTime || data.Combo != null || sample.Statistics != null)
                ? sample.AudioTime
                : null;
            if (pending) decision = StableReadDecision.WaitingForTime;
            else _previewTime = null;
        }

        var errors = sample.HitErrors ?? new SyncHitErrors(play.HitErrors.Index, []);
        if (errors.Index == play.HitErrors.Index && errors.Values.AsSpan().SequenceEqual(play.HitErrors.Values))
            errors = play.HitErrors;

        var next = new Frame(sample.ProcessId, status, pending ? 0 : sample.AudioTime ?? previous.Time, beatmap,
            general?.Username ?? previous.PlayerName, (Mods?)general?.Mods ?? previous.Mods,
            playing && (general?.IsReplay ?? play.IsReplay),
            playing ? score : 0, playing ? data.Combo ?? play.Combo : 0,
            playing ? sample.Statistics ?? play.Statistics : SyncStatistics.Empty,
            playing ? errors : SyncHitErrors.Empty, pending);
        if (next == _current)
            return decision == StableReadDecision.Updated ? StableReadDecision.Unchanged : decision;
        Commit(next);
        return decision;
    }

    private void Commit(in Frame next)
    {
        var old = _current;
        _current = next;
        FrameChanged?.Invoke();

        // Legacy per-field notifications are used by the diagnostic chart.
        if (old.ProcessId != next.ProcessId) ProcessIdChanged?.Invoke(old.ProcessId, next.ProcessId);
        if (old.PlayerName != next.PlayerName) PlayerNameChanged?.Invoke(old.PlayerName, next.PlayerName);
        if (old.Mods != next.Mods) ModsChanged?.Invoke(old.Mods, next.Mods);
        if (old.IsReplay != next.IsReplay) IsReplayChanged?.Invoke(old.IsReplay, next.IsReplay);
        if (old.Score != next.Score) ScoreChanged?.Invoke(old.Score, next.Score);
        if (old.Beatmap != next.Beatmap) BeatmapIdentifierChanged?.Invoke(old.Beatmap, next.Beatmap);
        if (old.Time != next.Time) PlayingTimeChanged?.Invoke(old.Time, next.Time);
        if (old.Statistics != next.Statistics) StatisticsChanged?.Invoke(old.Statistics, next.Statistics);
        if (old.HitErrors != next.HitErrors) HitErrorsChanged?.Invoke(old.HitErrors, next.HitErrors);
        if (old.Status != next.Status) OsuStatusChanged?.Invoke(old.Status, next.Status);
        if (old.Combo != next.Combo) ComboChanged?.Invoke(old.Combo, next.Combo);
    }
}
