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
    SyncHitErrors? HitErrors = null)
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
    int? Retries = null);
