using System.Diagnostics;
using Coosu.Beatmap;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.SampleProviders;
using KeyAsio.Core.Audio.Wave;
using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.Sources;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KeyAsio.Sync.Music;

public sealed class SongPreviewPlayer(ILogger<SongPreviewPlayer> logger, IMusicPlaybackSink mixer) : IDisposable
{
    private readonly Lock _gate = new();
    private int _selection;
    private PreviewTrack? _track;
    private bool _paused;

    // Beatmap parsing and decoder initialization must stay off the sync and audio threads.
    public Task SelectAsync(BeatmapIdentifier beatmap, IBeatmapResourceCatalog? catalog)
    {
        int selection;
        lock (_gate) selection = ++_selection;
        return Task.Run(() => LoadPreview(beatmap, catalog, selection));
    }

    private void LoadPreview(BeatmapIdentifier beatmap, IBeatmapResourceCatalog? catalog, int selection)
    {
        PreviewTrack? next = null;
        try
        {
            var path = beatmap.Filename is { } name && catalog?.TryResolve(name, out var mapped) == true
                ? mapped.Path
                : beatmap.FilenameFull;
            if (File.Exists(path) && mixer.WaveFormat is { } format)
            {
                var file = OsuFile.ReadFromFile(path, section => section.IncludeSection("General"));
                var audioPath = GameplayAudioService.ResolveMusicPath(beatmap.Folder, file.General?.AudioFilename, catalog);
                if (File.Exists(audioPath))
                {
                    lock (_gate)
                    {
                        if (selection != _selection || string.Equals(_track?.Path, audioPath, StringComparison.OrdinalIgnoreCase))
                            return;
                    }

                    next = new PreviewTrack(audioPath, file.General?.PreviewTime ?? -1, format);
                }
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed to load preview for {Beatmap}", beatmap);
        }

        lock (_gate)
        {
            if (selection != _selection)
            {
                next?.Dispose();
                return;
            }

            if (_track != null) _ = FadeOutAsync(_track, 200);
            _track = next;
            if (next != null && !_paused) mixer.AddInput(next);
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_paused == paused) return;
            _paused = paused;
            if (_track == null) return;
            if (paused) mixer.RemoveInput(_track);
            else mixer.AddInput(_track);
        }
    }

    public Task StopAsync(int fadeMilliseconds = 0, bool lowPass = false)
    {
        lock (_gate)
        {
            ++_selection;
            _paused = false;
            var track = _track;
            _track = null;
            return track == null ? Task.CompletedTask : FadeOutAsync(track, fadeMilliseconds, lowPass);
        }
    }

    private async Task FadeOutAsync(PreviewTrack track, int milliseconds, bool lowPass = false)
    {
        try
        {
            track.BeginFadeOut(milliseconds);
            if (lowPass)
            {
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 200)
                {
                    track.SetFrequency(16000 - (int)timer.ElapsedMilliseconds * 75);
                    await Task.Delay(10).ConfigureAwait(false);
                }

                track.SetFrequency(1000);
            }
            await Task.Delay(milliseconds).ConfigureAwait(false);
            mixer.RemoveInput(track);
        }
        finally
        {
            track.Dispose();
        }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private sealed class PreviewTrack : ISampleProvider, IDisposable
    {
        private readonly AudioFileReader _file;
        private readonly PreviewLoop _loop;
        private readonly LowPassSampleProvider _filter;
        private readonly ContinuousFadeInOutSampleProvider _fade;
        private readonly Lock _readLock = new();
        private bool _disposed;

        public string Path { get; }
        public WaveFormat WaveFormat => _fade.WaveFormat;

        public PreviewTrack(string path, int previewTime, WaveFormat outputFormat)
        {
            Path = path;
            _file = new AudioFileReader(path);
            try
            {
                var start = previewTime < 0 || previewTime >= _file.TotalTime.TotalMilliseconds
                    ? _file.TotalTime * 0.4
                    : TimeSpan.FromMilliseconds(previewTime);
                _file.CurrentTime = start;
                _loop = new PreviewLoop(_file, start);
                ISampleProvider source = _loop;
                if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
                if (source.WaveFormat.SampleRate != outputFormat.SampleRate)
                    source = new WdlResamplingSampleProvider(source, outputFormat.SampleRate);

                _filter = new LowPassSampleProvider(source, 16000);
                _fade = new ContinuousFadeInOutSampleProvider(_filter, initiallySilent: true);
                _fade.BeginFadeIn(1000);
            }
            catch
            {
                _file.Dispose();
                throw;
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            lock (_readLock)
            {
                // Removals may still be queued on the audio thread after the reader closes.
                if (_disposed) return 0;
                return _fade.Read(buffer, offset, count);
            }
        }

        public void BeginFadeOut(int milliseconds)
        {
            lock (_readLock)
            {
                _loop.EnableLooping = false;
                _fade.BeginFadeOut(milliseconds);
            }
        }

        public void SetFrequency(int frequency) => _filter.SetFrequency(frequency);

        public void Dispose()
        {
            lock (_readLock)
            {
                _disposed = true;
                _file.Dispose();
            }
        }
    }

    // Loop before resampling so the resampler and mixer see one continuous stream.
    private sealed class PreviewLoop(AudioFileReader file, TimeSpan start) : ISampleProvider
    {
        public WaveFormat WaveFormat => file.WaveFormat;
        public bool EnableLooping { get; set; } = true;

        public int Read(float[] buffer, int offset, int count)
        {
            int total = file.Read(buffer, offset, count);
            while (EnableLooping && total < count)
            {
                file.CurrentTime = start;
                int read = file.Read(buffer, offset + total, count - total);
                if (read == 0) break;
                total += read;
            }

            return total;
        }
    }
}
