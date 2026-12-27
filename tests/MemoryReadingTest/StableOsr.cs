using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Coosu.Beatmap;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Sources;
using SharpCompress.Compressors.LZMA;

namespace MemoryReadingTest;

/// <summary>Offline stable .osr + .osu input. No client, device, music or username required.</summary>
internal static class StableOsr
{
    private const int MaxBytes = 64 * 1024 * 1024;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static void ConvertFile(string replayPath, string mapPath, string outputPath)
    {
        using var input = File.OpenRead(replayPath);
        var samples = Read(input, mapPath).ToList();
        using var file = new StreamWriter(new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write));
        var writer = new StableTrace.Writer(file);
        foreach (var sample in samples) writer.Write(sample);
        Console.WriteLine($"Imported {samples.Sum(s => s.Input?.Frames.Length ?? 0)} input frames and " +
                          $"{samples.Sum(s => s.ObjectStarts?.Length ?? 0)} object starts. " +
                          "Mode transitions and elapsed times are simulated. Only final judgement totals are known.");
    }

    internal static IEnumerable<StableMemorySample> Read(Stream source, string mapPath)
    {
        using var reader = new BinaryReader(source, Encoding.UTF8, leaveOpen: true);
        int mode = reader.ReadByte();
        int version = reader.ReadInt32();
        if (mode > 3 || version is <= 0 or >= 30000000)
            throw new InvalidDataException("Expected an osu!stable replay.");
        string md5 = ReadString(reader);
        _ = ReadString(reader); // player
        _ = ReadString(reader); // replay hash
        var great = reader.ReadUInt16();
        var ok = reader.ReadUInt16();
        var meh = reader.ReadUInt16();
        var stats = new SyncStatistics(reader.ReadUInt16(), great, reader.ReadUInt16(), ok, meh, reader.ReadUInt16());
        var header = new StableReplayHeader(version, reader.ReadInt32(), reader.ReadUInt16(), stats);
        _ = reader.ReadBoolean();
        var mods = (Mods)reader.ReadInt32();
        string graph = ReadString(reader);
        _ = reader.ReadInt64(); // played at, deliberately omitted from traces
        int length = reader.ReadInt32();
        if (length is <= 13 or > MaxBytes) throw new InvalidDataException("Missing or oversized replay block.");
        var block = reader.ReadBytes(length);
        if (block.Length != length) throw new EndOfStreamException();

        var map = LoadMap(mapPath, md5);
        var dir = new FileInfo(mapPath).Directory!;
        var difficulty = map.Difficulty;
        var general = new StableGeneralData(2, dir.Parent?.FullName ?? dir.FullName, dir.Name,
            Path.GetFileName(mapPath), Mods: (int)mods, IsReplay: true, GameMode: mode, BeatmapMd5: md5,
            AR: difficulty?.ApproachRate, OD: difficulty?.OverallDifficulty,
            CS: difficulty?.CircleSize, HP: difficulty?.HpDrainRate);

        var frames = Decode(block);
        var objects = ObjectStarts(map).GroupBy(o => o.Time).ToDictionary(g => g.Key, g => g.ToArray());
        var life = new Dictionary<int, double>();
        foreach (var point in graph.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = point.Split('|');
            if (pair.Length == 2 && int.TryParse(pair[0], Invariant, out int at) &&
                double.TryParse(pair[1], NumberStyles.Float, Invariant, out var value) && double.IsFinite(value))
                life[at] = value;
        }

        // Stable stores map time. Only the diagnostic wall clock needs rate conversion.
        double rate = (mods & (Mods.DoubleTime | Mods.Nightcore)) != 0 ? 1.5 :
            (mods & Mods.HalfTime) != 0 ? 0.75 : 1;
        // Some stable key transitions insert a frame at t-1 after the frame at t.
        // Keep the serialized order and original timestamps inside a monotone poll.
        int observed = int.MinValue;
        var byTime = frames.ToLookup(f => observed = Math.Max(observed, f.Time));
        var times = byTime.Select(g => g.Key).Concat(objects.Keys).Concat(life.Keys).Distinct().Order();
        int? first = null;
        int index = 0, lastTime = 0;
        long elapsed = 0;
        yield return new StableMemorySample(0, 1, 5, 0, general with { StatusAfter = 5 }, ReplayHeader: header);
        foreach (int time in times)
        {
            var inputs = byTime[time].ToArray();
            StableInputBatch? batch = inputs.Length == 0 ? null : new StableInputBatch(index, inputs);
            index += inputs.Length;
            bool entering = first == null;
            first ??= time;
            elapsed = 1 + (long)Math.Round(((long)time - first.Value) / rate);
            yield return new StableMemorySample(elapsed, 1, 2, time, entering ? general : null,
                Input: batch, ReplayLife: life.TryGetValue(time, out var hp) ? hp : null,
                ObjectStarts: objects.GetValueOrDefault(time));
            lastTime = time;
        }
        yield return new StableMemorySample(elapsed + 1, 1, 7, lastTime, general with { StatusAfter = 7 });
        yield return new StableMemorySample(elapsed + 2, 0);
    }

    internal static OsuFile LoadMap(string path, string md5)
    {
        using var file = File.OpenRead(path);
        // The stable file format identifies exact chart revisions by MD5.
        if (!Convert.ToHexString(MD5.HashData(file)).Equals(md5, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Beatmap MD5 mismatch. Select the chart revision used in the replay.");
        file.Position = 0;
        return OsuFile.ReadFromStream(file);
    }

    internal static IEnumerable<StableObjectStart> ObjectStarts(OsuFile map) =>
        (map.HitObjects?.HitObjectList ?? []).Select((o, index) =>
            new StableObjectStart(index, (int)o.Offset, o.ObjectType.ToString(), o.X, o.Y));

    private static string ReadString(BinaryReader reader)
    {
        int tag = reader.ReadByte();
        if (tag == 0) return "";
        if (tag != 11) throw new InvalidDataException("Invalid replay string tag.");
        int length = reader.Read7BitEncodedInt();
        if (length is < 0 or > 4 * 1024 * 1024) throw new InvalidDataException("Replay string too large.");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }

    private static List<StableInputFrame> Decode(byte[] block)
    {
        long size = BinaryPrimitives.ReadInt64LittleEndian(block.AsSpan(5));
        if (size is < -1 or > MaxBytes || BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(1)) > MaxBytes)
            throw new InvalidDataException("Invalid or oversized LZMA block.");
        using var input = new MemoryStream(block, 13, block.Length - 13, writable: false);
        using var decoder = LzmaStream.Create(block[..5], input, block.Length - 13, size);
        using var bytes = new MemoryStream();
        byte[] buffer = new byte[16384];
        int read;
        while ((read = decoder.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (bytes.Length + read > MaxBytes) throw new InvalidDataException("Oversized replay data.");
            bytes.Write(buffer, 0, read);
        }
        if (size >= 0 && size != bytes.Length) throw new InvalidDataException("Truncated replay data.");
        return ParseFrames(Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length));
    }

    internal static List<StableInputFrame> ParseFrames(string payload)
    {
        int time = 0;
        var frames = new List<StableInputFrame>();
        foreach (var range in payload.AsSpan().Split(','))
        {
            var line = payload.AsSpan()[range];
            if (line.IsEmpty || line.StartsWith("-12345|")) continue; // random seed
            var parts = line.ToString().Split('|');
            if (parts.Length != 4 || !int.TryParse(parts[0], Invariant, out int delta) ||
                !float.TryParse(parts[1], NumberStyles.Float, Invariant, out float x) || !float.IsFinite(x) ||
                !float.TryParse(parts[2], NumberStyles.Float, Invariant, out float y) || !float.IsFinite(y) ||
                !int.TryParse(parts[3], Invariant, out int buttons) || (buttons & ~31) != 0)
                throw new InvalidDataException($"Invalid input at frame {frames.Count}.");
            time = checked(time + delta);
            // Keep their deltas but omit the two skip markers inserted by stable (13F6).
            if (frames.Count == 0 && x == 256 && y == -500 && buttons == 0) continue;
            if (frames.Count >= 2_000_000)
                throw new InvalidDataException("Oversized replay input.");
            frames.Add(new StableInputFrame(time, x, y, buttons));
        }
        if (frames.Count == 0) throw new InvalidDataException("Replay has no gameplay frames.");
        return frames;
    }
}
