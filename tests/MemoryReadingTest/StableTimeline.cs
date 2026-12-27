using KeyAsio.Sync.Models;
using KeyAsio.Sync.Sources;

namespace MemoryReadingTest;

/// <summary>Report independent observations. A judgement, a replay input and a combo change need not coincide.</summary>
internal sealed class StableTimeline(TextWriter output, string? mapPath = null)
{
    private readonly StableReplay _replay = new();
    private int? _mode;
    private int _keys, _nextIndex, _inputs, _edges, _samples, _objects;
    private int? _lastTime;
    private string? _hash;
    private StableObjectStart[]? _chart;
    private int _nextObject;
    private bool _imported;

    public void Step(StableMemorySample sample)
    {
        _samples++;
        var ctx = _replay.Context;
        var oldStatus = ctx.OsuStatus;
        var oldScore = ctx.Score;
        var oldCombo = ctx.Combo;
        var oldStats = ctx.Statistics;
        var oldMap = ctx.Beatmap;
        _replay.Step(sample);
        var decision = _replay.Decision;
        void Log(string message) => output.WriteLine($"{sample.AtMs,8}ms audio={sample.AudioTime,8} {message}");

        if (sample.ReplayHeader is { } header)
        {
            _imported = true;
            Log($"OSR simulated timeline. Final totals only: score={header.Score} maxCombo={header.MaxCombo} {header.Statistics}");
        }
        if (oldStatus != ctx.OsuStatus || oldMap != ctx.Beatmap)
            Log($"{oldStatus} -> {ctx.OsuStatus} {ctx.Beatmap.Filename}");
        if (decision is not (StableReadDecision.Updated or StableReadDecision.Unchanged) &&
            decision != StableReadDecision.WaitingForTime)
        {
            Log(decision.ToString());
            return;
        }
        if (ctx.OsuStatus != OsuMemoryStatus.Playing) return;
        if (oldStatus != ctx.OsuStatus || oldMap != ctx.Beatmap)
        {
            _keys = _nextIndex = _nextObject = 0;
            _lastTime = _mode = null;
            _hash = null;
            _chart = null;
        }
        if (sample.General is { } data)
        {
            _mode = data.GameMode ?? _mode;
            if (data.BeatmapMd5 is { Length: > 0 } hash && hash != _hash)
            {
                _hash = hash;
                Log($"map={data.OsuFileName} md5={hash} mode={_mode} AR={data.AR} OD={data.OD} CS={data.CS} HP={data.HP}");
                if (mapPath != null)
                {
                    var map = StableOsr.LoadMap(mapPath, hash);
                    if (!_imported) _chart = StableOsr.ObjectStarts(map).ToArray();
                    _nextObject = 0;
                }
            }
        }

        if (sample.Input is { } batch)
        {
            if (batch.FirstIndex != _nextIndex)
            {
                Log($"input discontinuity: expected {_nextIndex}, got {batch.FirstIndex}");
                _keys = 0;
            }
            _nextIndex = batch.FirstIndex + batch.Frames.Length;
            foreach (var frame in batch.Frames)
            {
                if (frame is { X: 256, Y: -500, Buttons: 0 }) continue;
                _inputs++;
                int now = _mode == 3 ? (int)frame.X : GameplayKeys(frame.Buttons);
                int down = now & ~_keys, up = _keys & ~now;
                _keys = now;
                if ((down | up) == 0) continue;
                _edges++;
                var position = _mode == 3 ? $"lanes=0x{now:X}" : $"x={frame.X} y={frame.Y} raw={frame.Buttons}";
                Log($"input time={frame.Time} {position} down={Describe(down)} up={Describe(up)}");
            }
        }

        if (ctx.ClockPending)
        {
            if (_lastTime != sample.AudioTime) Log("WaitingForTime");
        }
        else if (_chart != null && sample.AudioTime is { } time)
        {
            if (_lastTime > time + 100L) _nextObject = 0;
            while (_nextObject < _chart.Length && _chart[_nextObject].Time <= time)
                WriteObject(_chart[_nextObject++]);
        }
        if (sample.ObjectStarts is { } starts)
            foreach (var obj in starts) WriteObject(obj);

        if (oldStats != ctx.Statistics) Log($"judgements {ctx.Statistics}");
        if (sample.HitErrors is { Values.Length: > 0 } errors)
            Log($"hitErrors=[{string.Join(",", errors.Values)}]");
        if (oldCombo != ctx.Combo || oldScore != ctx.Score)
            Log($"combo={oldCombo}->{ctx.Combo} score={ctx.Score} maxCombo={sample.Play?.MaxCombo} hp={sample.Play?.Health}");
        if (sample.ReplayLife != null) Log($"osrLife={sample.ReplayLife}");
        _lastTime = sample.AudioTime;

        void WriteObject(StableObjectStart obj)
        {
            _objects++;
            Log($"object #{obj.Index} time={obj.Time} {obj.Type} x={obj.X} y={obj.Y}");
        }
    }

    // K1/K2 can include the associated M1/M2 bit in stable's replay representation.
    internal static int GameplayKeys(int raw) => raw & ~((raw & 12) >> 2);

    private string Describe(int mask) => mask == 0 ? "-" : _mode == 3 ? $"0x{mask:X}" : ((Buttons)mask).ToString();

    [Flags]
    private enum Buttons { M1 = 1, M2 = 2, K1 = 4, K2 = 8, Smoke = 16 }

    public void Finish()
    {
        if (_samples == 0) throw new InvalidDataException("The trace contains no samples.");
        if (mapPath != null && !_imported && _chart == null)
            throw new InvalidDataException("Cannot match the chart. No playing beatmap MD5 in this trace.");
        output.WriteLine($"Samples={_samples} inputs={_inputs} buttonChanges={_edges} objects={_objects}");
        if (_inputs == 0) output.WriteLine("No gameplay input frames available. Hit errors do not identify key presses.");
    }
}
