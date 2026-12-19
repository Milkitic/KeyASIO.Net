namespace KeyAsio.Core.Audio.SampleProviders;

public readonly record struct VariableSpeedOptions
{
    public bool KeepTune { get; }
    public bool UseAntiAliasing { get; }
    public bool UseQuickSeek { get; }

    public VariableSpeedOptions(bool keepTune, bool useAntiAliasing, bool useQuickSeek = true)
    {
        KeepTune = keepTune;
        UseAntiAliasing = useAntiAliasing;
        UseQuickSeek = useQuickSeek;
    }
}
