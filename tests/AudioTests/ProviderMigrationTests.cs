using System.Runtime.InteropServices;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.Audio.SampleProviders;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;
using KeyAsio.Core.Audio.SampleProviders.Limiters;
using KeyAsio.Core.Audio.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using AudioFileReader = KeyAsio.Core.Audio.Wave.AudioFileReader;

namespace AudioTests;

public sealed class ProviderMigrationTests
{
    private static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    [Fact]
    public void DetectsFlacAfterId3TagAndRestoresStreamPosition()
    {
        // A leading ID3v2 tag forces detection through ATL instead of the fast header check.
        var data = new byte[64];
        "ID3\x03\0\0\0\0\0\0fLaC"u8.CopyTo(data);
        using var stream = new MemoryStream(data) { Position = 7 };

        Assert.Equal(FileFormat.Flac, FileFormatHelper.DetermineFileFormatFromStream(stream));
        Assert.Equal(7, stream.Position);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void MixMatchesNAudioAcrossShortReads(bool queue, bool pad)
    {
        IMixingSampleProvider mixer = queue
            ? new QueueMixingSampleProvider(Format)
            : new EnhancedMixingSampleProvider(Format);
        mixer.ReadFully = pad;
        var reference = new MixingSampleProvider(Format) { ReadFully = pad };

        foreach (float[] data in new float[][] { [10, 20, 30, 40], [1, 2, 3, 4, 5, 6], [-1, -2] })
        {
            mixer.AddMixerInput(new Samples(data));
            reference.AddMixerInput(new Samples(data));
        }

        float[] expected = new float[10];
        float[] actual = new float[10];
        for (int i = 0; i < 2; i++)
        {
            actual.AsSpan().Fill(77);
            expected.AsSpan().Fill(77);
            int read = reference.Read(expected.AsSpan(1, 8));
            Assert.Equal(read, mixer.Read(actual.AsSpan(1, 8)));
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void ShortStereoReadLeavesUnwrittenTailAndGuardsAlone()
    {
        var pan = new ProfessionalBalanceProvider
        {
            Source = new Samples([1f, -1f, 0.5f]),
            Balance = 0.5f,
            Mode = BalanceMode.CenterFocus
        };
        var limiter = new HardClipper(pan, 0.75f);
        float[] block = [42, 42, 42, 42, 42, 42, 42];
        Assert.Equal(3, limiter.Read(block.AsSpan(1, 5)));
        Assert.Equal(42f, block[0]);
        Assert.Equal(0.5f, block[3]);
        Assert.All(block[4..], sample => Assert.Equal(42f, sample));
    }

    [Fact]
    public void FloatReaderSupportsUnalignedByteSlicesAndDoubleDispose()
    {
        var file = new AudioFileReader(CreateWave([short.MinValue, 16384, 0, -8192]));
        try
        {
            byte[] bytes = new byte[20];
            bytes.AsSpan().Fill(0xAB);
            Assert.Equal(16, file.Read(bytes.AsSpan(1, 18)));
            Assert.Equal(0xAB, bytes[0]);
            Assert.Equal(0xAB, bytes[17]);
            Assert.Equal(new[] { -1f, .5f, 0f, -.25f }, MemoryMarshal.Cast<byte, float>(bytes.AsSpan(1, 16)).ToArray());
            Assert.Equal(file.Length, file.Position);
            file.Position = 0;
            Assert.Equal(8, file.Read(bytes, 3, 8));
            Assert.Equal(-1f, BitConverter.ToSingle(bytes, 3));
        }
        finally
        {
            file.Dispose();
            file.Dispose();
        }
    }

    [Fact]
    public async Task PcmCachePreservesEveryBitOfMatchingStereoData()
    {
        short[] pcm = [short.MinValue, short.MaxValue, -1, 0, 1, 12345, 1000, -7000];
        var cache = new AudioCacheManager(NullLogger<AudioCacheManager>.Instance);
        using var stream = CreateWave(pcm);
        var result = await cache.TryGetOrCreateAsync("pcm", stream, Format);
        using var data = Assert.IsType<CachedAudio>(result.CachedAudio);
        Assert.True(data.TryAcquireSpan(out var bytes));
        try
        {
            Assert.True(bytes.SequenceEqual(MemoryMarshal.AsBytes(pcm.AsSpan())));
        }
        finally
        {
            data.ReleaseSpan();
        }
    }

    [Fact]
    public async Task PcmCacheReusesMatchingRatesOnlyForBothPathsAndContent()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(AppContext.BaseDirectory, "files", "normal-hitnormal.wav");
        var cache = new AudioCacheManager(NullLogger<AudioCacheManager>.Instance);
        try
        {
            var original = await cache.GetOrCreateOrEmptyFromFileAsync(path, new WaveFormat(44100, 2));
            await using var sameFile = File.OpenRead(path);
            var alias = await cache.TryGetOrCreateAsync("alias", sameFile, Format);
            var switched = await cache.GetOrCreateOrEmptyFromFileAsync(path, Format);

            Assert.Equal(44100, original.CachedAudio!.WaveFormat.SampleRate);
            Assert.Equal(48000, alias.CachedAudio!.WaveFormat.SampleRate);
            Assert.Same(alias.CachedAudio, switched.CachedAudio);
            Assert.True(switched.CachedAudio!.Length > 0);
            Assert.Equal(CacheGetStatus.Hit, switched.Status);
        }
        finally
        {
            cache.ClearAll();
        }
    }

    [Fact]
    public void SteadyStateOutputAdapterAndMixerDoNotAllocate()
    {
        var mixer = new QueueMixingSampleProvider(Format) { ReadFully = true };
        mixer.AddMixerInput(new Constant());
        mixer.AddMixerInput(new Constant());
        var output = new EnhancedVolumeSampleProvider(mixer) { Volume = 0.5f }.ToWaveProvider();
        Span<byte> block = stackalloc byte[1024];
        for (int i = 0; i < 100; i++) output.Read(block);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) output.Read(block);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(.25f, BitConverter.ToSingle(block));
    }

    private static MemoryStream CreateWave(short[] pcm)
    {
        using var stream = new MemoryStream();
        using (var writer = new WaveFileWriter(stream, new WaveFormat(48000, 16, 2)))
            writer.Write(MemoryMarshal.AsBytes(pcm.AsSpan()));
        return new MemoryStream(stream.ToArray());
    }

    private sealed class Samples(float[] data) : ISampleProvider
    {
        public WaveFormat WaveFormat => Format;
        public int Read(Span<float> buffer)
        {
            data.CopyTo(buffer);
            return data.Length;
        }
    }

    private sealed class Constant : ISampleProvider
    {
        public WaveFormat WaveFormat => Format;
        public int Read(Span<float> buffer)
        {
            buffer.Fill(.25f);
            return buffer.Length;
        }
    }
}
