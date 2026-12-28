using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;

namespace KeyAsio.Core.Audio.Broadcast;

[StructLayout(LayoutKind.Explicit, Size = HeaderBytes)]
internal struct KeyAsioShmHeader
{
    public const int HeaderBytes = 256;
    public const uint MagicValue = 0x4F49534Bu; // 'K','S','I','O' (little-endian)
    public const uint VersionValue = 1u;
    public const uint FlagActive = 1u;

    [FieldOffset(0)] public uint Magic;
    [FieldOffset(4)] public uint Version;
    [FieldOffset(8)] public uint FormatSeq;
    [FieldOffset(12)] public uint SampleRate;
    [FieldOffset(16)] public uint Channels;
    [FieldOffset(20)] public uint CapacityFrames;
    [FieldOffset(24)] public uint WriterPid;
    [FieldOffset(28)] public uint Flags;

    // Offsets 32..63 reserved0[4]

    [FieldOffset(64)] public ulong WriteFrameIndex;
    [FieldOffset(72)] public ulong LastWriteQpc;
    [FieldOffset(80)] public ulong QpcFrequency;
    [FieldOffset(88)] public ulong SessionId;

    // Offsets 96..255 reserved1[20]
}

internal sealed unsafe class SharedMemoryAudioRingBuffer : IDisposable
{
    public const int HeaderBytes = KeyAsioShmHeader.HeaderBytes;
    public const int DataFloats = 262144; // 1 MiB of interleaved float32 PCM
    public const int TotalBytes = HeaderBytes + DataFloats * sizeof(float);
    public const string DefaultNamePrefix = @"Local\KeyASIO_AudioTap_v1_";

    private readonly string _mapName;
    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private byte* _basePtr;
    private KeyAsioShmHeader* _header;
    private float* _dataPtr;

    private int _channels;
    private uint _capacityFrames;
    private bool _disposed;

    public SharedMemoryAudioRingBuffer(string mapName)
    {
        _mapName = mapName;
    }

    public string MapName => _mapName;
    public bool IsOpened => _basePtr != null;

    public static string GetMapName(ObsAudioChannel channel, string? namePrefix = null)
    {
        var prefix = string.IsNullOrEmpty(namePrefix) ? DefaultNamePrefix : namePrefix;
        return channel switch
        {
            ObsAudioChannel.Master => $"{prefix}Master",
            ObsAudioChannel.Effects => $"{prefix}Effects",
            ObsAudioChannel.Music => $"{prefix}Music",
            _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, null)
        };
    }

    public bool EnsureOpened()
    {
        if (_disposed || !OperatingSystem.IsWindows())
            return false;

        if (_basePtr != null)
            return true;

        var mmf = MemoryMappedFile.CreateOrOpen(_mapName, TotalBytes, MemoryMappedFileAccess.ReadWrite);
        MemoryMappedViewAccessor? accessor = null;
        byte* ptr = null;
        try
        {
            accessor = mmf.CreateViewAccessor(0, TotalBytes, MemoryMappedFileAccess.ReadWrite);
            accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            if (ptr == null)
                throw new InvalidOperationException($"Failed to acquire pointer for shared memory '{_mapName}'.");

            _mmf = mmf;
            _accessor = accessor;
            _basePtr = ptr;
            _header = (KeyAsioShmHeader*)ptr;
            _dataPtr = (float*)(ptr + HeaderBytes);

            // Initialize magic/version/pid safely if this is a brand-new mapping.
            if (Volatile.Read(ref _header->Magic) != KeyAsioShmHeader.MagicValue)
            {
                new Span<byte>(ptr, HeaderBytes).Clear();
                Volatile.Write(ref _header->Version, KeyAsioShmHeader.VersionValue);
                Volatile.Write(ref _header->WriterPid, (uint)Environment.ProcessId);
                Volatile.Write(ref _header->QpcFrequency, (ulong)Stopwatch.Frequency);
                Thread.MemoryBarrier();
                Volatile.Write(ref _header->Magic, KeyAsioShmHeader.MagicValue);
            }
            else
            {
                Volatile.Write(ref _header->WriterPid, (uint)Environment.ProcessId);
                Volatile.Write(ref _header->QpcFrequency, (ulong)Stopwatch.Frequency);
            }

            return true;
        }
        catch
        {
            if (ptr != null && accessor != null)
                accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            accessor?.Dispose();
            mmf.Dispose();
            throw;
        }
    }

    public void ConfigureFormat(int sampleRate, int channels)
    {
        if (_header == null || sampleRate <= 0 || channels <= 0 || channels > 8)
            return;

        uint maxFrames = (uint)(DataFloats / channels);
        uint capacityFrames = 1u << BitOperations.Log2(maxFrames);

        uint seq = Volatile.Read(ref _header->FormatSeq);
        if ((seq & 1u) == 0)
            seq += 1u;
        else
            seq += 2u;

        // Begin seqlock update (odd sequence number).
        Volatile.Write(ref _header->FormatSeq, seq);
        Thread.MemoryBarrier();

        ulong nextSession = Volatile.Read(ref _header->SessionId) + 1ul;
        if (nextSession == 0) nextSession = 1ul;

        _header->Magic = KeyAsioShmHeader.MagicValue;
        _header->Version = KeyAsioShmHeader.VersionValue;
        _header->SampleRate = (uint)sampleRate;
        _header->Channels = (uint)channels;
        _header->CapacityFrames = capacityFrames;
        _header->WriterPid = (uint)Environment.ProcessId;
        _header->QpcFrequency = (ulong)Stopwatch.Frequency;
        _header->WriteFrameIndex = 0ul;
        _header->LastWriteQpc = (ulong)Stopwatch.GetTimestamp();
        _header->SessionId = nextSession;

        _channels = channels;
        _capacityFrames = capacityFrames;

        // Publish seqlock update (even sequence number).
        Thread.MemoryBarrier();
        Volatile.Write(ref _header->FormatSeq, seq + 1u);
    }

    public void SetActive(bool active)
    {
        if (_header == null)
            return;

        if (active)
        {
            Volatile.Write(ref _header->LastWriteQpc, (ulong)Stopwatch.GetTimestamp());
            Thread.MemoryBarrier();
            Volatile.Write(ref _header->Flags, KeyAsioShmHeader.FlagActive);
        }
        else
        {
            Volatile.Write(ref _header->Flags, 0u);
        }
    }

    public void Write(ReadOnlySpan<float> interleavedSamples)
    {
        KeyAsioShmHeader* header = _header;
        float* dataPtr = _dataPtr;
        int channels = Volatile.Read(ref _channels);
        uint capacityFrames = Volatile.Read(ref _capacityFrames);

        if (header == null || dataPtr == null || interleavedSamples.IsEmpty || channels <= 0 || capacityFrames == 0)
            return;

        int totalFrames = interleavedSamples.Length / channels;
        if (totalFrames <= 0)
            return;

        ReadOnlySpan<float> src = interleavedSamples;
        if ((uint)totalFrames > capacityFrames)
        {
            int keepSamples = checked((int)capacityFrames * channels);
            src = interleavedSamples.Slice(totalFrames * channels - keepSamples, keepSamples);
            totalFrames = (int)capacityFrames;
        }
        else
        {
            src = interleavedSamples.Slice(0, totalFrames * channels);
        }

        ulong writeIdx = Volatile.Read(ref header->WriteFrameIndex);
        uint mask = capacityFrames - 1u;
        uint startFrame = (uint)(writeIdx & mask);
        uint firstFrames = Math.Min((uint)totalFrames, capacityFrames - startFrame);
        uint secondFrames = (uint)totalFrames - firstFrames;

        fixed (float* srcPtr = src)
        {
            long firstFloats = (long)firstFrames * channels;
            long firstBytes = firstFloats * sizeof(float);
            Buffer.MemoryCopy(
                srcPtr,
                dataPtr + (long)startFrame * channels,
                firstBytes,
                firstBytes);

            if (secondFrames > 0)
            {
                long secondBytes = (long)secondFrames * channels * sizeof(float);
                Buffer.MemoryCopy(
                    srcPtr + firstFloats,
                    dataPtr,
                    secondBytes,
                    secondBytes);
            }
        }

        Volatile.Write(ref header->LastWriteQpc, (ulong)Stopwatch.GetTimestamp());
        // Ensure sample payload and timestamp are visible before advancing write_frame_index.
        Thread.MemoryBarrier();
        Volatile.Write(ref header->WriteFrameIndex, writeIdx + (ulong)totalFrames);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_header != null)
        {
            Volatile.Write(ref _header->Flags, 0u);
        }

        _header = null;
        _dataPtr = null;
        _channels = 0;
        _capacityFrames = 0;

        if (_basePtr != null && _accessor != null)
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            _basePtr = null;
        }

        _accessor?.Dispose();
        _accessor = null;

        _mmf?.Dispose();
        _mmf = null;
    }
}
