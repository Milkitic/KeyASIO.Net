using System.Security.Cryptography;
using System.Text;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Sources;
using MemoryReadingTest;

namespace KeyAsio.UnitTests.Stable;

public sealed class StableOsrTests
{
    private const string Chart = """
        osu file format v14

        [General]
        AudioFilename: silent.wav
        Mode: 0

        [Difficulty]
        HPDrainRate:5
        CircleSize:4
        OverallDifficulty:7
        ApproachRate:8
        SliderMultiplier:1.4
        SliderTickRate:1

        [TimingPoints]
        0,500,4,2,0,100,1,0

        [HitObjects]
        20,10,15,1,0,0:0:0:0:
        """;

    private static MemoryStream Replay()
    {
        var replay = new MemoryStream();
        using var writer = new BinaryWriter(replay, Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)0);
        writer.Write(20261217);
        writer.Write((byte)11);
        writer.Write(Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(Chart))));
        writer.Write((byte)11);
        writer.Write("PrivateUser");
        writer.Write((byte)0);
        foreach (ushort value in new ushort[] { 1, 2, 3, 4, 5, 6 }) writer.Write(value);
        writer.Write(12345);
        writer.Write((ushort)37);
        writer.Write(false);
        writer.Write((int)Mods.DoubleTime);
        writer.Write((byte)11);
        writer.Write("15|0.75,");
        writer.Write(0L);
        // Synthetic LZMA: two skip markers, lead-in, simultaneous K1 press/release,
        // a backwards delta (-1), M2 and a random seed.
        var block = Convert.FromBase64String(
            "XQAAgAD//////////wAYHwJDUQO0AFVX2FOrBKX1br+3/eHpCjo5dziB6ziisq9Z1b9p9shgKMCBdEKfeg4N5+TuVH8fc2OIeyM4iaXC2hL/x/4ouYA=");
        writer.Write(block.Length);
        writer.Write(block);
        replay.Position = 0;
        return replay;
    }

    [Fact]
    public void BinaryReplayAndMapProduceReproducibleEventsWithoutLiveScores()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "谱面.osu");
            File.WriteAllText(path, Chart);
            using var replay = Replay();
            var buffer = new StringWriter();
            var writer = new StableTrace.Writer(buffer);
            foreach (var sample in StableOsr.Read(replay, path)) writer.Write(sample);
            Assert.DoesNotContain("PrivateUser", buffer.ToString());
            var samples = StableTrace.Read(new StringReader(buffer.ToString())).ToArray();
            Assert.Equal(new StableReplayHeader(20261217, 12345, 37, new(4, 1, 5, 2, 3, 6)), samples[0].ReplayHeader);
            Assert.Equal([0L, 1, 4, 21, 22, 23], samples.Select(s => s.AtMs));
            Assert.Equal([10, 15, 15, 14, 40], samples.SelectMany(s => s.Input?.Frames ?? []).Select(f => f.Time));
            Assert.Equal(8f, samples[1].General?.AR);
            Assert.Equal(0.75, samples[2].ReplayLife);
            Assert.Equal(15, Assert.Single(samples[2].ObjectStarts!).Time);
            Assert.All(samples, s => Assert.True(s.Play == null && s.Statistics == null && s.General?.Combo == null));
            var output = new StringWriter();
            var timeline = new StableTimeline(output, path);
            foreach (var sample in samples) timeline.Step(sample);
            timeline.Finish();
            var report = output.ToString();
            Assert.Contains("input time=15 x=20 y=10 raw=5 down=K1 up=-", report);
            Assert.Contains("down=- up=K1", report);
            Assert.Contains("down=M2", report);
            Assert.Contains("inputs=5 buttonChanges=3 objects=1", report);
            Assert.Contains("score=12345 maxCombo=37", report);
            Assert.DoesNotContain("judgements ", report);
            File.AppendAllText(path, "\n");
            replay.Position = 0;
            Assert.Throws<InvalidDataException>(() => StableOsr.Read(replay, path).ToArray());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ManiaLaneBitmaskIsIndependentOfMouseButtons()
    {
        var output = new StringWriter();
        var timeline = new StableTimeline(output);
        timeline.Step(new(0, 1, 2, 10, new(2, "Songs", "Set", "A.osu", GameMode: 3),
            Input: new(0, [new(8, 5, 3, 0), new(10, 4, 3, 0)])));
        timeline.Step(new(2, 1, 2, 12, Input: new(3, [new(12, 0, 3, 0)])));
        timeline.Finish();
        Assert.Contains("lanes=0x5 down=0x5 up=-", output.ToString());
        Assert.Contains("lanes=0x4 down=- up=0x1", output.ToString());
        Assert.Contains("input discontinuity", output.ToString());
        Assert.DoesNotContain("K1", output.ToString());
    }

    [Theory]
    [InlineData("0|256|-500|0,-12345|0|0|7,")]
    [InlineData("0|NaN|10|5,")]
    [InlineData("0|50|60|32,")]
    [InlineData("0|1|2")]
    public void RejectsInvalidOrMissingInput(string payload) =>
        Assert.Throws<InvalidDataException>(() => StableOsr.ParseFrames(payload));
}
