using KeyAsio.Sync.Models;

namespace KeyAsio.Sync.Sources;

internal enum StableReadDecision
{
    Updated,
    Unchanged,
    Disconnected,
    StatusUnavailable,
    ModeChangedDuringPoll,
    MissingGeneral,
    InvalidMode,
    WaitingForBeatmap,
    WaitingForTime
}

// One poll, before any fallback or state interpretation. A missing field is a failed
// read, never an implicit zero. Timing-only polls omit General altogether.
internal readonly record struct StableMemorySample(
    long AtMs,
    int ProcessId,
    int? RawStatus = null,
    int? AudioTime = null,
    StableGeneralData? General = null,
    SyncStatistics? Statistics = null,
    SyncHitErrors? HitErrors = null,
    StablePlayData? Play = null,
    StableInputBatch? Input = null,
    StableReplayHeader? ReplayHeader = null,
    double? ReplayLife = null,
    StableObjectStart[]? ObjectStarts = null)
{
    public bool IsConsistent => RawStatus.HasValue && (General == null || General.StatusAfter == RawStatus);
}

internal sealed record StableGeneralData(
    int? StatusAfter,
    string? SongsDirectory = null,
    string? FolderName = null,
    string? OsuFileName = null,
    string? Username = null,
    int? Mods = null,
    bool? IsReplay = null,
    int? Score = null,
    ushort? Combo = null,
    int? ScoreProcessor = null,
    int? ScoreV2 = null,
    int? Retries = null,
    int? GameMode = null,
    string? BeatmapMd5 = null,
    float? AR = null,
    float? OD = null,
    float? CS = null,
    float? HP = null);

// General retains the original score fields for reading existing traces.
internal readonly record struct StablePlayData(
    int? Score, ushort? Combo, int? ScoreProcessor = null, int? ScoreV2 = null,
    int? MaxCombo = null, double? Health = null);

// Client replay time is independent of the wall time at which we observed the list.
internal readonly record struct StableInputFrame(int Time, float X, float Y, int Buttons);

internal readonly record struct StableInputBatch(int FirstIndex, StableInputFrame[] Frames);

// The .osr header contains final totals, not per-frame judgement or combo data.
internal sealed record StableReplayHeader(int Version, int Score, int MaxCombo, SyncStatistics Statistics);
internal readonly record struct StableObjectStart(int Index, int Time, string Type, float X, float Y);
