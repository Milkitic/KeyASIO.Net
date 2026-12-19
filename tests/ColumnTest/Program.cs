using KeyAsio.Core.OsuAudio.Hitsounds;
using KeyAsio.Core.OsuAudio.Hitsounds.Playback;
using KeyAsio.Configuration;
using KeyAsio.Testing;
using KeyAsio.Sync.AudioProviders;
using KeyAsio.Sync.Services;
using Microsoft.Extensions.DependencyInjection;

var path = Path.GetFullPath(args.FirstOrDefault() ??
    @"E:\Games\osu!\Songs\807527 IOSYS - Miracle Hinacle\IOSYS - Miracle Hinacle (FAMoss) [Lunatic].osu");
if (!File.Exists(path))
{
    Console.WriteLine("Usage: ColumnTest <beatmap.osu>");
    return;
}

using var provider = PlaybackTestServices.Create(new AppSettings());
var playSessionService = provider.GetRequiredService<GameplaySessionManager>();
var hitsoundNodeService = provider.GetRequiredService<BeatmapHitsoundLoader>();
var osuDir = new BeatmapSetContext(Path.GetDirectoryName(path)!);
await osuDir.InitializeAsync(Path.GetFileName(path), ignoreWaveFiles: false);
var osuFile = osuDir.OsuFiles[0];
playSessionService.OsuFile = osuFile;

var hitsoundList = await osuDir.GetHitsoundNodesAsync(osuFile);
var maniaAudioProvider = provider.GetRequiredService<ManiaHitsoundSequencer>();
List<SampleEvent> keyList = new();
List<PlaybackEvent> playbackList = new();

maniaAudioProvider.FillAudioList(hitsoundList, keyList, playbackList);
hitsoundNodeService.KeyList.AddRange(keyList);
maniaAudioProvider.SeekTo(0);
