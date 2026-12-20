using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using NAudio.Wave;

namespace KeyAsio.UnitTests.Music;

internal static class MusicTestData
{
    public const int SampleRate = 48000;

    public static (string Beatmap, string Audio) CreateBeatmap(DirectoryInfo folder, string name,
        string? audioName = null, int previewTime = 0, int sampleRate = 44100)
    {
        var beatmap = Path.Combine(folder.FullName, name + ".osu");
        var audio = Path.Combine(folder.FullName, name + ".wav");
        using (var writer = new WaveFileWriter(audio, new WaveFormat(sampleRate, 16, 1)))
        {
            var samples = new short[sampleRate];
            // Silence before the preview makes rewinding to the file start detectable.
            int firstSample = previewTime is > 0 and < 1000 ? previewTime * sampleRate / 1000 : 0;
            samples.AsSpan(firstSample).Fill(4096);
            writer.WriteSamples(samples, 0, samples.Length);
        }

        File.WriteAllText(beatmap, $"""
            osu file format v14

            [General]
            AudioFilename: {audioName ?? Path.GetFileName(audio)}
            PreviewTime: {previewTime}
            Mode: 0

            [Metadata]
            Title:Test
            Artist:Test
            Version:Normal
            Creator:KeyASIO

            [Difficulty]
            CircleSize:4
            OverallDifficulty:6
            SliderMultiplier:1.4
            SliderTickRate:1

            [TimingPoints]
            0,500,4,1,1,80,1,0

            [HitObjects]
            256,192,900,1,0,0:0:0:0:
            """);
        return (beatmap, audio);
    }

    public static CachedAudio CreateAudio()
    {
        var format = new WaveFormat(SampleRate, 16, 2);
        var length = format.AverageBytesPerSecond * 2;
        var owner = UnmanagedByteMemoryOwner.Allocate(length);
        owner.Memory.Span.Fill(0x40);
        return new CachedAudio("music", owner, length, format);
    }
}

internal sealed class RecordingMusicSink : IMusicPlaybackSink
{
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(MusicTestData.SampleRate, 2);
    public List<ISampleProvider> Inputs { get; } = [];
    public void AddInput(ISampleProvider input) => Inputs.Add(input);
    public void RemoveInput(ISampleProvider input) => Inputs.Remove(input);
}
