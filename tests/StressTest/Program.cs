using System.Reflection;
using Coosu.Beatmap;
using Coosu.Beatmap.Sections.GamePlay;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Configuration;
using KeyAsio.Sync;
using KeyAsio.Sync.AudioProviders;
using KeyAsio.Sync.Models;
using KeyAsio.Testing;
using KeyAsio.Sync.Services;
using KeyAsio.Sync.States;
using Microsoft.Extensions.DependencyInjection;
using NAudio.Wave;

namespace StressTest;

public class Program
{
    public static async Task Main(string[] args)
    {
        Console.WriteLine("Setting up Stress Test...");

        using var devices = new NoOpDeviceManager();
        using var provider = PlaybackTestServices.Create(new AppSettings(), devices);
        var audioEngine = provider.GetRequiredService<IPlaybackEngine>();
        audioEngine.StartDevice(null);

        var ctx = provider.GetRequiredService<SyncSessionContext>();
        var gameplaySessionManager = provider.GetRequiredService<GameplaySessionManager>();
        var audioCacheManager = provider.GetRequiredService<AudioCacheManager>();
        var gameplayAudioService = provider.GetRequiredService<GameplayAudioService>();

        var playingState = provider.GetRequiredService<PlayingState>();
        var stdSequencer = provider.GetRequiredService<StandardHitsoundSequencer>();
        var sfxService = provider.GetRequiredService<SfxPlaybackService>();

        Console.WriteLine("Preparing Dummy Data...");

        // Setup OsuFile
        var osuFile = OsuFile.CreateEmpty();
        osuFile.General!.Mode = GameMode.Circle;
        osuFile.Difficulty!.CircleSize = 4;

        var propOsuFile = typeof(GameplaySessionManager).GetProperty("OsuFile",
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic);
        propOsuFile?.SetValue(gameplaySessionManager, osuFile);

        var loader = provider.GetRequiredService<BeatmapHitsoundLoader>();
        var fieldPlaybackList =
            typeof(BeatmapHitsoundLoader).GetField("_playbackList", BindingFlags.NonPublic | BindingFlags.Instance);
        var playbackList = (List<PlaybackEvent>)fieldPlaybackList!.GetValue(loader)!;

        await audioCacheManager.GetOrCreateOrEmptyFromFileAsync("test.wav", audioEngine.EngineWaveFormat);
        await audioCacheManager.GetOrCreateOrEmptyFromFileAsync("effect.wav", audioEngine.EngineWaveFormat);

        // Add 1000 nodes
        for (int i = 0; i < 1000; i++)
        {
            var offset = i * 10; // Every 10ms

            var node = PlaybackEvent.Create(
                Guid.NewGuid(),
                offset,
                volume: 1f,
                balance: 0f,
                filename: "test.wav",
                resourceOwner: ResourceOwner.Beatmap,
                layer: SampleLayer.Primary); // Key sound
            loader.KeyList.Add(node);
            var playbackNode = PlaybackEvent.Create(
                Guid.NewGuid(),
                offset + 5,
                volume: 0.8f,
                balance: 0f,
                filename: "effect.wav",
                resourceOwner: ResourceOwner.Beatmap,
                layer: SampleLayer.Effects);
            playbackList.Add(playbackNode);
        }

        Console.WriteLine($"Added {loader.KeyList.Count} KeyNodes and {playbackList.Count} PlaybackNodes.");

        loader.ResetNodes(gameplaySessionManager.CurrentHitsoundSequencer, 0);

        // Prepare KeyMap for simulation
        var keyMap = new Dictionary<int, List<int>>();
        int keyCount = 4;
        foreach (var node in loader.KeyList)
        {
            var ratio = (node.Balance + 1d) / 2;
            var column = (int)Math.Round(ratio * keyCount - 0.5);
            if (!keyMap.TryGetValue((int)node.Offset, out var list))
            {
                list = new List<int>();
                keyMap[(int)node.Offset] = list;
            }

            list.Add(column);
        }

        // Set Started
        ctx.IsStarted = true;
        ctx.BaseMemoryTime = 0;

        var maxUpdates = args.Length > 0 ? long.Parse(args[0]) : long.MaxValue;
        Console.WriteLine("Starting Stress Test. Press 'Q' to stop...");
        var sw = System.Diagnostics.Stopwatch.StartNew();

        long totalUpdates = 0;
        int songLength = 10000; // 10 seconds loop

        var interactionBuffer = new List<PlaybackInfo>(64);

        await gameplayAudioService.AddHitsoundCacheAsync(loader.KeyList[0], ".", ".", audioEngine.EngineWaveFormat);
        await gameplayAudioService.AddHitsoundCacheAsync(playbackList[0], ".", ".", audioEngine.EngineWaveFormat);

        while (totalUpdates < maxUpdates)
        {
            if (totalUpdates % 1000 == 0 && !Console.IsInputRedirected && Console.KeyAvailable &&
                Console.ReadKey(true).Key == ConsoleKey.Q) break;

            int oldMs = (int)((totalUpdates == 0 ? 0 : totalUpdates - 1) % songLength);
            int newMs = (int)(totalUpdates % songLength);

            ctx.BaseMemoryTime = newMs; // Update context

            playingState.OnTick(ctx, oldMs, newMs, false);

            // Simulate key presses
            // Check if there are keys mapped at this timestamp
            if (keyMap.TryGetValue(newMs, out var columns))
            {
                foreach (var col in columns)
                {
                    interactionBuffer.Clear();
                    stdSequencer.ProcessInteraction(interactionBuffer, col, 4);
                    foreach (var playbackInfo in interactionBuffer)
                    {
                        sfxService.DispatchPlayback(playbackInfo);
                    }
                }
            }

            totalUpdates++;
        }

        sw.Stop();
        Console.WriteLine($"Test Completed in {sw.ElapsedMilliseconds}ms.");
        if (totalUpdates > 0)
        {
            Console.WriteLine($"Total updates: {totalUpdates}");
            Console.WriteLine($"Average time per update: {(double)sw.ElapsedMilliseconds / totalUpdates}ms");
        }
    }
}

internal sealed class NoOpDeviceManager : IAudioDeviceManager
{
    public (IWavePlayer Player, DeviceDescription ActualDescription) CreateDevice(
        DeviceDescription? description = null, SynchronizationContext? context = null) =>
        (new NoOpWavePlayer(), description ?? new DeviceDescription());

    public Task<IReadOnlyList<DeviceDescription>> GetCachedAvailableDevicesAsync() =>
        Task.FromResult<IReadOnlyList<DeviceDescription>>([]);

    public void ClearCache() { }
    public void Dispose() { }
}

public class NoOpWavePlayer : IWavePlayer
{
    public WaveFormat OutputWaveFormat { get; set; } = new WaveFormat(44100, 2);
    public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;
    public float Volume { get; set; } = 1.0f;

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(ISampleProvider sampleProvider)
    {
        // Do nothing
    }

    public void Init(IWaveProvider waveProvider)
    {
        // Do nothing
    }

    public void Play()
    {
        PlaybackState = PlaybackState.Playing;
    }

    public void Stop()
    {
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Pause()
    {
        PlaybackState = PlaybackState.Paused;
    }

    public void Dispose()
    {
        Stop();
    }
}
