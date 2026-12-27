using KeyAsio.Configuration.Models;
using KeyAsio.Sync;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Sources;
using KeyAsio.Sync.States;
using MemoryReadingTest;

namespace KeyAsio.UnitTests.Stable;

public sealed class StableReplayTests
{
    private static readonly StableGeneralData Play = new(2, "Songs", "Set", "B.osu", "User",
        (int)Mods.DoubleTime, true, 100, 42, 1, 54321);

    [Fact]
    public void SelectionRetryTrace_ReplaysThroughProductionCoordinator()
    {
        using var trace = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Stable", "selection-retry.jsonl"));
        var replay = new StableReplay();
        var ctx = replay.Context;
        List<OsuMemoryStatus> transitions = [];
        var starts = new List<(string? Map, Mods Mods, bool Replay, int Time)>();
        List<(int, int)> breaks = [];
        ctx.OnStatusChanged = (_, status) =>
        {
            transitions.Add(status);
            if (status == OsuMemoryStatus.Playing)
                starts.Add((ctx.Beatmap.Filename, ctx.PlayMods, ctx.IsReplay, ctx.PlayTime));
            return Task.CompletedTask;
        };
        ctx.OnComboChanged = (old, current) =>
        {
            if (PlayingState.ShouldPlayComboBreak(ctx.ClientType, ctx.Score, old, current)) breaks.Add((old, current));
            return Task.CompletedTask;
        };
        var times = StableTrace.Read(trace).Select(replay.Step).ToArray();
        Assert.Equal(("Play.osu", Mods.DoubleTime, true, -498), Assert.Single(starts));
        Assert.Equal([0, 0, 35600, 35602, -500, -498, -495, 1002, 1005, -500, -497, 10000, 0], times);
        Assert.Equal([OsuMemoryStatus.GameStartup, OsuMemoryStatus.BeatmapProcessing, OsuMemoryStatus.SongSelection,
            OsuMemoryStatus.Unknown, OsuMemoryStatus.Playing, OsuMemoryStatus.ResultsScreen, OsuMemoryStatus.NotRunning],
            transitions);
        Assert.Empty(breaks);
        Assert.Equal(0, ctx.ProcessId);
        Assert.False(ctx.IsReplay);
        Assert.Equal(default, ctx.Beatmap);
    }

    [Fact]
    public void OnePollPublishesOneCompleteFrame_AndCleanupRemovesAllSessionFields()
    {
        var replay = new StableReplay();
        var frames = new List<GameSyncSnapshot>();
        replay.Source.SnapshotReceived += (_, snapshot) => frames.Add(snapshot.Clone());
        var ctx = replay.Context;
        var observed = new List<(int Combo, string? File, int Score, int Time)>();
        ctx.OnStatusChanged = (_, _) =>
        {
            observed.Add((ctx.Combo, ctx.Beatmap.Filename, ctx.Score, ctx.BaseMemoryTime));
            return Task.CompletedTask;
        };
        var selection = Play with { StatusAfter = 5, OsuFileName = "A.osu" };
        replay.Step(new(0, 1, 5, 3, selection));
        var playing = new StableMemorySample(2, 1, 2, 0, Play, new(Great: 42, Perfect: 1, Good: 0, Ok: 0, Meh: 0, Miss: 0));
        replay.Step(playing);
        replay.Step(playing);
        replay.Step(new(4, 1, 2, 2, HitErrors: new(1, [4])));
        replay.Step(new(6, 0));
        replay.Step(new(8, 0));
        Assert.Equal(4, frames.Count);
        Assert.Equal([(0, "A.osu", 0, 3), (42, "B.osu", 54321, 0), (0, null, 0, 0)], observed);
        Assert.True(frames[1].IsReplay);
        Assert.Equal(42, frames[1].Statistics.Great);
        Assert.Equal([4], frames[2].HitErrors.Values);
        var last = frames[^1];
        Assert.Equal(OsuMemoryStatus.NotRunning, last.Status);
        Assert.Equal(Mods.None, last.PlayMods);
        Assert.Null(last.Username);
        Assert.False(last.IsReplay);
        Assert.Equal(SyncStatistics.Empty, last.Statistics);
        Assert.Equal(SyncHitErrors.Empty, last.HitErrors);
        Assert.Equal(0, ctx.BaseMemoryTime);
    }

    [Theory]
    [InlineData(0, 555, 100)]
    [InlineData(null, 555, 100)]
    [InlineData(1, 0, 100)]
    [InlineData(1, null, 100)]
    [InlineData(1, 555, 555)]
    public void ScoreV2RequiresActiveProcessorAndPositiveScore(int? processor, int? v2, int expected)
    {
        var replay = new StableReplay();
        replay.Step(new(0, 1, 2, 0, Play with { ScoreProcessor = processor, ScoreV2 = v2 }));
        Assert.Equal(expected, replay.Context.Score);
    }

    [Fact]
    public void PartialReadsCannotMixBeatmapsOrReplayHitErrors()
    {
        var replay = new StableReplay();
        replay.Step(new(0, 1, 2, 20, Play, new(1, 2, 3, 4, 5, 6), new(2, [-2, 5])));
        var ctx = replay.Context;
        replay.Step(new(2, 1, 2, 22, new(2, "Songs", "Other")));
        Assert.Equal(Path.Combine("Songs", "Set", "B.osu"), ctx.Beatmap.FilenameFull);
        Assert.Equal(42, ctx.Combo);
        Assert.Equal(54321, ctx.Score);
        Assert.Equal(2, ctx.Statistics.Great);
        Assert.Equal(2, ctx.HitErrors.Index);
        Assert.Empty(ctx.HitErrors.Values);
        replay.Step(new(4, 1, 2, 24, Play with { StatusAfter = 7, Combo = 0 }));
        replay.Step(new(6, 1));
        Assert.Equal(22, ctx.BaseMemoryTime);
        Assert.Equal(42, ctx.Combo);
        replay.Step(new(8, 1, 7, 30, new(7)));
        Assert.False(ctx.IsReplay);
        Assert.Equal(0, ctx.Score);
        Assert.Equal(0, ctx.Combo);
        Assert.Equal(SyncStatistics.Empty, ctx.Statistics);
        Assert.Equal(SyncHitErrors.Empty, ctx.HitErrors);
    }

    [Fact]
    public void SameStatusBeatmapReplacementReentersOnce_ClockSeekDoesNot()
    {
        var replay = new StableReplay();
        var entered = new List<string?>();
        replay.Context.OnStatusChanged = (_, _) =>
        {
            entered.Add(replay.Context.Beatmap.Filename);
            return Task.CompletedTask;
        };
        replay.Step(new(0, 1, 2, 15000, Play));
        replay.Step(new(2, 1, 2, -1000));
        replay.Step(new(4, 1, 2, -997, Play with { OsuFileName = "C.osu" }));
        replay.Step(new(6, 1, 2, -994, Play with { OsuFileName = "C.osu" }));
        Assert.Equal(["B.osu", "C.osu"], entered);
    }

    [Theory]
    [InlineData(Mods.None, 100)]
    [InlineData(Mods.DoubleTime, 150)]
    [InlineData(Mods.Nightcore, 150)]
    [InlineData(Mods.HalfTime, 75)]
    public void DeterministicClock_RespectsRateCapAndNegativeLeadIn(Mods mods, int expected)
    {
        var replay = new StableReplay();
        Assert.Equal(-200, replay.Step(new(0, 1, 2, -200, Play with { Mods = (int)mods })));
        Assert.Equal(-200 + expected, replay.Step(new(500, 1, 2, -200)));
        Assert.Equal(0, replay.Step(new(502, 1, 5, 0, Play with { StatusAfter = 5 })));
        Assert.Equal(100, replay.Step(new(1000, 1, 5, 0)));
    }

    [Fact]
    public void ClockFiltersSmallJitterFreezesOnCorrectionThenAllowsASeek()
    {
        var replay = new StableReplay();
        Assert.Equal(1000, replay.Step(new(0, 1, 2, 1000, Play with { Mods = 0 })));
        Assert.Equal(1002, replay.Step(new(2, 1, 2, 996)));
        Assert.Equal(1000, replay.Context.BaseMemoryTime);
        Assert.Equal(1002, replay.Step(new(4, 1, 2, 995)));
        Assert.True(replay.Context.IsAudioPaused);
        Assert.Equal(1005, replay.Step(new(14, 1, 2, 995)));
        Assert.False(replay.Context.IsAudioPaused);
        Assert.Equal(-350, replay.Step(new(16, 1, 2, -350)));
    }

    [Fact]
    public void StableModeTable_OnlyPlayStartsGameplay()
    {
        for (int raw = 0; raw <= 23; raw++)
        {
            var replay = new StableReplay();
            replay.Step(new(0, 1, raw, 0, Play with { StatusAfter = raw }));
            var status = replay.Context.OsuStatus;
            Assert.True(Enum.IsDefined(status));
            Assert.Equal(raw, (int)status);
            Assert.Equal(raw == 2, GameStateMachine.IsGameplay(GameClientType.Stable, status));
            Assert.Equal(raw is 7 or 14 or 17 or 18, GameStateMachine.IsResults(status));
        }
        Assert.True(GameStateMachine.IsGameplay(GameClientType.Lazer, OsuMemoryStatus.BeatmapProcessing));
    }

    [Fact]
    public void SuppressionIgnoresLatePollAndReconnectDoesNotInheritThePreviousGame()
    {
        var replay = new StableReplay();
        replay.Step(new(0, 1, 2, 200, Play));
        replay.Source.SetMemoryScanSuppressed(true);
        replay.Step(new(2, 1, 2, 202));
        Assert.Equal(OsuMemoryStatus.NotRunning, replay.Context.OsuStatus);
        replay.Step(new(3, 0));
        replay.Source.SetMemoryScanSuppressed(false);
        replay.Step(new(4, 2, 5, 10, new(5)));
        Assert.Equal(OsuMemoryStatus.SongSelection, replay.Context.OsuStatus);
        Assert.Equal(2, replay.Context.ProcessId);
        Assert.Null(replay.Context.Username);
        Assert.Equal(Mods.None, replay.Context.PlayMods);
        Assert.Equal(default, replay.Context.Beatmap);
        Assert.False(replay.Context.IsReplay);
    }

    [Fact]
    public void MissingClockDelaysPlayAndInvalidModesCannotStartGameplay()
    {
        var replay = new StableReplay();
        replay.Step(new(0, 1, 5, 47000, Play with { StatusAfter = 5 }));
        replay.Step(new(2, 1, 2, null, Play));
        Assert.Equal(StableReadDecision.WaitingForTime, replay.Decision);
        Assert.Equal(OsuMemoryStatus.Unknown, replay.Context.OsuStatus);
        Assert.Equal(0, replay.Context.Score);
        replay.Step(new(4, 1, 2, -10, Play));
        Assert.Equal(OsuMemoryStatus.Playing, replay.Context.OsuStatus);
        replay.Step(new(6, 1, 400, 40, new(400)));
        Assert.Equal(StableReadDecision.InvalidMode, replay.Decision);
        Assert.Equal(OsuMemoryStatus.Unknown, replay.Context.OsuStatus);
        Assert.False(replay.Context.IsReplay);
        Assert.Equal(0, replay.Context.Combo);
    }

    [Fact]
    public void RecordedPreviewClockAndLateCombo_DoNotCauseASecondPlayTransition()
    {
        using var trace = File.OpenText(Path.Combine(AppContext.BaseDirectory, "Stable", "preview-miss.jsonl"));
        var replay = new StableReplay();
        int starts = 0;
        var ctx = replay.Context;
        ctx.OnStatusChanged = (_, status) =>
        {
            if (status == OsuMemoryStatus.Playing) starts++;
            return Task.CompletedTask;
        };
        var snapshots = StableTrace.Read(trace).ToDictionary(s => s.AtMs, sample =>
        {
            var time = replay.Step(sample);
            return (time, ctx.ClockPending, ctx.Combo, ctx.Statistics.Miss, ctx.Score);
        });
        Assert.Equal(1, starts);
        foreach (long at in new long[] { 9783, 9892, 9895, 9898, 11744 })
        {
            Assert.True(snapshots[at].ClockPending);
            Assert.Equal(0, snapshots[at].time);
        }
        Assert.False(snapshots[11747].ClockPending);
        Assert.Equal(-40, snapshots[11747].time);
        Assert.Equal(1, snapshots[77837].Miss);
        Assert.Equal(230, snapshots[77837].Combo);
        Assert.Equal(1_335_330, snapshots[77837].Score);
        Assert.Equal(0, snapshots[77871].Combo);
        Assert.Equal(OsuMemoryStatus.NotRunning, ctx.OsuStatus);
    }

    [Fact]
    public void PreviewHoldReleasesOnAdvancingPositiveTimeOrTheFirstScoringEvent()
    {
        foreach (bool hit in new[] { false, true })
        {
            var replay = new StableReplay();
            var data = new StableGeneralData(2, "Songs", "Set", "A.osu");
            replay.Step(new(0, 1, 5, 40_000, data with { StatusAfter = 5 }));
            replay.Step(new(2, 1, 2, 40_000, data));
            Assert.True(replay.Context.ClockPending);
            replay.Step(new(4, 1, 2, 0, Statistics: SyncStatistics.Empty));
            Assert.Equal(0, replay.Step(new(6, 1, 2, 16, Statistics: SyncStatistics.Empty)));
            int gameTime = hit ? 16 : 18;
            Assert.Equal(gameTime, replay.Step(new(8, 1, 2, gameTime, Play: new(0, (ushort)(hit ? 1 : 0)))));
            Assert.False(replay.Context.ClockPending);
        }
    }

    [Fact]
    public void LocalRecordingRetainsBeatmapIdentityAndAliasesOnlyPlayer()
    {
        var output = new StringWriter();
        var general = Play with { SongsDirectory = "D:/歌曲", BeatmapMd5 = "0123456789abcdef0123456789abcdef" };
        new StableTrace.Writer(output).Write(new(1, 17, 2, -100, general));
        var data = Assert.Single(StableTrace.Read(new StringReader(output.ToString())));
        Assert.Equal(general with { Username = "Player0" }, data.General);
        output = new StringWriter();
        new StableTrace.Writer(output, true).Write(data);
        Assert.DoesNotContain(general.BeatmapMd5, output.ToString());
        Assert.DoesNotContain("B.osu", output.ToString());
    }

    [Fact]
    public void TraceRoundTripRedactsPersonalFieldsAndPreservesMissingReads()
    {
        var output = new StringWriter();
        var writer = new StableTrace.Writer(output, redactBeatmap: true);
        writer.Write(new(1, 17, 2, -100, Play with { SongsDirectory = "private-dir" }, HitErrors: new(1, [20])));
        writer.Write(new(2, 17, 2, General: Play));
        var text = output.ToString();
        Assert.DoesNotContain("private-dir", text);
        Assert.DoesNotContain("User", text);
        Assert.DoesNotContain("B.osu", text);
        var data = StableTrace.Read(new StringReader(text)).ToArray();
        Assert.Equal(-100, data[0].AudioTime);
        Assert.Equal([20], data[0].HitErrors!.Value.Values);
        Assert.Null(data[1].AudioTime);
        Assert.Equal(data[0].General!.OsuFileName, data[1].General!.OsuFileName);
        Assert.Throws<InvalidDataException>(() => StableTrace.Read(new StringReader(text + "{}")).ToArray());
    }
}
