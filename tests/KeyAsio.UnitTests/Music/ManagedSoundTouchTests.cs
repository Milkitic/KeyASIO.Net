using ManagedSoundTouch;

namespace KeyAsio.UnitTests.Music;

public sealed class ManagedSoundTouchTests
{
    private const int SampleRate = 48000;
    private const int Channels = 2;
    private const int SourceFrames = SampleRate;

    [Fact]
    public void SetRate_FasterRateShortensAndRaisesPitch()
    {
        float[] source = GenerateSine(SourceFrames, 440.0);

        float[] output = Process(source, st => st.SetRate(1.5f));

        int outputFrames = output.Length / Channels;
        Assert.InRange(outputFrames, 31000, 33000);
        Assert.InRange(EstimateFrequency(output), 620.0, 700.0);
    }

    [Fact]
    public void SetTempo_FasterTempoShortensWithoutLargePitchShift()
    {
        float[] source = GenerateSine(SourceFrames, 440.0);

        float[] output = Process(source, st => st.SetTempo(1.5f));

        int outputFrames = output.Length / Channels;
        Assert.InRange(outputFrames, 29000, 38000);
        Assert.InRange(EstimateFrequency(output), 360.0, 520.0);
    }

    [Fact]
    public void SetTempo_SlowerTempoLengthensStream()
    {
        float[] source = GenerateSine(SourceFrames, 440.0);

        float[] output = Process(source, st => st.SetTempo(0.75f));

        int outputFrames = output.Length / Channels;
        Assert.InRange(outputFrames, 54000, 74000);
        Assert.InRange(EstimateFrequency(output), 360.0, 520.0);
    }

    [Fact]
    public void Clear_DropsBufferedSamples()
    {
        using var soundTouch = CreateProcessor();
        soundTouch.PutSamples(GenerateSine(4096, 440.0), 4096);

        soundTouch.Clear();

        Assert.True(soundTouch.IsEmpty);
        Assert.Equal(0, soundTouch.NumSamples);
        Assert.Equal(0, soundTouch.NumUnprocessedSamples);
    }

    private static SoundProcessor CreateProcessor()
    {
        var soundTouch = new SoundProcessor();
        soundTouch.SetSampleRate(SampleRate);
        soundTouch.SetChannels(Channels);
        return soundTouch;
    }

    private static float[] Process(float[] source, Action<SoundProcessor> configure)
    {
        using var soundTouch = CreateProcessor();
        configure(soundTouch);

        var output = new List<float>();
        const int chunkFrames = 512;
        float[] chunk = new float[chunkFrames * Channels];

        for (int frameOffset = 0; frameOffset < SourceFrames; frameOffset += chunkFrames)
        {
            int frames = Math.Min(chunkFrames, SourceFrames - frameOffset);
            Array.Copy(source, frameOffset * Channels, chunk, 0, frames * Channels);
            soundTouch.PutSamples(chunk, frames);
            Drain(soundTouch, output);
        }

        soundTouch.Flush();
        Drain(soundTouch, output);

        return output.ToArray();
    }

    private static void Drain(SoundProcessor soundTouch, List<float> output)
    {
        float[] buffer = new float[4096 * Channels];

        while (soundTouch.NumSamples > 0)
        {
            int frames = soundTouch.ReceiveSamples(buffer, 4096);
            for (int i = 0; i < frames * Channels; i++)
            {
                output.Add(buffer[i]);
            }
        }
    }

    private static float[] GenerateSine(int frames, double frequency)
    {
        var samples = new float[frames * Channels];
        for (int frame = 0; frame < frames; frame++)
        {
            float value = (float)Math.Sin((2.0 * Math.PI * frequency * frame) / SampleRate);
            for (int channel = 0; channel < Channels; channel++)
            {
                samples[(frame * Channels) + channel] = value;
            }
        }

        return samples;
    }

    private static double EstimateFrequency(float[] samples)
    {
        int frames = samples.Length / Channels;
        if (frames < 2) return 0;

        int crossings = 0;
        float previous = samples[0];
        for (int frame = 1; frame < frames; frame++)
        {
            float current = samples[frame * Channels];
            if (previous < 0 && current >= 0)
            {
                crossings++;
            }

            previous = current;
        }

        double seconds = frames / (double)SampleRate;
        return crossings / seconds;
    }
}
