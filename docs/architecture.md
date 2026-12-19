# Architecture

The desktop executable composes the audio, sync, application and GUI modules. The console playback
tests reuse the first three modules with an inline dispatcher. Lower layers take their dependencies
through constructors.

## Project boundaries

- `KeyAsio.Common` contains implementation-independent utilities and collections.
- `KeyAsio.Configuration` owns persisted settings and their serialization.
- `KeyAsio.Core.*` owns audio, memory and beatmap-audio primitives.
- `KeyAsio.Sync` owns game-state acquisition and synchronized playback orchestration.
- `KeyAsio.Application` owns runtime settings, localization, RTSS and skin discovery.
- `KeyAsio` owns Avalonia/Suki presentation, OS integration and dependency injection composition.

The sync and application projects are independent of Avalonia and SukiUI. The desktop project owns the
release dialog and installer. `KeyAsio.Secrets` retains the Sentry configuration and official-build
indicator, including its separate release obfuscation step.

## Playback

`GameSyncSourceCoordinator` writes stable or lazer snapshots to `SyncSessionContext`. `SyncController`
sends game transitions, combo changes and 500 Hz ticks to one `GameStateMachine`. The state instances
share the playback engine and gameplay session.

- `BrowsingState` watches the selected beatmap and resource catalog. `SongPreviewPlayer` loads previews
  off the sync thread, ignores superseded loads and fades out the previous track.
- `PlayingState` drives the hitsound sequencers and the optional music track. `GameplayAudioService`
  resolves local and mapped files and owns the cache. The player creates a private playback cursor
  over the cached PCM data. Turning mixing off leaves hitsounds running.
- `SynchronizedMusicPlayer` converts game time to source time, accounting for legacy maps, per-map
  offsets and pitch compensation. `BufferedPlaybackPositionClock` tracks audio delivered to the device.
  The default policy ignores drift up to 1 ms, adjusts tempo for larger errors and seeks beyond 250 ms.
- `ResultsState` returns playback to normal speed. Leaving results or disconnecting releases the
  track. Pauses and retries also release the active music input before resynchronizing.

The existing `IMusicPlaybackSink` connects the players to the music mixer. Audio filters, fades and
the ManagedSoundTouch sample provider live in `KeyAsio.Core.Audio`. The sync project owns the
game-specific timing and mode selection.

## Audio device transactions

All application-level device changes go through `IAudioDeviceOperationCoordinator`. A transition is serialized,
stops the current device, starts the requested device, and only then commits settings. A failed start or persistence
operation restores both the previous runtime device and the previous persisted configuration. Cache invalidation is a
post-transition concern and cannot corrupt the transaction.
