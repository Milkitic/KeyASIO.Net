using KeyAsio.Sync.Music;

namespace KeyAsio.UnitTests.Music;

public sealed class PlaybackSynchronizationTests
{
    private static readonly PlaybackSynchronizationPolicy s_policy = new(
        PlaybackSynchronizationOptions.Default);

    [Theory]
    [InlineData(-1, 1.0)]
    [InlineData(0, 1.0)]
    [InlineData(1, 1.0)]
    [InlineData(1.1, 1.001)]
    [InlineData(10, 1.009)]
    [InlineData(100, 1.099)]
    [InlineData(-10, 0.991)]
    [InlineData(-100, 0.901)]
    [InlineData(200, 1.15)]
    public void Calculate_AdjustsTempoProportionallyWithinSeekThreshold(
        double driftMilliseconds,
        double expectedTempoCorrection)
    {
        var adjustment = s_policy.Calculate(
            actualPosition: TimeSpan.Zero,
            desiredPosition: TimeSpan.FromMilliseconds(driftMilliseconds));

        Assert.False(adjustment.RequiresSeek);
        Assert.Equal(expectedTempoCorrection, adjustment.TempoCorrection, precision: 3);
    }

    [Theory]
    [InlineData(-251)]
    [InlineData(251)]
    [InlineData(1000)]
    public void Calculate_RequestsSeekBeyondHardThreshold(double driftMilliseconds)
    {
        var adjustment = s_policy.Calculate(
            actualPosition: TimeSpan.Zero,
            desiredPosition: TimeSpan.FromMilliseconds(driftMilliseconds));

        Assert.True(adjustment.RequiresSeek);
        Assert.Equal(1f, adjustment.TempoCorrection);
    }
}
