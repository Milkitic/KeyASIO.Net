using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.Audio.SampleProviders;
using KeyAsio.Sync;
using KeyAsio.Sync.Abstractions;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NAudio.Wave;

namespace KeyAsio.UnitTests.Music;

public sealed class MusicStateTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("KeyAsioSession_");
    private readonly AppSettings _settings = new();
    private readonly RecordingMusicSink _mixer = new();
    private readonly ServiceProvider _services;
    private readonly SyncSessionContext _context;
    private readonly GameStateMachine _states;

    public MusicStateTests()
    {
        var engine = new Mock<IPlaybackEngine>();
        engine.SetupGet(x => x.CurrentDevice).Returns(Mock.Of<IWavePlayer>());
        engine.SetupGet(x => x.EngineWaveFormat).Returns(_mixer.WaveFormat);
        engine.SetupGet(x => x.SourceWaveFormat).Returns(_mixer.WaveFormat);
        engine.SetupGet(x => x.EffectMixer).Returns(Mock.Of<IMixingSampleProvider>());
        _services = new ServiceCollection()
            .AddLogging()
            .AddAudioModule()
            .AddSyncModule()
            .AddSingleton(_settings)
            .AddSingleton(engine.Object)
            .AddSingleton<IMusicPlaybackSink>(_mixer)
            .AddSingleton(Mock.Of<IPlaybackRuntimeState>(x => x.SelectedSkinFolder == _folder.FullName))
            .AddSingleton(Mock.Of<ISkinResourceProvider>())
            .BuildServiceProvider();
        _ = _services.GetRequiredService<SyncController>();
        _context = _services.GetRequiredService<SyncSessionContext>();
        _states = _services.GetRequiredService<GameStateMachine>();
    }

    [Fact]
    public async Task Playback_UsesSameBeatmapCacheAcrossTogglePauseRetryAndResults()
    {
        var files = MusicTestData.CreateBeatmap(_folder, "music");
        _context.Beatmap = new BeatmapIdentifier(files.Beatmap);
        _context.PlayMods = Mods.DoubleTime;
        _context.BeatmapOffset = 12;
        await TransitionAsync(OsuMemoryStatus.SongSelection);
        await TransitionAsync(OsuMemoryStatus.Playing);
        Assert.True(_context.IsStarted);

        var cache = _services.GetRequiredService<AudioCacheManager>();
        Assert.False(cache.TryGet(files.Audio, out _));
        _context.BaseMemoryTime = 100;
        _states.Tick(_context, 98, 100);
        Assert.Empty(_mixer.Inputs);

        _settings.Sync.EnableMixSync = true;
        await TickAsync(100, 200);
        await WaitForCacheAsync(cache, files.Audio);
        await TickAsync(200, 202);
        var track = Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(_mixer.Inputs));
        Assert.Equal(1.5f, track.PlaybackRate);
        Assert.Equal(TimeSpan.FromMilliseconds(229.5), track.PlaybackPosition);
        for (var i = 0; i < 5; i++) _states.Tick(_context, 202, 202);
        Assert.Empty(_mixer.Inputs);

        await TickAsync(202, 220);
        Assert.NotSame(track, Assert.Single(_mixer.Inputs));
        _states.Tick(_context, 220, 0);
        Assert.Empty(_mixer.Inputs);
        await TickAsync(0, 10);
        var retryTrack = Assert.Single(_mixer.Inputs);
        _services.GetRequiredService<GameplayAudioService>().ClearCaches();
        await TickAsync(10, 12);
        Assert.Empty(_mixer.Inputs);
        await WaitForCacheAsync(cache, files.Audio);
        await TickAsync(12, 14);
        Assert.NotSame(retryTrack, Assert.Single(_mixer.Inputs));

        _settings.Sync.EnableMixSync = false;
        _states.Tick(_context, 14, 16);
        Assert.Empty(_mixer.Inputs);

        _settings.Sync.EnableMixSync = true;
        await TickAsync(16, 20);
        await TransitionAsync(OsuMemoryStatus.ResultsScreen);
        Assert.Equal(1f, Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(_mixer.Inputs)).PlaybackRate);
        await TransitionAsync(OsuMemoryStatus.NotRunning);
        Assert.Empty(_mixer.Inputs);
        Assert.False(_context.IsStarted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessingThenPlaying_LoadsSingleNoteOnce(bool overlap)
    {
        _context.ClientType = GameClientType.Lazer;
        var files = MusicTestData.CreateBeatmap(_folder, "one");
        _context.Beatmap = new BeatmapIdentifier(files.Beatmap);
        await TransitionAsync(OsuMemoryStatus.SongSelection);

        var processing = TransitionAsync(OsuMemoryStatus.BeatmapProcessing);
        if (overlap)
            await Task.Delay(30, TestContext.Current.CancellationToken);
        else
            await processing;

        await Task.WhenAll(processing, TransitionAsync(OsuMemoryStatus.Playing));

        Assert.True(_context.IsStarted);
        var session = _services.GetRequiredService<GameplaySessionManager>();
        Assert.Equal(900, Assert.Single(session.KeyList).Offset);
    }

    [Fact]
    public async Task StablePreviewToLeadInIsNotARetryButRewindDuringPlayIs()
    {
        var files = MusicTestData.CreateBeatmap(_folder, "retry");
        _context.Beatmap = new BeatmapIdentifier(files.Beatmap);
        await TransitionAsync(OsuMemoryStatus.SongSelection);
        await TransitionAsync(OsuMemoryStatus.Playing);
        var effects = Mock.Get(_services.GetRequiredService<IPlaybackEngine>().EffectMixer!);
        effects.Invocations.Clear();
        _context.ApplyPlayback(0, OsuMemoryStatus.Playing, 0, false, clockPending: true);
        _states.Tick(_context, 45_000, 0);
        _states.Tick(_context, 124_464, 0);
        _context.ApplyPlayback(-500, OsuMemoryStatus.Playing, 0, false, clockPending: false);
        _states.Tick(_context, 45_000, -500);
        effects.Verify(x => x.RemoveAllMixerInputs(), Times.Never);
        _states.Tick(_context, 1000, -500);
        effects.Verify(x => x.RemoveAllMixerInputs(), Times.Once);
    }

    [Fact]
    public async Task StableImportDoesNotLoadTheSelectedSong()
    {
        var files = MusicTestData.CreateBeatmap(_folder, "import");
        _context.Beatmap = new BeatmapIdentifier(files.Beatmap);
        await TransitionAsync(OsuMemoryStatus.SongSelection);
        await TransitionAsync(OsuMemoryStatus.BeatmapProcessing);
        Assert.False(_context.IsStarted);
        Assert.Null(_services.GetRequiredService<GameplaySessionManager>().OsuFile);
        await TransitionAsync(OsuMemoryStatus.Playing);
        Assert.True(_context.IsStarted);
    }

    [Theory]
    [InlineData(false, -500)]
    [InlineData(true, -590)]
    public async Task MusicLeadIn_RemainsSilentUntilSourceStart(bool retry, int gameTime)
    {
        var files = MusicTestData.CreateBeatmap(_folder, "leadin");
        _context.Beatmap = new BeatmapIdentifier(files.Beatmap);
        _settings.Sync.EnableMixSync = true;
        await TransitionAsync(OsuMemoryStatus.Playing);
        await WaitForCacheAsync(_services.GetRequiredService<AudioCacheManager>(), files.Audio);

        if (retry)
        {
            await TickAsync(100, 110);
            Assert.Single(_mixer.Inputs);
            await TickAsync(110, gameTime - 10);
        }

        await TickAsync(gameTime - 10, gameTime);
        var buffer = new float[960]; // 10 ms of stereo output at 48 kHz
        foreach (var input in _mixer.Inputs)
        {
            Array.Clear(buffer);
            input.Read(buffer);
            Assert.Equal(0, buffer.Count(sample => Math.Abs(sample) > 1e-5f));
        }

        await TickAsync(gameTime, 250);
        Array.Clear(buffer);
        var track = Assert.Single(_mixer.Inputs);
        Assert.True(track.Read(buffer) > 0);
        Assert.Contains(buffer, sample => Math.Abs(sample) > 1e-5f);
    }

    private static async Task WaitForCacheAsync(AudioCacheManager cache, string path)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!cache.TryGet(path, out _))
            await Task.Delay(10, timeout.Token);
    }

    private Task TransitionAsync(OsuMemoryStatus next)
    {
        var previous = _context.OsuStatus;
        _context.OsuStatus = next;
        return _states.TransitionToAsync(_context, previous, next);
    }

    private async Task TickAsync(int previous, int current)
    {
        await Task.Delay(10, TestContext.Current.CancellationToken);
        _context.BaseMemoryTime = current;
        _states.Tick(_context, previous, current);
    }

    public void Dispose()
    {
        _services.GetRequiredService<GameplaySessionManager>().Stop();
        _services.GetRequiredService<AudioCacheManager>().ClearAll();
        _services.Dispose();
        _folder.Delete(recursive: true);
    }
}
