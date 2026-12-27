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

    public StableMemoryReader(ISigScan reader, MemoryProfile profile, ILogger logger)
    {
        _reader = reader;
        _context = new MemoryContext(reader, profile);
        _logger = logger;
        _context.TryGetProfile("RawStatus", out _status);
        _context.TryGetProfile("AudioTime", out _audioTime);
        _context.TryGetProfile("Combo", out _combo);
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
        var errors = playing ? ReadHitErrors(transition ? 0 : previous.HitErrors.Index) : null;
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
            var score = playing ? _context.GetValue<int>("Score") : null;
            var combo = playing ? _context.GetValue<ushort>("Combo") : null;
            var processor = playing ? _context.GetValue<int>("ScoreProcessor") : null;
            var scoreV2 = processor is not null and not 0 ? _context.GetValue<int>("ScoreV2") : null;
            var retries = playing ? _context.GetValue<int>("Retries") : null;
            general = new StableGeneralData(ReadStatus(), songsDirectory, folder, filename, username, mods,
                replay, score, combo, processor, scoreV2, retries);
        }
        else
        {
            // Carry the failed bracket in the trace even on a timing-only poll.
            var after = ReadStatus();
            if (after != rawStatus) general = new StableGeneralData(after);
        }

        return new StableMemorySample(atMs, processId, rawStatus, time, general, statistics, errors);
    }

    private int? ReadStatus() => _context.TryGetValueDef<int>(_status, out var value) ? value : null;

    private SyncStatistics? ReadStatistics()
    {
        if (!_context.TryGetValueDef<short>(_geki, out var geki) ||
            !_context.TryGetValueDef<short>(_great, out var great) ||
            !_context.TryGetValueDef<short>(_katu, out var katu) ||
            !_context.TryGetValueDef<short>(_ok, out var ok) ||
            !_context.TryGetValueDef<short>(_meh, out var meh) ||
            !_context.TryGetValueDef<short>(_miss, out var miss))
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
