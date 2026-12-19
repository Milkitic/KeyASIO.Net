using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Sync.Music;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;

namespace KeyAsio.UnitTests.Music;

public sealed class SongPreviewPlayerTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("KeyAsioPreview_");
    private readonly RecordingMusicSink _mixer = new();

    [Fact]
    public async Task SwitchingPreview_PreventsQueuedOldInputFromReadingDisposedFile()
    {
        var first = MusicTestData.CreateBeatmap(_folder, "first");
        var second = MusicTestData.CreateBeatmap(_folder, "second");
        using var player = new SongPreviewPlayer(NullLogger<SongPreviewPlayer>.Instance, _mixer);
        await player.SelectAsync(new BeatmapIdentifier(first.Beatmap), null);
        var oldInput = Assert.Single(_mixer.Inputs);
        await player.StopAsync();
        await player.SelectAsync(new BeatmapIdentifier(second.Beatmap), null);

        var buffer = new float[512];
        Assert.Equal(0, oldInput.Read(buffer, 0, buffer.Length));
        var input = Assert.Single(_mixer.Inputs);
        Assert.True(input.Read(buffer, 0, buffer.Length) > 0);
        Assert.Contains(buffer, sample => sample != 0);
    }

    [Fact]
    public async Task LazerPreview_ResolvesMappedFilesAndResumesWithoutDuplicatingInputs()
    {
        var files = MusicTestData.CreateBeatmap(_folder, "lazer", "song.wav");
        var catalog = new BeatmapResourceCatalog([
            new BeatmapResource("diff.osu", files.Beatmap),
            new BeatmapResource("song.wav", files.Audio)
        ]);
        using var player = new SongPreviewPlayer(NullLogger<SongPreviewPlayer>.Instance, _mixer);
        var id = new BeatmapIdentifier(null, "diff.osu");
        await player.SelectAsync(id, catalog);
        var input = Assert.Single(_mixer.Inputs);
        player.SetPaused(true);
        Assert.Empty(_mixer.Inputs);
        player.SetPaused(false);
        player.SetPaused(false);
        await player.SelectAsync(id, catalog);
        Assert.Same(input, Assert.Single(_mixer.Inputs));
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
