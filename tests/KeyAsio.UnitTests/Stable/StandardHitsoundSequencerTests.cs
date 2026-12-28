using Coosu.Beatmap;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Sync;
using KeyAsio.Sync.Abstractions;
using KeyAsio.Sync.AudioProviders;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NAudio.Wave;

namespace KeyAsio.UnitTests.Stable;

public sealed class StandardHitsoundSequencerTests : IDisposable
{
    private sealed class ManualClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }

    private readonly ServiceProvider _services;
    private readonly SyncSessionContext _context;
    private readonly StandardHitsoundSequencer _sequencer;
    private int _hitCount;

    public StandardHitsoundSequencerTests()
    {
        var settings = new AppSettings();
        _context = new SyncSessionContext(settings, new ManualClock()) { IsStarted = true };
        var engine = new Mock<IPlaybackEngine>();
        engine.SetupGet(x => x.CurrentDevice).Returns(Mock.Of<IWavePlayer>());
        _services = new ServiceCollection().AddLogging().AddAudioModule().AddSyncModule()
            .AddSingleton(settings).AddSingleton(_context).AddSingleton(engine.Object)
            .AddSingleton(Mock.Of<IPlaybackRuntimeState>()).AddSingleton(Mock.Of<ISkinResourceProvider>())
            .BuildServiceProvider();
        _sequencer = _services.GetRequiredService<StandardHitsoundSequencer>();
    }

    private async Task LoadAsync(int od, params int[] offsets)
    {
        var session = _services.GetRequiredService<GameplaySessionManager>();
        session.OsuFile = OsuFile.CreateEmpty();
        session.OsuFile.Difficulty!.OverallDifficulty = od;
        var audio = _services.GetRequiredService<GameplayAudioService>();
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        foreach (var offset in offsets)
        {
            var id = Guid.NewGuid();
            foreach (var name in new[] { "normal-hitnormal", "normal-hitclap" })
            {
                var node = PlaybackEvent.Create(id, offset, 1, 0, name, ResourceOwner.UserSkin, SampleLayer.Primary);
                session.KeyList.Add(node);
                await audio.AddHitsoundCacheAsync(node, "", "{internal}", format);
            }
        }
        _sequencer.SeekTo(0);
    }

    private void Poll(int time, int? error = null)
    {
        _context.HitErrors = error.HasValue ? new(++_hitCount, [error.Value]) : new(_hitCount, []);
        _context.ApplyPlayback(time, OsuMemoryStatus.Playing, 0, false, false);
    }

    private double[] Press(int time)
    {
        Poll(time);
        var buffer = new List<PlaybackInfo>();
        _sequencer.ProcessInteraction(buffer, 0, 2);
        return buffer.Select(x => x.PlaybackEvent.Offset).ToArray();
    }

    [Theory]
    [InlineData(Mods.NoMod, 139)]
    [InlineData(Mods.DoubleTime, 139)]
    [InlineData(Mods.HardRock, 115)]
    [InlineData(Mods.Easy, 169)]
    public async Task StableLateWindowUsesMapTimeAndLeavesEarlyWindowUnchanged(Mods mods, int limit)
    {
        _context.PlayMods = mods;
        await LoadAsync(6, 51986, 52397);
        Assert.Empty(Press(51986 - 101));
        _sequencer.SeekTo(51986 + limit);
        Assert.Equal([51986, 51986], Press(51986 + limit));
        Assert.Empty(Press(52397 + limit + 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task UnjudgedPressCanBeCorrectedWithoutTakingNextObject(int delay)
    {
        await LoadAsync(7, 125008, 125158);
        Poll(124904, 44);
        Assert.Equal([125008, 125008], Press(124960 + delay));
        Assert.Equal([125008, 125008], Press(125103 + delay));
        Poll(125110, 95);
        Assert.Equal([125158, 125158], Press(125252 + delay));
    }

    [Fact]
    public async Task CorrectionCanArriveAfterItsJudgementPollAndOnlyPlaysOnce()
    {
        await LoadAsync(7, 27208);
        Poll(27135, 74);
        Assert.Equal([27208, 27208], Press(27221));
        Poll(27312, 103);
        Assert.Equal([27208, 27208], Press(27316));
        Assert.Empty(Press(27335));
    }

    [Fact]
    public async Task ConfirmedHitDoesNotRepeatOnEarlyPressForNextNote()
    {
        await LoadAsync(7, 4483, 4558);
        Poll(4400, 0);
        Assert.Equal([4483, 4483], Press(4482));
        Poll(4484, -1);
        Assert.Equal([4558, 4558], Press(4542));
    }

    [Fact]
    public async Task ExtendedWindowCannotDisplaceAnAlreadyDueNote()
    {
        await LoadAsync(7, 102883, 102958);
        Assert.Equal([102958, 102958], Press(103000));
    }

    [Fact]
    public async Task NoCorrectionWithoutStableJudgementsOrDuringReplay()
    {
        await LoadAsync(7, 1000, 2000);
        Assert.Equal([1000, 1000], Press(985));
        Assert.Empty(Press(1080));
        _context.IsReplay = true;
        Poll(1500, 0);
        Assert.Equal([2000, 2000], Press(1985));
        Assert.Empty(Press(2080));
    }

    [Fact]
    public async Task SeekingClearsUnconfirmedGroupAndPreservesAutoPlayback()
    {
        await LoadAsync(7, 1000, 2000);
        Poll(800, 0);
        Assert.Equal([1000, 1000], Press(985));
        _sequencer.SeekTo(1800);
        Assert.Empty(Press(1080));
        Poll(2000);
        var buffer = new List<PlaybackInfo>();
        _sequencer.ProcessAutoPlay(buffer, false);
        Assert.Equal([2000, 2000], buffer.Select(x => x.PlaybackEvent.Offset));
        Assert.Empty(Press(2080));
    }

    [Fact]
    public async Task LazerRetainsOriginalWindowAndDoesNotReplayGroups()
    {
        _context.ClientType = GameClientType.Lazer;
        await LoadAsync(6, 51986, 52397);
        Poll(51780, 0);
        Assert.Empty(Press(52101));
        Assert.Equal([52397, 52397], Press(52370));
        Assert.Empty(Press(52420));
    }

    public void Dispose() => _services.Dispose();
}
