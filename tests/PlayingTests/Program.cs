using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Utils;
using KeyAsio.Configuration;
using KeyAsio.Testing;
using KeyAsio.Application.Models;
using KeyAsio.Sync.Sources;
using KeyAsio.Sync;
using KeyAsio.Sync.Models;
using Microsoft.Extensions.DependencyInjection;
using Milki.Extensions.Configuration;

namespace PlayingTests;

static class Program
{
    [STAThread]
    public static async Task Main(string[] args)
    {
        var path = Path.GetFullPath(args.FirstOrDefault() ?? @"D:\GitHub\Osu-Player\OsuPlayer.Wpf\bin\Debug\Songs");
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            Console.WriteLine("Usage: PlayingTests <beatmap.osu or songs directory> [ASIO device]");
            return;
        }

        var deviceName = args.ElementAtOrDefault(1) ?? "ASIO4ALL V2";
        var appSettings = ConfigurationFactory.GetConfiguration<AppSettings>();
        appSettings.Logging.EnableDebugConsole = true;
        appSettings.Sync.EnableMixSync = true;
        appSettings.Audio.MasterVolume = 5;
        using var provider = PlaybackTestServices.Create(appSettings);
        var sharedViewModel = provider.GetRequiredService<ApplicationState>();
        sharedViewModel.AutoMode = true;

        var audioEngine = provider.GetRequiredService<IPlaybackEngine>();
        audioEngine.EffectVolume = appSettings.Audio.MasterVolume / 100f;
        audioEngine.StartDevice(new DeviceDescription()
        {
            DeviceId = deviceName,
            FriendlyName = deviceName,
            WavePlayerType = WavePlayerType.ASIO,
            Latency = 1
        });
        appSettings.Sync.Playback.BalanceFactor = 0.5f;

        var controller = provider.GetRequiredService<SyncController>();
        var context = provider.GetRequiredService<SyncSessionContext>();
        controller.Start();
        context.PlayMods = Mods.None;
        context.OsuStatus = OsuMemoryStatus.SongSelection;
        var files = File.Exists(path)
            ? new[] { path }
            : Directory.EnumerateFiles(path, "*.osu", SearchOption.AllDirectories)
                .DistinctBy(file => Path.GetDirectoryName(file));
        var clock = new VariableStopwatch { Rate = 1f };
        clock.Start();
        foreach (var file in files)
        {
            Console.WriteLine($"{file}  [Enter] Play  [other] Next");
            context.Beatmap = new BeatmapIdentifier(file);
            while (!Console.KeyAvailable)
            {
                context.BaseMemoryTime = (int)clock.ElapsedMilliseconds;
                await Task.Delay(3);
            }

            if (Console.ReadKey(true).Key == ConsoleKey.Enter) break;
            context.Beatmap = default;
        }

        if (context.Beatmap == default) return;
        Console.WriteLine("Playing. Press R to retry or any other key to exit.");
        context.BaseMemoryTime = -1000;
        context.OsuStatus = OsuMemoryStatus.Playing;
        clock.Restart();
        while (true)
        {
            if (Console.KeyAvailable)
            {
                if (Console.ReadKey(true).Key != ConsoleKey.R) break;
                clock.Restart();
            }

            context.BaseMemoryTime = (int)clock.ElapsedMilliseconds - 1000;
            await Task.Delay(3);
        }

        controller.Stop();
    }
}
