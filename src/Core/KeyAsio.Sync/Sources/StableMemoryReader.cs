using KeyAsio.Core.Memory;
using KeyAsio.Core.Memory.Configuration;
using KeyAsio.Core.Memory.Utils;
using KeyAsio.Sync.Models;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Sync.Sources;

/// <summary>Reads a single stable poll. No process discovery, timers or state notifications.</summary>
internal sealed class StableMemoryReader
{
    private readonly ISigScan _reader;
    private readonly MemoryContext _context;
    private readonly ILogger _logger;
    private readonly ValueDefinition? _status, _audioTime, _combo, _geki, _great, _katu, _ok, _meh, _miss;
    private readonly ValueDefinition? _score, _processor, _scoreV2, _health, _maxCombo, _replayFrames;
    private readonly bool _captureDiagnostics;
    private int _inputCursor;

    public StableMemoryReader(ISigScan reader, MemoryProfile profile, ILogger logger, bool captureDiagnostics = false)
    {
        _captureDiagnostics = captureDiagnostics;
        _reader = reader;
        _context = new MemoryContext(reader, profile);
        _logger = logger;
        _context.TryGetProfile("RawStatus", out _status);
        _context.TryGetProfile("AudioTime", out _audioTime);
        _context.TryGetProfile("Combo", out _combo);
        _context.TryGetProfile("Score", out _score);
        _context.TryGetProfile("ScoreProcessor", out _processor);
        _context.TryGetProfile("ScoreV2", out _scoreV2);
        _context.TryGetProfile("PlayerHealth", out _health);
        _context.TryGetProfile("MaxCombo", out _maxCombo);
        _context.TryGetProfile("ReplayFrames", out _replayFrames);
        _context.TryGetProfile("HitGeki", out _geki);
        _context.TryGetProfile("Hit300", out _great);
        _context.TryGetProfile("HitKatu", out _katu);
        _context.TryGetProfile("Hit100", out _ok);
        _context.TryGetProfile("Hit50", out _meh);
        _context.TryGetProfile("HitMiss", out _miss);
    }

    public bool TryScan()
    {
        _context.Scan();
        _context.BeginUpdate();
        return _context.TryGetValueDef<int>(_audioTime, out _) && _context.TryGetValueDef<int>(_status, out _);
    }

    public StableMemorySample Read(long atMs, int processId, string? songsDirectory,
        bool generalDue, MemoryReadObject previous)
    {
        // Pointers, particularly the ruleset and score, can change between timing polls.
        _context.BeginUpdate();
        if (!_context.TryGetValueDef<int>(_status, out var rawStatus))
            return new StableMemorySample(atMs, processId);

        var playing = rawStatus == (int)OsuMemoryStatus.Playing;
        var transition = previous.ProcessId != processId || rawStatus != (int)previous.OsuStatus;
        int? time = _context.TryGetValueDef<int>(_audioTime, out var t) ? t : null;
        var statistics = playing ? ReadStatistics() : null;
        StablePlayData? play = playing ? ReadPlayData() : null;
        var errors = playing ? ReadHitErrors(transition ? 0 : previous.HitErrors.Index) : null;
        StableInputBatch? input = null;
        if (_captureDiagnostics && playing && _context.TryGetValueDef<uint>(_replayFrames, out var list))
            input = StableInputReader.Read(_reader, (nint)list, transition ? 0 : _inputCursor);
        StableGeneralData? general = null;
        // A stable retry can construct a new player without leaving Play.
        // Refresh the slow fields on a rewind, but do not infer a new game from a seek.
        bool rewind = playing && (long)previous.PlayingTime - time > 100;
        if (generalDue || transition || rewind)
        {
            var folder = _context.GetString("FolderName");
            var filename = _context.GetString("OsuFileName");
            var username = _context.GetString("Username");
            var mods = _context.GetValue<int>("Mods");
            var replay = playing ? _context.GetValue<bool>("IsReplay") : null;
            var retries = playing ? _context.GetValue<int>("Retries") : null;
            var mode = _captureDiagnostics ? _context.GetValue<int>("GameMode") : null;
            var md5 = _captureDiagnostics ? _context.GetString("MD5") : null;
            var ar = Difficulty("AR");
            var od = Difficulty("OD");
            var cs = Difficulty("CS");
            var hp = Difficulty("HP");
            general = new StableGeneralData(ReadStatus(), songsDirectory, folder, filename, username, mods, replay,
                Retries: retries, GameMode: mode, BeatmapMd5: md5, AR: ar, OD: od, CS: cs, HP: hp);
        }
        else
        {
            // Carry the failed bracket in the trace even on a timing-only poll.
            var after = ReadStatus();
            if (after != rawStatus) general = new StableGeneralData(after);
        }

        var sample = new StableMemorySample(atMs, processId, rawStatus, time, general, statistics, errors, play, input);
        if (sample.IsConsistent)
        {
            if (!playing || transition) _inputCursor = 0;
            if (input is { } batch) _inputCursor = batch.FirstIndex + batch.Frames.Length;
        }
        return sample;
    }

    private float? Difficulty(string field) =>
        _captureDiagnostics && _context.TryGetValue<float>(field, out var value) && float.IsFinite(value) ? value : null;

    private StablePlayData ReadPlayData()
    {
        int? score = _context.TryGetValueDef<int>(_score, out var s) ? s : null;
        ushort? combo = _context.TryGetValueDef<ushort>(_combo, out var c) ? c : null;
        int? processor = _context.TryGetValueDef<int>(_processor, out var p) ? p : null;
        int? v2 = processor is not null and not 0 && _context.TryGetValueDef<int>(_scoreV2, out var v) ? v : null;
        int? max = _captureDiagnostics && _context.TryGetValueDef<int>(_maxCombo, out var m) ? m : null;
        double? health = _captureDiagnostics && _context.TryGetValueDef<double>(_health, out var h) &&
                         double.IsFinite(h) ? h : null;
        return new StablePlayData(score, combo, processor, v2, max, health);
    }

    private int? ReadStatus() => _context.TryGetValueDef<int>(_status, out var value) ? value : null;

    private SyncStatistics? ReadStatistics()
    {
        if (!_context.TryGetValueDef<ushort>(_geki, out var geki) ||
            !_context.TryGetValueDef<ushort>(_great, out var great) ||
            !_context.TryGetValueDef<ushort>(_katu, out var katu) ||
            !_context.TryGetValueDef<ushort>(_ok, out var ok) ||
            !_context.TryGetValueDef<ushort>(_meh, out var meh) ||
            !_context.TryGetValueDef<ushort>(_miss, out var miss))
            return null;

        return new SyncStatistics(geki, great, katu, ok, meh, miss);
    }

    private SyncHitErrors? ReadHitErrors(int lastIndex)
    {
        int safeLastIndex = Math.Max(0, lastIndex);

        if (_combo == null)
        {
            return null;
        }

        var scoreBase = _context.ResolveBaseAddress(_combo);
        if (scoreBase == IntPtr.Zero)
        {
            return null;
        }

        if (!MemoryReadHelper.TryGetPointer(_reader, scoreBase + 0x38, out var hitErrorsListBase) ||
            hitErrorsListBase == IntPtr.Zero)
        {
            return null;
        }

        if (!MemoryReadHelper.TryGetPointer(_reader, hitErrorsListBase + 0x4, out var itemsBase) ||
            itemsBase == IntPtr.Zero)
        {
            return null;
        }

        if (!MemoryReadHelper.TryGetValue<int>(_reader, hitErrorsListBase + 0xc, out var size) ||
            size is < 0 or > 100_000)
        {
            return null;
        }

        if (safeLastIndex > size)
        {
            safeLastIndex = 0;
        }

        int count = size - safeLastIndex;
        if (count <= 0)
        {
            return new SyncHitErrors(size, []);
        }

        var errors = new int[count];
        int readCount = 0;
        int index = safeLastIndex;
        for (int i = safeLastIndex; i < size; i++)
        {
            if (!MemoryReadHelper.TryGetValue<int>(_reader, itemsBase + 0x8 + 0x4 * i, out var error))
            {
                break;
            }

            if (error is < -10_000 or > 10_000)
            {
                _logger.LogDebug("Strange value in hitErrors: {HitError}", error);
                break;
            }

            errors[readCount++] = error;
            index = i + 1;
        }

        if (readCount != errors.Length)
        {
            Array.Resize(ref errors, readCount);
        }

        return new SyncHitErrors(index, errors);
    }
}
