using Coosu.Beatmap.Sections.GamePlay;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync;
using KeyAsio.Sync.Abstractions;
using KeyAsio.Sync.AudioProviders;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;
using KeyAsio.Sync.States;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NAudio.Wave;

namespace KeyAsio.UnitTests;

public sealed class PlayingStateTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory().FullName;

    [Theory]
    [InlineData(0, 30, 0, false)]
    [InlineData(1, 19, 0, false)]
    [InlineData(1, 20, 0, true)]
    [InlineData(1, 30, 29, true)]
    [InlineData(1, 30, 30, false)]
    public void StableComboBreak_PreservesMemoryWorkarounds(int score, int oldCombo, int newCombo, bool expected)
    {
        Assert.Equal(expected,
            PlayingState.ShouldPlayComboBreak(GameClientType.Stable, score, oldCombo, newCombo));
    }

    [Theory]
    [InlineData(0, 20, 0, false)]
    [InlineData(0, 21, 0, true)]
    [InlineData(0, 30, 29, false)]
    [InlineData(0, 30, 30, false)]
    public void LazerComboBreak_DoesNotRequireScoreOrJudgements(int score, int oldCombo, int newCombo, bool expected)
    {
        Assert.Equal(expected,
            PlayingState.ShouldPlayComboBreak(GameClientType.Lazer, score, oldCombo, newCombo));
    }

    [Theory]
    [InlineData(-1500, -1500, 13000, 10000)]
    [InlineData(0, 0, 13000, 10000)]
    [InlineData(500, 0, 13500, 10500)]
    [InlineData(45000, 44000, 58000, 55000)]
    public void BeatmapHitsoundLoader_CalculateInitialPrecacheWindow_CoversStartAndMidSongSeek(
        int playTime, int expectedStart, int expectedEnd, int expectedNext)
    {
        var window = BeatmapHitsoundLoader.CalculateInitialPrecacheWindow(playTime);

        Assert.Equal(expectedStart, window.CacheStart);
        Assert.Equal(expectedEnd, window.CacheEnd);
        Assert.Equal(expectedNext, window.NextCachingTime);
    }

    [Fact]
    public async Task StartAsync_WhenAudioTimeAlreadyAtZero_InitializesSequencerWithoutNeedingRetryTick()
    {
        var beatmapPath = CreateMinimalBeatmap("standard.osu", mode: 0, noteOffsetMs: 1000);
        using var harness = CreateHarness();

        harness.Context.OsuStatus = OsuMemoryStatus.Playing;
        harness.Context.BaseMemoryTime = 0;
        harness.Context.Beatmap = new BeatmapIdentifier(Path.GetDirectoryName(beatmapPath)!, Path.GetFileName(beatmapPath));

        await harness.PlayingState.EnterAsync(harness.Context, OsuMemoryStatus.SongSelection,
            TestContext.Current.CancellationToken);

        Assert.True(harness.Context.IsStarted);
        Assert.NotNull(harness.SessionManager.LastResetPlayTime);
        Assert.InRange(harness.SessionManager.LastResetPlayTime.Value, 0, 100);
        Assert.Single(harness.SessionManager.KeyList);

        // Even with strictly forward ticks (prevMs <= currMs), the sequencer must already be populated.
        harness.Context.BaseMemoryTime = 1000;
        harness.PlayingState.OnTick(harness.Context, prevMs: 990, currMs: 1000, isAudioPaused: false);

        var buffer = new List<PlaybackInfo>();
        harness.SessionManager.CurrentHitsoundSequencer.ProcessInteraction(buffer, keyIndex: 0, keyTotal: 2);

        // Note was dequeued on hit; pressing again at the same timestamp must not hit a second note.
        var secondBuffer = new List<PlaybackInfo>();
        harness.SessionManager.CurrentHitsoundSequencer.ProcessInteraction(secondBuffer, keyIndex: 0, keyTotal: 2);
        Assert.Empty(secondBuffer);
    }

    [Fact]
    public async Task StartAsync_WhenAudioTimeWasPreviewTimeAndThenRewindsToZero_TriggersRetryAndReseeks()
    {
        var beatmapPath = CreateMinimalBeatmap("preview-rewind.osu", mode: 0, noteOffsetMs: 1000);
        using var harness = CreateHarness();

        var trackingSequencer = new TrackingSequencer();
        harness.SessionManager.InitializeProviders(trackingSequencer, trackingSequencer, trackingSequencer, trackingSequencer);

        harness.Context.OsuStatus = OsuMemoryStatus.Playing;
        harness.Context.BaseMemoryTime = 50000; // Still at song-selection preview time
        harness.Context.Beatmap = new BeatmapIdentifier(Path.GetDirectoryName(beatmapPath)!, Path.GetFileName(beatmapPath));

        await harness.PlayingState.EnterAsync(harness.Context, OsuMemoryStatus.SongSelection,
            TestContext.Current.CancellationToken);

        Assert.True(harness.Context.IsStarted);
        Assert.True(trackingSequencer.SeekHistory.Count >= 1);
        Assert.True(trackingSequencer.SeekHistory[^1] >= 50000);

        // Now game audio jumps to 0ms after StartAsync finished.
        harness.Context.BaseMemoryTime = 0;
        harness.PlayingState.OnTick(harness.Context, prevMs: 0, currMs: 0, isAudioPaused: false);

        // Even if SyncController's prevMs already caught up to 0, LastResetPlayTime (>= 50000) catches the rewind!
        Assert.Equal(0, trackingSequencer.SeekHistory[^1]);
        Assert.Equal(0, harness.SessionManager.LastResetPlayTime);
    }

    [Fact]
    public async Task StartAsync_WithManiaBeatmap_UsesManiaSequencerForFillAudioList()
    {
        var beatmapPath = CreateMinimalBeatmap("mania.osu", mode: 3, noteOffsetMs: 1000);
        using var harness = CreateHarness();

        var standardSequencer = new TrackingSequencer();
        var maniaSequencer = new TrackingSequencer();
        harness.SessionManager.InitializeProviders(standardSequencer, standardSequencer, standardSequencer, maniaSequencer);

        harness.Context.OsuStatus = OsuMemoryStatus.Playing;
        harness.Context.BaseMemoryTime = 0;
        harness.Context.Beatmap = new BeatmapIdentifier(Path.GetDirectoryName(beatmapPath)!, Path.GetFileName(beatmapPath));

        await harness.PlayingState.EnterAsync(harness.Context, OsuMemoryStatus.SongSelection,
            TestContext.Current.CancellationToken);

        Assert.Equal(GameMode.Mania, harness.SessionManager.OsuFile?.General?.Mode);
        Assert.Equal(0, standardSequencer.FillCount);
        Assert.Equal(1, maniaSequencer.FillCount);
        Assert.Single(maniaSequencer.SeekHistory);
    }

    [Fact]
    public async Task StartAsync_WhenCanceledByStop_DoesNotMarkContextStarted()
    {
        var beatmapPath = CreateMinimalBeatmap("cancel-start.osu", mode: 0, noteOffsetMs: 1000);
        using var harness = CreateHarness();

        harness.Context.OsuStatus = OsuMemoryStatus.Playing;
        harness.Context.BaseMemoryTime = 0;
        harness.Context.Beatmap = new BeatmapIdentifier(Path.GetDirectoryName(beatmapPath)!, Path.GetFileName(beatmapPath));

        using var cts = new CancellationTokenSource();
        var startTask = harness.PlayingState.EnterAsync(harness.Context, OsuMemoryStatus.SongSelection, cts.Token);

        // Immediately cancel and stop (simulating rapid Playing -> SongSelection flicker).
        cts.Cancel();
        harness.SessionManager.Stop();
        await startTask;

        Assert.False(harness.Context.IsStarted);
    }

    public void Dispose()
    {
        Directory.Delete(_tempDir, recursive: true);
    }

    private string CreateMinimalBeatmap(string filename, int mode, int noteOffsetMs)
    {
        var path = Path.Combine(_tempDir, filename);
        var content = $"""
            osu file format v14

            [General]
            AudioFilename: audio.mp3
            AudioLeadIn: 0
            PreviewTime: -1
            Mode: {mode}

            [Difficulty]
            HPDrainRate:5
            CircleSize:4
            OverallDifficulty:5
            ApproachRate:5
            SliderMultiplier:1.4
            SliderTickRate:1

            [TimingPoints]
            0,500,4,1,0,100,1,0

            [HitObjects]
            256,192,{noteOffsetMs},1,0,0:0:0:0:
            """;
        File.WriteAllText(path, content);
        return path;
    }

    private TestHarness CreateHarness()
    {
        var appSettings = new AppSettings();
        var context = new SyncSessionContext(appSettings);
        var playbackEngine = new Mock<IPlaybackEngine>();
        var device = new Mock<IWavePlayer>();
        playbackEngine.SetupGet(x => x.CurrentDevice).Returns(device.Object);
        playbackEngine.SetupGet(x => x.EngineWaveFormat).Returns(new WaveFormat(44100, 16, 2));
        playbackEngine.SetupGet(x => x.SourceWaveFormat).Returns(new WaveFormat(44100, 16, 2));

        var runtimeState = new Mock<IPlaybackRuntimeState>();
        runtimeState.SetupGet(x => x.SelectedSkinFolder).Returns("{internal}");

        var skinResources = new Mock<ISkinResourceProvider>();
        var audioService = new GameplayAudioService(
            NullLogger<GameplayAudioService>.Instance,
            context,
            appSettings,
            playbackEngine.Object,
            new AudioCacheManager(NullLogger<AudioCacheManager>.Instance),
            runtimeState.Object,
            skinResources.Object);

        var loader = new BeatmapHitsoundLoader(NullLogger<BeatmapHitsoundLoader>.Instance, appSettings, audioService);
        var sfxService = new SfxPlaybackService(NullLogger<SfxPlaybackService>.Instance, playbackEngine.Object, appSettings);
        var sessionManager = new GameplaySessionManager(
            NullLogger<GameplaySessionManager>.Instance,
            audioService,
            playbackEngine.Object,
            context,
            loader,
            sfxService);

        var std = new StandardHitsoundSequencer(NullLogger<StandardHitsoundSequencer>.Instance, appSettings, context,
            playbackEngine.Object, audioService, sessionManager);
        var taiko = new TaikoHitsoundSequencer(NullLogger<TaikoHitsoundSequencer>.Instance, appSettings, context,
            playbackEngine.Object, audioService, sessionManager);
        var catchSeq = new CatchHitsoundSequencer(NullLogger<CatchHitsoundSequencer>.Instance, appSettings, context,
            playbackEngine.Object, audioService, sessionManager);
        var mania = new ManiaHitsoundSequencer(NullLogger<ManiaHitsoundSequencer>.Instance, appSettings, context,
            playbackEngine.Object, audioService, sessionManager);
        sessionManager.InitializeProviders(std, taiko, catchSeq, mania);

        var playingState = new PlayingState(
            NullLogger<PlayingState>.Instance,
            appSettings,
            playbackEngine.Object,
            loader,
            sfxService,
            runtimeState.Object,
            sessionManager,
            audioService);

        return new TestHarness(context, audioService, sessionManager, playingState);
    }

    private sealed class TestHarness(
        SyncSessionContext context,
        GameplayAudioService audioService,
        GameplaySessionManager sessionManager,
        PlayingState playingState) : IDisposable
    {
        public SyncSessionContext Context { get; } = context;
        public GameplaySessionManager SessionManager { get; } = sessionManager;
        public PlayingState PlayingState { get; } = playingState;

        public void Dispose() => audioService.Dispose();
    }

    private sealed class TrackingSequencer : IHitsoundSequencer
    {
        public int FillCount { get; private set; }
        public List<int> SeekHistory { get; } = new();

        public void ProcessAutoPlay(List<PlaybackInfo> buffer, bool processHitQueueAsAuto) { }
        public void ProcessInteraction(List<PlaybackInfo> buffer, int keyIndex, int keyTotal) { }

        public void FillAudioList(IReadOnlyList<PlaybackEvent> nodeList, List<SampleEvent> keyList,
            List<PlaybackEvent> playbackList)
        {
            FillCount++;
            foreach (var node in nodeList)
            {
                if (node is SampleEvent sample)
                {
                    keyList.Add(sample);
                }
            }
        }

        public void SeekTo(int playTime) => SeekHistory.Add(playTime);
    }
}
