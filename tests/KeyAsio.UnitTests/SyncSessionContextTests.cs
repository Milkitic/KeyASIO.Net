using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Plugins.Contracts;
using KeyAsio.Plugins.Contracts.Sync;
using KeyAsio.Sync;

namespace KeyAsio.UnitTests;

public sealed class SyncSessionContextTests
{
    [Fact]
    public void BaseMemoryTime_FiltersSub5MsBackwardJitter()
    {
        var context = new SyncSessionContext(new AppSettings())
        {
            OsuStatus = OsuMemoryStatus.Playing,
            BaseMemoryTime = 1000
        };

        context.BaseMemoryTime = 996; // 4ms backward jitter

        Assert.Equal(1000, context.BaseMemoryTime);
    }

    [Theory]
    [InlineData(1000, 1000, false)]
    [InlineData(1000, 1020, false)]
    [InlineData(1000, 990, false)]
    [InlineData(1000, 980, true)]
    [InlineData(40, 0, true)]
    [InlineData(15, -5, true)]
    public void IsRawClockRewind_DetectsGenuineBackwardSeekAndEarlyRetry(int oldTime, int newTime, bool expected)
    {
        Assert.Equal(expected, SyncSessionContext.IsRawClockRewind(oldTime, newTime));
    }

    [Fact]
    public void EarlyRetry_RawClockRewindToZero_IsNotSwallowedByFreezeProtection()
    {
        var context = new SyncSessionContext(new AppSettings())
        {
            ClientType = GameClientType.Stable,
            OsuStatus = OsuMemoryStatus.Playing,
            BaseMemoryTime = 40
        };

        var beforeRetry = context.PlayTime;
        Assert.True(beforeRetry >= 40);

        // Simulate an early retry from 40ms back to 0ms (within the old 50ms/100ms freeze window).
        context.BaseMemoryTime = 0;

        var afterRetry = context.PlayTime;
        Assert.False(context.IsAudioPaused);
        Assert.True(afterRetry < beforeRetry, $"Expected PlayTime to move backward on early retry ({beforeRetry} -> {afterRetry}).");
    }

    [Fact]
    public void LargeBackwardJump_ResetsFreezeAndMovesPlayTimeBackward()
    {
        var context = new SyncSessionContext(new AppSettings())
        {
            ClientType = GameClientType.Stable,
            OsuStatus = OsuMemoryStatus.Playing,
            BaseMemoryTime = 30000
        };

        var beforeRetry = context.PlayTime;
        context.BaseMemoryTime = 0;
        var afterRetry = context.PlayTime;

        Assert.False(context.IsAudioPaused);
        Assert.True(afterRetry < beforeRetry);
    }

    [Fact]
    public void OsuStatusChange_LeavingPlaying_ClearsStatisticsAndHitErrors()
    {
        var context = new SyncSessionContext(new AppSettings())
        {
            OsuStatus = OsuMemoryStatus.Playing,
            Statistics = new SyncStatistics(1, 2, 3, 4, 5, 6),
            HitErrors = new SyncHitErrors(2, [-5, 10])
        };

        context.OsuStatus = OsuMemoryStatus.SongSelection;

        Assert.Equal(SyncStatistics.Empty, context.Statistics);
        Assert.Equal(SyncHitErrors.Empty, context.HitErrors);
        Assert.False(context.IsAudioPaused);
    }
}
