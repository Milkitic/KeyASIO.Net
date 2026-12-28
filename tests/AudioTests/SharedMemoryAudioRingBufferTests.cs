using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using KeyAsio.Core.Audio.Broadcast;
using NAudio.Wave;
using Xunit;

namespace AudioTests;

public unsafe class SharedMemoryAudioRingBufferTests
{
    [Fact]
    public void HeaderLayoutMatchesNativeProtocol()
    {
        Assert.Equal(256, sizeof(KeyAsioShmHeader));
        Assert.Equal(0, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.Magic)).ToInt32());
        Assert.Equal(4, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.Version)).ToInt32());
        Assert.Equal(8, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.FormatSeq)).ToInt32());
        Assert.Equal(12, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.SampleRate)).ToInt32());
        Assert.Equal(16, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.Channels)).ToInt32());
        Assert.Equal(20, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.CapacityFrames)).ToInt32());
        Assert.Equal(24, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.WriterPid)).ToInt32());
        Assert.Equal(28, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.Flags)).ToInt32());
        Assert.Equal(64, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.WriteFrameIndex)).ToInt32());
        Assert.Equal(72, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.LastWriteQpc)).ToInt32());
        Assert.Equal(80, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.QpcFrequency)).ToInt32());
        Assert.Equal(88, Marshal.OffsetOf<KeyAsioShmHeader>(nameof(KeyAsioShmHeader.SessionId)).ToInt32());
    }

    [Fact]
    public void WriteAndReadRoundTripHandlesWrapAround()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string mapName = $@"Local\KeyASIO_AudioTap_Test_{Guid.NewGuid():N}";
        using var writer = new SharedMemoryAudioRingBuffer(mapName);
        Assert.True(writer.EnsureOpened());
        writer.ConfigureFormat(48000, 2);
        writer.SetActive(true);

        using var readerMmf = MemoryMappedFile.OpenExisting(mapName, MemoryMappedFileRights.Read);
        using var readerAccessor = readerMmf.CreateViewAccessor(0, SharedMemoryAudioRingBuffer.TotalBytes, MemoryMappedFileAccess.Read);
        byte* ptr = null;
        readerAccessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            var header = (KeyAsioShmHeader*)ptr;
            var data = (float*)(ptr + SharedMemoryAudioRingBuffer.HeaderBytes);

            Assert.Equal(KeyAsioShmHeader.MagicValue, header->Magic);
            Assert.Equal(KeyAsioShmHeader.VersionValue, header->Version);
            Assert.Equal(0u, header->FormatSeq & 1u);
            Assert.Equal(48000u, header->SampleRate);
            Assert.Equal(2u, header->Channels);
            Assert.Equal(131072u, header->CapacityFrames);
            Assert.Equal(KeyAsioShmHeader.FlagActive, header->Flags);
            Assert.Equal(1ul, header->SessionId);

            // Advance near the wrap boundary (131072 - 10 frames).
            var filler = new float[(131072 - 10) * 2];
            writer.Write(filler);
            Assert.Equal(131062ul, header->WriteFrameIndex);

            // Write 25 stereo frames so the write wraps around index 131072.
            var payload = new float[50];
            for (int i = 0; i < payload.Length; i++)
                payload[i] = i + 0.25f;

            writer.Write(payload);
            Assert.Equal(131087ul, header->WriteFrameIndex);

            uint mask = header->CapacityFrames - 1u;
            ulong start = 131062ul;
            for (int frame = 0; frame < 25; frame++)
            {
                uint ringIdx = (uint)((start + (ulong)frame) & mask) * 2u;
                Assert.Equal(payload[frame * 2], data[ringIdx]);
                Assert.Equal(payload[frame * 2 + 1], data[ringIdx + 1]);
            }

            // Reconfiguring format bumps SessionId and keeps FormatSeq even.
            writer.ConfigureFormat(44100, 2);
            Assert.Equal(44100u, header->SampleRate);
            Assert.Equal(2ul, header->SessionId);
            Assert.Equal(0ul, header->WriteFrameIndex);
            Assert.Equal(0u, header->FormatSeq & 1u);
        }
        finally
        {
            if (ptr != null)
                readerAccessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    [Fact]
    public void TapSinkIsolatesChannelsAndPassesAudioThroughUnchanged()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string prefix = $@"Local\KeyASIO_AudioTap_Test_{Guid.NewGuid():N}_";
        using var sink = new ObsAudioTapSink(prefix);
        sink.ConfigureFormat(48000, 2);
        sink.SetDeviceActive(true);

        var sourceBuffer = new float[] { 0.1f, -0.2f, 0.3f, -0.4f, 0.5f, -0.6f, 0.7f, -0.8f };
        var provider = new FixedSampleProvider(sourceBuffer, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
        var tap = new AudioTapSampleProvider(provider, sink, ObsAudioChannel.Effects);

        var outDisabled = new float[sourceBuffer.Length];
        int readDisabled = tap.Read(outDisabled);
        Assert.Equal(sourceBuffer.Length, readDisabled);
        Assert.Equal(sourceBuffer, outDisabled);

        // Channels are not opened while disabled.
        Assert.Throws<FileNotFoundException>(() => MemoryMappedFile.OpenExisting(sink.GetMapName(ObsAudioChannel.Effects)));

        // Enable broadcasting and verify only Effects receives data.
        sink.IsEnabled = true;
        var outEnabled = new float[sourceBuffer.Length];
        int readEnabled = tap.Read(outEnabled);
        Assert.Equal(sourceBuffer.Length, readEnabled);
        Assert.Equal(sourceBuffer, outEnabled);

        Assert.Equal(4ul, ReadWriteFrameIndex(sink.GetMapName(ObsAudioChannel.Effects)));
        Assert.Equal(0ul, ReadWriteFrameIndex(sink.GetMapName(ObsAudioChannel.Master)));
        Assert.Equal(0ul, ReadWriteFrameIndex(sink.GetMapName(ObsAudioChannel.Music)));

        // Disabling clears active flag without throwing.
        sink.IsEnabled = false;
        Assert.Equal(0u, ReadFlags(sink.GetMapName(ObsAudioChannel.Effects)));
    }

    private static ulong ReadWriteFrameIndex(string mapName)
    {
        using var mmf = MemoryMappedFile.OpenExisting(mapName, MemoryMappedFileRights.Read);
        using var accessor = mmf.CreateViewAccessor(0, SharedMemoryAudioRingBuffer.HeaderBytes, MemoryMappedFileAccess.Read);
        byte* ptr = null;
        accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            return ((KeyAsioShmHeader*)ptr)->WriteFrameIndex;
        }
        finally
        {
            if (ptr != null)
                accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    private static uint ReadFlags(string mapName)
    {
        using var mmf = MemoryMappedFile.OpenExisting(mapName, MemoryMappedFileRights.Read);
        using var accessor = mmf.CreateViewAccessor(0, SharedMemoryAudioRingBuffer.HeaderBytes, MemoryMappedFileAccess.Read);
        byte* ptr = null;
        accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            return ((KeyAsioShmHeader*)ptr)->Flags;
        }
        finally
        {
            if (ptr != null)
                accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    private sealed class FixedSampleProvider(float[] samples, WaveFormat waveFormat) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = waveFormat;

        public int Read(Span<float> buffer)
        {
            int count = Math.Min(samples.Length, buffer.Length);
            samples.AsSpan(0, count).CopyTo(buffer);
            return count;
        }
    }
}
