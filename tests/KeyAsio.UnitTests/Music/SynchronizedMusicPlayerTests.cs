using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync.Music;
using KeyAsio.Core.Audio.SampleProviders;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeyAsio.UnitTests.Music;

public sealed class SynchronizedMusicPlayerTests
{
    [Theory]
    [InlineData(Mods.NoMod, 1.0, 1025.0)]
    [InlineData(Mods.Nightcore, 1.5, 1025.0)]
    [InlineData(Mods.DoubleTime, 1.5, 1040)]
    [InlineData(Mods.HalfTime, 0.75, 1010)]
    public void SyncAudio_AppliesOffsetBeforeRatePositionCompensation(
        Mods mods,
        double expectedPlaybackRate,
        double expectedSourcePositionMilliseconds)
    {
        var audioEngine = new RecordingMusicSink();
        using var source = MusicTestData.CreateAudio();
        using var player = new SynchronizedMusicPlayer(
            NullLogger<SynchronizedMusicPlayer>.Instance,
            audioEngine)
        {
            Offset = 25,
            PlayMods = mods
        };

        player.SyncAudio(source, playTime: 1000);

        var variableSpeedProvider = Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(audioEngine.Inputs));
        Assert.Equal(expectedPlaybackRate, variableSpeedProvider.PlaybackRate, precision: 3);
        var expectedFrames = Math.Floor(expectedSourcePositionMilliseconds * MusicTestData.SampleRate / 1000d);
        Assert.Equal(expectedFrames * 1000d / MusicTestData.SampleRate,
            variableSpeedProvider.PlaybackPosition.TotalMilliseconds, precision: 3);
    }

    [Theory]
    [InlineData(12.3, 1012.2)]
    [InlineData(-12.3, 1036.8)]
    public void SyncAudio_UndoesBeatmapOffsetIncludedInGameClock(
        double beatmapOffset,
        double expectedSourcePositionMilliseconds)
    {
        var audioEngine = new RecordingMusicSink();
        using var source = MusicTestData.CreateAudio();
        using var player = new SynchronizedMusicPlayer(
            NullLogger<SynchronizedMusicPlayer>.Instance,
            audioEngine)
        {
            Offset = 24.5,
            BeatmapOffset = beatmapOffset
        };

        player.SyncAudio(source, playTime: 1000);
        var variableSpeedProvider = Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(audioEngine.Inputs));

        var expectedFrames = Math.Floor(expectedSourcePositionMilliseconds * MusicTestData.SampleRate / 1000d);
        Assert.Equal(expectedFrames * 1000d / MusicTestData.SampleRate,
            variableSpeedProvider.PlaybackPosition.TotalMilliseconds, precision: 3);
    }

    [Fact]
    public void SyncAudio_RuntimeBeatmapOffsetChangeKeepsRawAudioContinuous()
    {
        var audioEngine = new RecordingMusicSink();
        using var source = MusicTestData.CreateAudio();
        using var player = new SynchronizedMusicPlayer(
            NullLogger<SynchronizedMusicPlayer>.Instance,
            audioEngine)
        {
            Offset = 24.5
        };

        player.SyncAudio(source, playTime: 1000);
        var initialSourcePosition = Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(audioEngine.Inputs)).PlaybackPosition;

        // The lazer gameplay clock advances by the same amount as a positive beatmap offset.
        // The player must cancel both changes instead of seeking the original MP3.
        player.BeatmapOffset = 12.3;
        player.SyncAudio(source, playTime: 1012);

        var variableSpeedProvider = Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(audioEngine.Inputs));
        Assert.Equal(initialSourcePosition, variableSpeedProvider.PlaybackPosition);
        Assert.Equal(1f, variableSpeedProvider.TempoCorrection);
    }

    [Fact]
    public void SyncAudio_NormalPlaybackUsesTempoCorrectionThenHardSeek()
    {
        var audioEngine = new RecordingMusicSink();
        using var source = MusicTestData.CreateAudio();
        using var player = new SynchronizedMusicPlayer(
            NullLogger<SynchronizedMusicPlayer>.Instance,
            audioEngine);

        player.SyncAudio(source, playTime: 1000);

        var variableSpeedProvider = Assert.IsType<VariableSpeedSampleProvider>(Assert.Single(audioEngine.Inputs));
        Assert.Equal(1f, variableSpeedProvider.PlaybackRate);
        Assert.Equal(1f, variableSpeedProvider.TempoCorrection);
        Assert.Equal(TimeSpan.FromSeconds(1), variableSpeedProvider.PlaybackPosition);

        player.SyncAudio(source, playTime: 1100);

        Assert.Equal(1.099f, variableSpeedProvider.TempoCorrection, precision: 3);
        Assert.Equal(TimeSpan.FromSeconds(1), variableSpeedProvider.PlaybackPosition);

        player.SyncAudio(source, playTime: 1300);

        Assert.Equal(1f, variableSpeedProvider.TempoCorrection);
        Assert.Equal(TimeSpan.FromMilliseconds(1300), variableSpeedProvider.PlaybackPosition);

        player.ClearAudio();
        Assert.Empty(audioEngine.Inputs);
        Assert.Equal(0, variableSpeedProvider.Read(new float[64], 0, 64));
    }
}
