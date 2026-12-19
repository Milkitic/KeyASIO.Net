using KeyAsio.Sync.Music;

namespace KeyAsio.UnitTests.Music;

public sealed class PlaybackRateCompensationTests
{
    [Theory]
    [InlineData(1.5, true, 5, -5)]
    [InlineData(0.75, true, 5, 5)]
    [InlineData(1.25, true, 5, -2.5)]
    [InlineData(0.875, true, 5, 2.5)]
    [InlineData(1.5, true, 10, -10)]
    [InlineData(0.75, true, 10, 10)]
    [InlineData(1.5, true, 0, 0)]
    [InlineData(0.75, true, 0, 0)]
    [InlineData(1.5, false, 5, 0)]
    [InlineData(0.75, false, 5, 0)]
    public void CalculateMilliseconds_MatchesOsuPlayerFormula(
        double rate,
        bool preservePitch,
        float baseCompensationMilliseconds,
        double expectedMilliseconds)
    {
        var actual = PlaybackRateCompensation.CalculateMilliseconds(
            (float)rate,
            preservePitch,
            baseCompensationMilliseconds);

        Assert.InRange(actual, expectedMilliseconds - 0.001, expectedMilliseconds + 0.001);
    }

    [Theory]
    [InlineData(1.5, true, 1015)]
    [InlineData(0.75, true, 985)]
    [InlineData(1.5, false, 1000)]
    public void CalculateSourcePosition_InvertsCompensatedTimelinePosition(
        double rate,
        bool preservePitch,
        double expectedSourcePositionMilliseconds)
    {
        var actual = PlaybackRateCompensation.CalculateSourcePosition(
            1000,
            (float)rate,
            preservePitch);

        Assert.InRange(
            actual.TotalMilliseconds,
            expectedSourcePositionMilliseconds - 0.001,
            expectedSourcePositionMilliseconds + 0.001);
    }
}
