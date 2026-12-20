using KeyAsio.Core.Audio.SampleProviders;
using NAudio.Wave;

namespace KeyAsio.UnitTests.Music;

public sealed class VariableSpeedSampleProviderTests
{
    [Fact]
    public void Read_ReportsOutputFramesAtEffectivePlaybackRate()
    {
        using var audio = MusicTestData.CreateAudio();
        var source = new CachedAudioProvider(audio);
        var clock = new RecordingPlaybackPositionClock();
        using var provider = new VariableSpeedSampleProvider(
            source,
            readDurationMilliseconds: 10,
            new VariableSpeedOptions(keepTune: true, useAntiAliasing: false),
            clock);
        provider.ConfigurePlayback(
            playbackRate: 1.5f,
            tempoCorrection: 1.1f,
            provider.CurrentOptions);
        var buffer = new float[960];

        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));

        Assert.Equal(480, clock.ReportedOutputFrames);
        Assert.Equal(1.65f, clock.ReportedPlaybackRate, precision: 3);
    }

    [Fact]
    public void Seek_ResetsProcessorAndPositionClockToQuantizedSourcePosition()
    {
        using var audio = MusicTestData.CreateAudio();
        var source = new CachedAudioProvider(audio);
        var clock = new RecordingPlaybackPositionClock();
        using var provider = new VariableSpeedSampleProvider(
            source,
            readDurationMilliseconds: 10,
            new VariableSpeedOptions(keepTune: false, useAntiAliasing: false),
            clock);

        provider.Seek(TimeSpan.FromMilliseconds(123.456));

        Assert.Equal(source.PlayTime, clock.ResetPosition);
    }

    private sealed class RecordingPlaybackPositionClock : IPlaybackPositionClock
    {
        public TimeSpan Position { get; private set; }
        public int ReportedOutputFrames { get; private set; }
        public float ReportedPlaybackRate { get; private set; }
        public TimeSpan ResetPosition { get; private set; }

        public void ReportOutput(int outputFrames, float effectivePlaybackRate)
        {
            ReportedOutputFrames = outputFrames;
            ReportedPlaybackRate = effectivePlaybackRate;
        }

        public void Reset(TimeSpan sourcePosition)
        {
            Position = sourcePosition;
            ResetPosition = sourcePosition;
        }
    }
}
