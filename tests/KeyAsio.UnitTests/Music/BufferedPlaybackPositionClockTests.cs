using KeyAsio.Core.Audio.SampleProviders;

namespace KeyAsio.UnitTests.Music;

public sealed class BufferedPlaybackPositionClockTests
{
    [Fact]
    public void Position_InterpolatesFramesOnSharedMixerTimeline()
    {
        var timestamp = new ManualTimestamp();
        var clock = CreateClock(timestamp, initialMilliseconds: 1000);

        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 1f);

        AssertPosition(clock, 1000);
        timestamp.Value = 5;
        AssertPosition(clock, 1005);
        timestamp.Value = 15;
        AssertPosition(clock, 1010);
    }

    [Fact]
    public void Position_QueuesBuffersAndStopsAtLastSubmittedFrame()
    {
        var timestamp = new ManualTimestamp();
        var clock = CreateClock(timestamp);

        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 1f);
        timestamp.Value = 10;
        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 1f);

        timestamp.Value = 15;
        AssertPosition(clock, 15);
        timestamp.Value = 25;
        AssertPosition(clock, 20);
        timestamp.Value = 100;
        AssertPosition(clock, 20);
    }

    [Fact]
    public void Position_UsesRateOfEachSubmittedBuffer()
    {
        var timestamp = new ManualTimestamp();
        var clock = CreateClock(timestamp);

        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 1f);
        timestamp.Value = 10;
        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 2f);

        timestamp.Value = 15;
        AssertPosition(clock, 20);
        timestamp.Value = 20;
        AssertPosition(clock, 30);
    }

    [Fact]
    public void Position_DoesNotInventProgressDuringCallbackGap()
    {
        var timestamp = new ManualTimestamp();
        var clock = CreateClock(timestamp);

        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 1f);
        timestamp.Value = 50;
        AssertPosition(clock, 10);

        clock.ReportOutput(outputFrames: 10, effectivePlaybackRate: 1f);
        AssertPosition(clock, 10);
        timestamp.Value = 55;
        AssertPosition(clock, 15);
    }

    [Fact]
    public void Reset_DiscardsQueuedBuffersAndUsesNewAnchor()
    {
        var timestamp = new ManualTimestamp();
        var clock = CreateClock(timestamp);
        clock.ReportOutput(outputFrames: 20, effectivePlaybackRate: 1f);

        timestamp.Value = 15;
        clock.Reset(TimeSpan.FromMilliseconds(500));

        AssertPosition(clock, 500);
        timestamp.Value = 100;
        AssertPosition(clock, 500);
    }

    private static BufferedPlaybackPositionClock CreateClock(
        ManualTimestamp timestamp,
        int initialMilliseconds = 0)
    {
        return new BufferedPlaybackPositionClock(
            sampleRate: 1000,
            TimeSpan.FromMilliseconds(initialMilliseconds),
            () => timestamp.Value,
            timestampFrequency: 1000);
    }

    private static void AssertPosition(BufferedPlaybackPositionClock clock, double milliseconds)
    {
        Assert.Equal(milliseconds, clock.Position.TotalMilliseconds, precision: 3);
    }

    private sealed class ManualTimestamp
    {
        public long Value { get; set; }
    }
}
