using System.Diagnostics;

namespace KeyAsio.Core.Audio.SampleProviders;

internal interface IPlaybackPositionClock
{
    TimeSpan Position { get; }
    void ReportOutput(int outputFrames, float effectivePlaybackRate);
    void Reset(TimeSpan sourcePosition);
}

/// <summary>
/// Tracks the source position submitted to the shared mixer timeline.
/// Output frames are authoritative; monotonic time only interpolates inside
/// submitted buffers and never advances beyond them.
/// </summary>
internal sealed class BufferedPlaybackPositionClock : IPlaybackPositionClock
{
    private const int SegmentCapacity = 256;

    private readonly Lock _gate = new();
    private readonly PlaybackSegment[] _segments = new PlaybackSegment[SegmentCapacity];
    private readonly Func<long> _getTimestamp;
    private readonly long _timestampFrequency;
    private readonly int _sampleRate;

    private int _head;
    private int _count;
    private double _committedSourceTicks;
    private double _submittedSourceTicks;
    private long _lastScheduledEndTimestamp;

    public BufferedPlaybackPositionClock(
        int sampleRate,
        TimeSpan initialPosition)
        : this(
            sampleRate,
            initialPosition,
            Stopwatch.GetTimestamp,
            Stopwatch.Frequency)
    {
    }

    internal BufferedPlaybackPositionClock(
        int sampleRate,
        TimeSpan initialPosition,
        Func<long> getTimestamp,
        long timestampFrequency)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentNullException.ThrowIfNull(getTimestamp);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timestampFrequency);

        _sampleRate = sampleRate;
        _getTimestamp = getTimestamp;
        _timestampFrequency = timestampFrequency;
        Reset(initialPosition);
    }

    public TimeSpan Position
    {
        get
        {
            var now = _getTimestamp();
            lock (_gate)
            {
                AdvanceCompletedSegmentsNoLock(now);
                if (_count == 0)
                {
                    return SourceTicksToTimeSpan(_committedSourceTicks);
                }

                var segment = _segments[_head];
                if (now <= segment.StartTimestamp)
                {
                    return SourceTicksToTimeSpan(_committedSourceTicks);
                }

                var timestampRange = segment.EndTimestamp - segment.StartTimestamp;
                var progress = timestampRange <= 0
                    ? 1.0
                    : Math.Min(1.0, (now - segment.StartTimestamp) / (double)timestampRange);
                var sourceTicks = segment.SourceStartTicks +
                                  (segment.SourceEndTicks - segment.SourceStartTicks) * progress;
                return SourceTicksToTimeSpan(Math.Max(_committedSourceTicks, sourceTicks));
            }
        }
    }

    public void ReportOutput(int outputFrames, float effectivePlaybackRate)
    {
        if (outputFrames <= 0) return;
        ValidateRate(effectivePlaybackRate);

        var now = _getTimestamp();
        var outputDurationTimestampTicks = Math.Max(
            1,
            (long)Math.Round(outputFrames * (double)_timestampFrequency / _sampleRate));
        var sourceDurationTicks = outputFrames *
                                  (double)TimeSpan.TicksPerSecond /
                                  _sampleRate *
                                  effectivePlaybackRate;

        lock (_gate)
        {
            AdvanceCompletedSegmentsNoLock(now);

            var startTimestamp = Math.Max(now, _lastScheduledEndTimestamp);
            var segment = new PlaybackSegment(
                startTimestamp,
                startTimestamp + outputDurationTimestampTicks,
                _submittedSourceTicks,
                _submittedSourceTicks + sourceDurationTicks,
                effectivePlaybackRate);

            _submittedSourceTicks = segment.SourceEndTicks;
            _lastScheduledEndTimestamp = segment.EndTimestamp;
            EnqueueOrMergeNoLock(segment);
        }
    }

    public void Reset(TimeSpan sourcePosition)
    {
        var sourceTicks = Math.Max(0, sourcePosition.Ticks);
        lock (_gate)
        {
            _head = 0;
            _count = 0;
            _committedSourceTicks = sourceTicks;
            _submittedSourceTicks = sourceTicks;
            _lastScheduledEndTimestamp = 0;
        }
    }

    private void EnqueueOrMergeNoLock(PlaybackSegment segment)
    {
        if (_count > 0)
        {
            var tail = (_head + _count - 1) % SegmentCapacity;
            var previous = _segments[tail];
            if (previous.EndTimestamp == segment.StartTimestamp &&
                previous.EffectivePlaybackRate.Equals(segment.EffectivePlaybackRate))
            {
                _segments[tail] = previous with
                {
                    EndTimestamp = segment.EndTimestamp,
                    SourceEndTicks = segment.SourceEndTicks
                };
                return;
            }

            if (_count == SegmentCapacity)
            {
                // Never allocate or fail on the audio thread. This emergency
                // path preserves both endpoints and interpolates their average.
                _segments[tail] = previous with
                {
                    EndTimestamp = segment.EndTimestamp,
                    SourceEndTicks = segment.SourceEndTicks,
                    EffectivePlaybackRate = float.NaN
                };
                return;
            }
        }

        var writeIndex = (_head + _count) % SegmentCapacity;
        _segments[writeIndex] = segment;
        _count++;
    }

    private void AdvanceCompletedSegmentsNoLock(long now)
    {
        while (_count > 0)
        {
            var segment = _segments[_head];
            if (now < segment.EndTimestamp) break;

            _committedSourceTicks = segment.SourceEndTicks;
            _head = (_head + 1) % SegmentCapacity;
            _count--;
        }
    }

    private static TimeSpan SourceTicksToTimeSpan(double ticks) =>
        TimeSpan.FromTicks((long)Math.Round(Math.Max(0, ticks)));

    private static void ValidateRate(float rate)
    {
        if (!float.IsFinite(rate) || rate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "Playback rate must be finite and positive.");
        }
    }

    private readonly record struct PlaybackSegment(
        long StartTimestamp,
        long EndTimestamp,
        double SourceStartTicks,
        double SourceEndTicks,
        float EffectivePlaybackRate);
}
