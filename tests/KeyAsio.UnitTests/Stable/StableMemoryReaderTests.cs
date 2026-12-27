using System.Runtime.InteropServices;
using System.Text;
using KeyAsio.Core.Memory;
using KeyAsio.Core.Memory.Configuration;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Sources;
using MemoryReadingTest;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeyAsio.UnitTests.Stable;

public sealed class StableMemoryReaderTests
{
    // Only the results of pattern search and the process bytes are simulated.
    // Keep the synthetic layout independent of the profile's offsets.
    private sealed class Image : ISigScan
    {
        private readonly Dictionary<string, int> _signatures;
        private readonly byte[] _memory = new byte[0x10000];
        public int? ShortReadAt;
        public Action<int>? AfterRead;

        public Image(MemoryProfile profile)
        {
            _signatures = new()
            {
                [profile.Signatures["BaseMem"]] = 0x1000,
                [profile.Signatures["Status"]] = 0x2000,
                [profile.Signatures["Mods"]] = 0x3000,
                [profile.Signatures["IsReplay"]] = 0x4000,
                [profile.Signatures["Ruleset"]] = 0x5000
            };
            Put(0x2000 - 4, 0x2100);
            Put(0x2100, 5);
            Put(0x1000 + 0x64, 0x1100);
            Put(0x1100 - 0x10, 35_600);
            Put(0x1000 - 0xC, 0x1200);
            Put(0x1200, 0x1300);
            String(0x1300 + 0x78, 0x1400, "歌");
            String(0x1300 + 0x90, 0x1500, "A.osu");
            Put(0x3009, 0x3100);
            Put(0x3100, 64);
            Put(0x402A, 0x4100);
            Put(0x4100, (byte)1);
            Put(0x500B, 0x5100);
            Put(0x5104, 0x5200);
            Put(0x5264, 0x5300);
            Put(0x5338, 0x5400);
            Put(0x5478, 123);
            Put(0x5454, 1);
            Put(0x52F8, 456);
            Put(0x5494, (ushort)42);
            for (short i = 0; i < 6; i++) Put(0x5488 + i * 2, (short)(i + 1));
            Put(0x5438, 0x5600);
            Put(0x5604, 0x5700);
            Put(0x560C, 2);
            Put(0x5708, -8);
            Put(0x570C, 9);
        }

        public void Put<T>(int address, T value) where T : unmanaged =>
            MemoryMarshal.Write(_memory.AsSpan(address), in value);

        public void String(int address, int pointer, string text)
        {
            Put(address, pointer);
            Put(pointer + 4, text.Length);
            Encoding.Unicode.GetBytes(text, _memory.AsSpan(pointer + 8));
        }

        public bool ReadMemory(nint address, Span<byte> buffer, int size, out int bytesRead)
        {
            bytesRead = ShortReadAt == (int)address ? size - 1 : size;
            _memory.AsSpan((int)address, bytesRead).CopyTo(buffer);
            AfterRead?.Invoke((int)address);
            return true;
        }

        public nint FindPattern(string pattern, int offset = 0) => _signatures.GetValueOrDefault(pattern) + offset;
        public void ResetRegion() { }
        public void Reload() { }
    }

    private readonly MemoryProfile _profile = MemoryProfile.Parse(MemoryRules.Read());
    private readonly Image _image;
    private readonly StableMemoryReader _reader;
    private readonly StableReplay _replay = new();

    public StableMemoryReaderTests()
    {
        _image = new Image(_profile);
        _reader = new StableMemoryReader(_image, _profile, NullLogger.Instance, captureDiagnostics: true);
        Assert.True(_reader.TryScan());
    }

    private StableMemorySample Poll(long ms, bool general = false)
    {
        var sample = _reader.Read(ms, 1, "Songs", general, _replay.Memory);
        _replay.Step(sample);
        return sample;
    }

    [Fact]
    public void MissAndComboBreakAreVisibleTogetherOnATimingPoll()
    {
        _image.Put(0x2100, 2);
        _image.Put(0x5494, (ushort)230);
        _image.Put(0x5492, (short)0);
        _image.Put(0x5468, 70_000);
        _image.Put(0x548A, (ushort)40_000);
        _image.Put(0x5340, 0x6000);
        _image.Put(0x601C, 123.5);
        _image.String(0x136C, 0x6100, "0123456789abcdef0123456789abcdef");
        _image.Put(0x132C, 9.3f);
        var initial = Poll(0);
        Assert.Equal("0123456789abcdef0123456789abcdef", initial.General?.BeatmapMd5);
        Assert.Equal(9.3f, initial.General?.AR);
        var ctx = _replay.Context;
        var changes = new List<(int, int, int, int)>();
        ctx.OnComboChanged = (old, current) =>
        {
            changes.Add((old, current, ctx.Score, ctx.Statistics.Miss));
            return Task.CompletedTask;
        };
        _image.Put(0x5492, (short)1);
        _image.Put(0x5494, (ushort)0);
        _image.Put(0x52F8, 1_335_330);
        var miss = Poll(2);
        Assert.Null(miss.General);
        Assert.Equal(70_000, miss.Play?.MaxCombo);
        Assert.Equal(40_000, ctx.Statistics.Great);
        Assert.Equal(123.5, miss.Play?.Health);
        Assert.Equal([(230, 0, 1_335_330, 1)], changes);
        _image.Put(0x5494, (ushort)8);
        Poll(4);
        _image.Put(0x5494, (ushort)0);
        Poll(6);
        Assert.Equal((8, 0, 1_335_330, 1), changes.Last());
    }

    [Fact]
    public void InputCaptureValidatesLayoutAndOnlyAdvancesAfterConsistentPolls()
    {
        _image.Put(0x2100, 2);
        _image.Put(0x5434, 0x6100);
        _image.Put(0x6104, 0x6200);
        _image.Put(0x610C, 1);
        _image.Put(0x6204, 2);
        _image.Put(0x6208, 0x6300);
        _image.Put(0x6304, 160.5f);
        _image.Put(0x6308, 201f);
        _image.Put(0x630C, 5);
        _image.Put(0x6310, 312);
        _image.Put(0x6314, (byte)1);
        _image.Put(0x6316, (byte)1);
        Assert.Null(Poll(0).Input); // missing K1 flag
        _image.Put(0x6318, (byte)1);
        _image.ShortReadAt = 0x6304;
        Assert.Null(Poll(2).Input);
        _image.ShortReadAt = null;
        _image.AfterRead = address =>
        {
            if (address == 0x6304) _image.Put(0x2100, 7);
        };
        Assert.False(Poll(4).IsConsistent);
        _image.AfterRead = null;
        _image.Put(0x2100, 2);
        var first = Poll(6).Input!.Value;
        Assert.Equal(0, first.FirstIndex);
        Assert.Equal(new StableInputFrame(312, 160.5f, 201, 5), Assert.Single(first.Frames));
        Assert.Empty(Poll(8).Input!.Value.Frames);
        _image.Put(0x620C, 0x6400);
        _image.Put(0x6410, 342);
        _image.Put(0x610C, 2);
        var release = Poll(10).Input!.Value;
        Assert.Equal(1, release.FirstIndex);
        Assert.Equal(new StableInputFrame(342, 0, 0, 0), Assert.Single(release.Frames));
        _image.Put(0x610C, 1);
        Assert.Equal(0, Poll(12).Input?.FirstIndex);
        _image.Put(0x610C, 3);
        Assert.Null(Poll(14).Input);
        var normal = new StableMemoryReader(_image, _profile, NullLogger.Instance);
        Assert.True(normal.TryScan());
        _image.Put(0x610C, 1);
        var sample = normal.Read(16, 1, "Songs", true, _replay.Memory);
        Assert.Null(sample.Input);
        Assert.Null(sample.Play?.MaxCombo);
        Assert.Equal((ushort)42, sample.Play?.Combo);
    }

    [Fact]
    public void ModeChangePromotesTimingPoll_AndReplacesScorePointersBeforeNextGeneralPoll()
    {
        Poll(0);
        _image.Put(0x2100, 2);
        _image.Put(0x10F0, -200);
        _image.String(0x1390, 0x1600, "B.osu");
        var frame = Poll(2);
        Assert.NotNull(frame.General);
        Assert.Equal(123, frame.Play?.Score);
        var ctx = _replay.Context;
        Assert.Equal(OsuMemoryStatus.Playing, ctx.OsuStatus);
        Assert.Equal(Path.Combine("Songs", "歌", "B.osu"), ctx.Beatmap.FilenameFull);
        Assert.Equal(-200, ctx.BaseMemoryTime);
        Assert.Equal(Mods.DoubleTime, ctx.PlayMods);
        Assert.True(ctx.IsReplay);
        Assert.Equal(456, ctx.Score);
        Assert.Equal(42, ctx.Combo);
        Assert.Equal(new SyncStatistics(4, 2, 5, 1, 3, 6), ctx.Statistics);
        Assert.Equal([-8, 9], ctx.HitErrors.Values);

        _image.Put(0x5338, 0x5800);
        _image.Put(0x588A, (short)5);
        _image.Put(0x5838, 0x5900);
        _image.Put(0x5904, 0x5A00);
        _image.Put(0x590C, 1);
        _image.Put(0x5A08, -3);
        Assert.Null(Poll(4).General);
        Assert.Equal(5, ctx.Statistics.Great);
        Assert.Equal(1, ctx.HitErrors.Index);
        Assert.Equal([-3], ctx.HitErrors.Values);

        _image.Put(0x2100, 7);
        Poll(6);
        Assert.Equal(OsuMemoryStatus.ResultsScreen, ctx.OsuStatus);
        Assert.Equal(SyncHitErrors.Empty, ctx.HitErrors);
        Assert.Equal(0, ctx.Combo);
    }

    [Fact]
    public void TimingPollPhasesCannotAdvanceOnPreviewOrOnAnIsolatedClockSpike()
    {
        // Mode is written before player setup. The score pointer, filename and
        // preview reset can become readable in different polls. Sweep both clocks.
        for (int phase = 0; phase < 50; phase++)
        for (int fast = 0; fast < 2; fast++)
        foreach (int available in new[] { 11, 15, 19 })
        {
            var replay = new StableReplay();
            int starts = 0;
            replay.Context.OnStatusChanged = (_, status) =>
            {
                if (status == OsuMemoryStatus.Playing) starts++;
                return Task.CompletedTask;
            };
            for (int ms = 0; ms <= 32; ms++)
            {
                if (ms % 2 != fast && ms != phase) continue;
                _image.Put(0x2100, ms < 11 ? 5 : 2);
                _image.Put(0x1390, ms < 11 || ms >= available ? 0x1500 : 0);
                _image.Put(0x5338, ms < 15 ? 0 : 0x5800);
                int time = ms switch
                {
                    < 11 => 124_342,
                    < 15 => 124_343,
                    18 => 124_464,
                    < 29 => 0,
                    _ => ms - 69
                };
                _image.Put(0x10F0, time);
                var sample = _reader.Read(ms, 1, "Songs", ms == phase, replay.Memory);
                int predicted = replay.Step(sample);
                if (ms >= available && ms < 29)
                {
                    Assert.True(replay.Context.ClockPending);
                    Assert.Equal(0, predicted);
                }
                if (ms >= 29)
                {
                    Assert.False(replay.Context.ClockPending);
                    Assert.Equal(time, replay.Context.BaseMemoryTime);
                }
            }
            Assert.Equal(1, starts);
        }
    }

    [Fact]
    public void EveryGeneralPollPhaseSeesOneStartDespiteLateBeatmapAndSameModeRetry()
    {
        // Mutate the writer independently of the two reader cadences. A mode change
        // precedes setup. The delays are adversarial, not measured client timings.
        for (int phase = 0; phase < 50; phase++)
        {
            var replay = new StableReplay();
            var starts = new List<(long At, string? Map, int Time)>();
            int ms = 0;
            replay.Context.OnStatusChanged = (_, status) =>
            {
                if (status == OsuMemoryStatus.Playing)
                    starts.Add((ms, replay.Context.Beatmap.Filename, replay.Context.BaseMemoryTime));
                return Task.CompletedTask;
            };
            _image.Put(0x2100, 5);
            _image.String(0x1390, 0x1500, "A.osu");
            _image.Put(0x10F0, 45_000);
            int nextGeneral = phase;
            for (; ms < 150; ms++)
            {
                if (ms == 11)
                {
                    _image.Put(0x2100, 2);
                    _image.Put(0x1390, 0);
                }
                if (ms == 17)
                    _image.String(0x1390, 0x1600, "B.osu");
                if (ms is >= 17 and < 90) _image.Put(0x10F0, ms - 50);
                if (ms == 90) _image.Put(0x10F0, -500);
                if (ms == 131) _image.Put(0x2100, 7);
                if (ms % 2 != 0 && ms != nextGeneral) continue;
                var sample = _reader.Read(ms, 1, "Songs", ms == nextGeneral, replay.Memory);
                replay.Step(sample);
                if (ms == nextGeneral) nextGeneral += 50;
                if (ms == 90) Assert.Equal(-500, replay.Context.BaseMemoryTime);
            }
            var start = Assert.Single(starts);
            Assert.InRange(start.At, 17, 18);
            Assert.Equal("B.osu", start.Map);
            Assert.Equal(start.At - 50, start.Time);
            Assert.Equal(OsuMemoryStatus.ResultsScreen, replay.Context.OsuStatus);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModeChangingBetweenReadsDiscardsWholePoll_ThenRecovers(bool generalDue)
    {
        Poll(0);
        _image.Put(0x10F0, -999);
        _image.AfterRead = address =>
        {
            if (address == 0x10F0) _image.Put(0x2100, 2);
        };
        var torn = Poll(2, generalDue);
        Assert.False(torn.IsConsistent);
        Assert.Equal(5, torn.RawStatus);
        Assert.Equal(2, torn.General!.StatusAfter);
        Assert.Equal(OsuMemoryStatus.SongSelection, _replay.Context.OsuStatus);
        Assert.Equal(35600, _replay.Context.BaseMemoryTime);
        Assert.True(Poll(4).IsConsistent);
        Assert.Equal(-999, _replay.Context.BaseMemoryTime);
    }

    [Fact]
    public void SameModeRetryRefreshesScoreAndComboWithoutWaitingForSlowPoll()
    {
        _image.Put(0x2100, 2);
        Poll(0);
        _image.Put(0x10F0, -200);
        _image.Put(0x5338, 0x5800);
        var retry = Poll(2);
        Assert.NotNull(retry.General);
        Assert.Equal(OsuMemoryStatus.Playing, _replay.Context.OsuStatus);
        Assert.Equal(0, _replay.Context.Score);
        Assert.Equal(0, _replay.Context.Combo);
        Assert.Equal(SyncStatistics.Empty, _replay.Context.Statistics);
    }

    [Theory]
    [InlineData(0x1FFC)]
    [InlineData(0x2100)]
    public void ShortStatusOrPointerReadCannotBecomeAValidMode(int address)
    {
        Poll(0);
        _image.Put(0x2100, 2);
        _image.ShortReadAt = address;
        Assert.False(Poll(2).IsConsistent);
        Assert.Equal(OsuMemoryStatus.SongSelection, _replay.Context.OsuStatus);
        _image.ShortReadAt = null;
        Assert.True(Poll(4).IsConsistent);
        Assert.Equal(OsuMemoryStatus.Playing, _replay.Context.OsuStatus);
    }

    [Fact]
    public void BadHitErrorStopsAtLastGoodIndexAndRetriesOnNextPoll()
    {
        _image.Put(0x2100, 2);
        _image.Put(0x570C, 10_001);
        Poll(0);
        Assert.Equal([-8], _replay.Context.HitErrors.Values);
        Assert.Equal(1, _replay.Context.HitErrors.Index);
        _image.Put(0x570C, 3);
        Poll(2);
        Assert.Equal([3], _replay.Context.HitErrors.Values);
        _image.Put(0x560C, 100_001);
        Poll(4);
        Assert.Equal(2, _replay.Context.HitErrors.Index);
        Assert.Empty(_replay.Context.HitErrors.Values);
    }

    [Fact]
    public void ReconnectWithSameProfileCannotUseAnOldProcessPointer()
    {
        // Both contexts scan at tick 1 and first read BeatmapClass at tick 2.
        Poll(0);
        Assert.Equal("A.osu", _replay.Context.Beatmap.Filename);
        var nextImage = new Image(_profile);
        nextImage.Put(0x1FFC, 0x2200);
        nextImage.Put(0x2200, 7);
        nextImage.Put(0x1200, 0x1800);
        nextImage.String(0x1878, 0x1900, "Another set");
        nextImage.String(0x1890, 0x1A00, "New.osu");
        var nextReader = new StableMemoryReader(nextImage, _profile, NullLogger.Instance);
        Assert.True(nextReader.TryScan());
        var sample = nextReader.Read(2, 2, "Songs", true, _replay.Memory);
        Assert.Equal(7, sample.RawStatus);
        Assert.Equal("New.osu", sample.General!.OsuFileName);
        Assert.Equal("Another set", sample.General.FolderName);
    }
}
