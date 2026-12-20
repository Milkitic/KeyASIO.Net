namespace KeyAsio.Sync.Music;

internal static class PlaybackRateCompensation
{
    public const float DefaultPreservePitchCompensationMilliseconds = 15f;

    public static double CalculateMilliseconds(
        float rate,
        bool preservePitch,
        float baseCompensationMilliseconds = DefaultPreservePitchCompensationMilliseconds)
    {
        if (!preservePitch || rate.Equals(1.0f)) return 0;

        var delta = rate - 1.0;
        return delta >= 0
            ? -delta / 0.5 * baseCompensationMilliseconds
            : -delta / 0.25 * baseCompensationMilliseconds;
    }

    public static TimeSpan CalculateSourcePosition(
        double timelinePositionMilliseconds,
        float rate,
        bool preservePitch,
        float baseCompensationMilliseconds = DefaultPreservePitchCompensationMilliseconds)
    {
        var positionCompensation = CalculateMilliseconds(
            rate,
            preservePitch,
            baseCompensationMilliseconds);

        // osu-player reports source position + compensation. KeyASIO receives the
        // target timeline position, so solve that equation for the source position.
        var sourcePosition = timelinePositionMilliseconds - positionCompensation;
        // A negative position is still in the lead-in, before the first audio frame.
        return TimeSpan.FromMilliseconds(sourcePosition);
    }
}
