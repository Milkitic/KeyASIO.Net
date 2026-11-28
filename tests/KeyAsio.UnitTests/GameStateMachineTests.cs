using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync;
using KeyAsio.Sync.Abstractions;
using KeyAsio.Sync.AudioProviders;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;
using KeyAsio.Sync.States;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NAudio.Wave;

namespace KeyAsio.UnitTests;

public sealed class GameStateMachineTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public async Task EnterFromAsync_UnknownStatus_FallsBackToSongSelection()
    {
        var browsingState = new RecordingGameState();
        var playingState = new RecordingGameState();
        var stateMachine = new GameStateMachine(new Dictionary<OsuMemoryStatus, IGameState>
        {
            [OsuMemoryStatus.SongSelection] = browsingState,
            [OsuMemoryStatus.Playing] = playingState
        });

        var context = new SyncSessionContext(new AppSettings());

        await stateMachine.EnterFromAsync(context, OsuMemoryStatus.Playing, OsuMemoryStatus.BeatmapProcessing,
            TestContext.Current.CancellationToken);

        Assert.Same(browsingState, stateMachine.Current);
        Assert.Equal(OsuMemoryStatus.SongSelection, stateMachine.CurrentStatus);
        Assert.Equal(1, browsingState.EnterCount);
    }

    [Fact]
    public async Task TransitionToAsync_PropagatesCancellationTokenToTargetState()
    {
        var playingState = new RecordingGameState();
        var stateMachine = new GameStateMachine(new Dictionary<OsuMemoryStatus, IGameState>
        {
            [OsuMemoryStatus.Playing] = playingState
        });

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await stateMachine.TransitionToAsync(new SyncSessionContext(new AppSettings()), OsuMemoryStatus.Playing,
            cts.Token);

        Assert.True(playingState.LastCancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task NotRunningState_StopsActiveGameplaySession()
    {
        var appSettings = new AppSettings();
        var context = new SyncSessionContext(appSettings)
        {
            IsStarted = true,
            OsuStatus = OsuMemoryStatus.Playing
        };

        var playbackEngine = new Mock<IPlaybackEngine>();
        var runtimeState = new Mock<IPlaybackRuntimeState>();
        var skinResources = new Mock<ISkinResourceProvider>();
        using var audioService = new GameplayAudioService(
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

        var stoppedRaised = false;
        sessionManager.SessionStopped += () => stoppedRaised = true;

        var notRunningState = new NotRunningState(sessionManager);
        await notRunningState.EnterAsync(context, OsuMemoryStatus.Playing);

        Assert.False(context.IsStarted);
        Assert.True(stoppedRaised);
    }

    [Fact]
    public async Task SyncController_RapidStatusFlicker_SerializesTransitionsAndEndsStarted()
    {
        var beatmapPath = Path.Combine(_tempDir, "flicker.osu");
        File.WriteAllText(beatmapPath, """
            osu file format v14

            [General]
            AudioFilename: audio.mp3
            AudioLeadIn: 0
            PreviewTime: -1
            Mode: 0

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
            256,192,1000,1,0,0:0:0:0:
            """);

        var appSettings = new AppSettings();
        var context = new SyncSessionContext(appSettings)
        {
            Beatmap = new BeatmapIdentifier(_tempDir, "flicker.osu"),
            BaseMemoryTime = 0
        };

        var playbackEngine = new Mock<IPlaybackEngine>();
        var device = new Mock<IWavePlayer>();
        playbackEngine.SetupGet(x => x.CurrentDevice).Returns(device.Object);
        playbackEngine.SetupGet(x => x.EngineWaveFormat).Returns(new WaveFormat(44100, 16, 2));
        playbackEngine.SetupGet(x => x.SourceWaveFormat).Returns(new WaveFormat(44100, 16, 2));

        var runtimeState = new Mock<IPlaybackRuntimeState>();
        runtimeState.SetupGet(x => x.SelectedSkinFolder).Returns("{internal}");

        var skinResources = new Mock<ISkinResourceProvider>();
        var extensionHost = new Mock<ISyncExtensionHost>();
        using var audioService = new GameplayAudioService(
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

        using var controller = new SyncController(
            NullLogger<PlayingState>.Instance,
            NullLogger<StandardHitsoundSequencer>.Instance,
            NullLogger<TaikoHitsoundSequencer>.Instance,
            NullLogger<ManiaHitsoundSequencer>.Instance,
            NullLogger<CatchHitsoundSequencer>.Instance,
            appSettings,
            playbackEngine.Object,
            runtimeState.Object,
            audioService,
            loader,
            sfxService,
            sessionManager,
            context,
            extensionHost.Object);

        // Rapid osu!stable memory flicker: Playing -> SongSelection -> Playing
        context.OsuStatus = OsuMemoryStatus.Playing;
        context.OsuStatus = OsuMemoryStatus.SongSelection;
        context.OsuStatus = OsuMemoryStatus.Playing;

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!context.IsStarted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(context.IsStarted);
        Assert.NotNull(sessionManager.LastResetPlayTime);
        Assert.Single(sessionManager.KeyList);
    }

    public void Dispose()
    {
        Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class RecordingGameState : IGameState
    {
        public int EnterCount { get; private set; }
        public CancellationToken LastCancellationToken { get; private set; }

        public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from)
            => EnterAsync(ctx, from, CancellationToken.None);

        public Task EnterAsync(SyncSessionContext ctx, OsuMemoryStatus from, CancellationToken cancellationToken)
        {
            EnterCount++;
            LastCancellationToken = cancellationToken;
            return Task.CompletedTask;
        }

        public void Exit(SyncSessionContext ctx, OsuMemoryStatus to) { }
        public void OnTick(SyncSessionContext ctx, int prevMs, int currMs, bool isAudioPaused) { }
        public void OnComboChanged(SyncSessionContext ctx, int oldCombo, int newCombo) { }
        public void OnBeatmapChanged(SyncSessionContext ctx, BeatmapIdentifier beatmap) { }
        public void OnModsChanged(SyncSessionContext ctx, Mods oldMods, Mods newMods) { }
    }
}
