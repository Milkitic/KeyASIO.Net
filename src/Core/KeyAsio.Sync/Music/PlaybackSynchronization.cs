namespace KeyAsio.Sync.Music;

internal sealed class PlaybackSynchronizationPolicy
{
    public PlaybackSynchronizationPolicy(PlaybackSynchronizationOptions options)
    {
        if (!double.IsFinite(options.DriftToleranceMilliseconds) ||
            options.DriftToleranceMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (!double.IsFinite(options.HardSeekThresholdMilliseconds) ||
            options.HardSeekThresholdMilliseconds <= options.DriftToleranceMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (!float.IsFinite(options.MaximumTempoCorrection) ||
            options.MaximumTempoCorrection is <= 0 or >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (!double.IsFinite(options.CorrectionWindowMilliseconds) ||
            options.CorrectionWindowMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (!double.IsFinite(options.TempoCorrectionStep) ||
            options.TempoCorrectionStep is <= 0 or >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        Options = options;
    }

    public PlaybackSynchronizationOptions Options { get; }

    public PlaybackSynchronizationAdjustment Calculate(
        TimeSpan actualPosition,
        TimeSpan desiredPosition)
    {
        // A positive drift means that the music is behind the game timeline.
        var driftMilliseconds = (desiredPosition - actualPosition).TotalMilliseconds;
        var absoluteDrift = Math.Abs(driftMilliseconds);

        if (absoluteDrift > Options.HardSeekThresholdMilliseconds)
        {
            return new PlaybackSynchronizationAdjustment(
                driftMilliseconds,
                TempoCorrection: 1f,
                RequiresSeek: true);
        }

        if (absoluteDrift <= Options.DriftToleranceMilliseconds)
        {
            return new PlaybackSynchronizationAdjustment(
                driftMilliseconds,
                TempoCorrection: 1f,
                RequiresSeek: false);
        }

        // Correct the excess drift over roughly one second. Quantizing the
        // correction avoids reconfiguring SoundTouch for sub-perceptual noise.
        var correctionMagnitude = Math.Min(
            Options.MaximumTempoCorrection,
            (absoluteDrift - Options.DriftToleranceMilliseconds) /
            Options.CorrectionWindowMilliseconds);
        correctionMagnitude = Math.Min(
            Options.MaximumTempoCorrection,
            Math.Ceiling(correctionMagnitude / Options.TempoCorrectionStep) *
            Options.TempoCorrectionStep);
        var correction = 1.0 + Math.CopySign(correctionMagnitude, driftMilliseconds);

        return new PlaybackSynchronizationAdjustment(
            driftMilliseconds,
            (float)correction,
            RequiresSeek: false);
    }
}

internal readonly record struct PlaybackSynchronizationOptions(
    double DriftToleranceMilliseconds,
    double HardSeekThresholdMilliseconds,
    float MaximumTempoCorrection,
    double CorrectionWindowMilliseconds,
    double TempoCorrectionStep)
{
    public static PlaybackSynchronizationOptions Default { get; } = new(
        DriftToleranceMilliseconds: 1,
        HardSeekThresholdMilliseconds: 250,
        MaximumTempoCorrection: 0.15f,
        CorrectionWindowMilliseconds: 1000,
        TempoCorrectionStep: 0.001);
}

internal readonly record struct PlaybackSynchronizationAdjustment(
    double DriftMilliseconds,
    float TempoCorrection,
    bool RequiresSeek);
