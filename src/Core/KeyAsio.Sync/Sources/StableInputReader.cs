using System.Buffers.Binary;
using KeyAsio.Core.Memory;
using KeyAsio.Core.Memory.Utils;

namespace KeyAsio.Sync.Sources;

/// <summary>Optional diagnostics for the stable player's List of replay frame references.</summary>
internal static class StableInputReader
{
    // Limit the work on a single poll if recording starts mid-song.
    private const int BatchSize = 128;

    public static StableInputBatch? Read(IMemoryReader reader, nint list, int cursor)
    {
        if (list == 0 || !MemoryReadHelper.TryGetValue<int>(reader, list + 12, out var count) ||
            count is < 0 or > 2_000_000)
            return null;

        int start = cursor > count ? 0 : cursor;
        if (start == count) return new StableInputBatch(start, []);
        if (!MemoryReadHelper.TryGetPointer(reader, list + 4, out var array) || array == 0 ||
            !MemoryReadHelper.TryGetValue<int>(reader, array + 4, out var capacity) || capacity < count)
            return null;

        var frames = new StableInputFrame[Math.Min(count - start, BatchSize)];
        for (int i = 0; i < frames.Length; i++)
        {
            if (!MemoryReadHelper.TryGetPointer(reader, array + 8 + (start + i) * 4, out var item) ||
                item == 0 || !TryReadFrame(reader, item, out frames[i]))
                return null;
        }

        // Insert(0, ...) during a skip or a resize can shift the whole list mid-read.
        if (!MemoryReadHelper.TryGetValue<int>(reader, list + 12, out var after) || after != count ||
            !MemoryReadHelper.TryGetPointer(reader, list + 4, out var current) || current != array)
            return null;

        return new StableInputBatch(start, frames);
    }

    private static bool TryReadFrame(IMemoryReader reader, nint item, out StableInputFrame frame)
    {
        frame = default;
        // x86 managed layout after the method table pointer. Check the six derived
        // booleans written by stable's button setter before accepting the inferred layout.
        Span<byte> data = stackalloc byte[22];
        if (!reader.ReadMemory(item + 4, data, data.Length, out int n) || n != data.Length) return false;
        var x = BinaryPrimitives.ReadSingleLittleEndian(data);
        var y = BinaryPrimitives.ReadSingleLittleEndian(data[4..]);
        int buttons = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        int time = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        if (!float.IsFinite(x) || !float.IsFinite(y) || (buttons & ~31) != 0) return false;
        ReadOnlySpan<byte> masks = [5, 10, 1, 2, 4, 8];
        for (int i = 0; i < masks.Length; i++)
            if (data[16 + i] != ((buttons & masks[i]) != 0 ? 1 : 0)) return false;

        frame = new StableInputFrame(time, x, y, buttons);
        return true;
    }
}
