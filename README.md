<div align="center">

<!--[![Discord](https://img.shields.io/discord/dicord_id?label=Discord&logo=discord&style=flat-square&color=5865F2)](link)
Join our [Discord](YOUR_DISCORD_LINK) for early access and updates.-->
<img src="assets/keyasio_32.svg" width="128" height="128" alt="KeyASIO.Net">

# KeyASIO.Net

**Low-Latency Audio Middleware for osu!**

[![Release](https://img.shields.io/github/v/release/Milkitic/KeyASIO.Net?style=flat-square&color=56b6c2)](https://github.com/Milkitic/KeyASIO.Net/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows-blue?style=flat-square)](https://github.com/Milkitic/KeyASIO.Net)
[![License](https://img.shields.io/github/license/Milkitic/KeyASIO.Net?style=flat-square)](LICENSE)
[![Ask DeepWiki](https://deepwiki.com/badge.svg)](https://deepwiki.com/Milkitic/KeyASIO.Net)

<p align="center">
  <b>Audio latency as low as 0.6ms.</b><br>
  <i>"I was hearing clicks before I even tapped." — player feedback</i>
</p>

</div>

---

## 🚀 Why KeyASIO?

osu!'s built-in audio stack typically sits around 30–40ms of latency. KeyASIO replaces it with an external
**ASIO / WASAPI Exclusive** backend that talks past the Windows mixer, and reconstructs hitsounds in real time
from the game's own memory.

- **⚡ Low latency:** ~0.6ms on high-end hardware (verified by [EmertxE](https://osu.ppy.sh/users/954557)),
  8–15ms on generic setups.
- **🎮 Real game integration:** reads game state via `ReadProcessMemory` (stable) or a named-pipe IPC bridge
  (lazer), so the hitsounds stay synchronized to the live beatmap and judgement state instead of just firing on keypress.
- **🎧 Full hitsound support:** custom hitsounds, storyboard samples, dynamic volume, skin overrides.
- **🎵 Built-in music mixing** plays song previews and keeps the beatmap track in sync through pauses, retries, DT, NC and HT.
- **🎹 Mania-aware:** per-key sound processing matching the native game's behavior.

## 📸 Screenshots

<p align="center">
  <img src="docs/overview.png" width="45%" alt="Overview">
  <img src="docs/realtimeoptions.png" width="45%" alt="Options">
</p>

---

## ⚙️ Configuration Guide

KeyASIO has two main modes. Pick the one that matches your hardware.

### 🚩 Which mode should I choose?

- **I have a dedicated soundcard / audio interface / mixer:** → **Hardware Mix (Recommended)**.
  Lowest latency, needs hardware setup.
- **I'm on a laptop / integrated audio / no mixer:** → **Software Mix (MIX)**.
  Easier setup, requires [VB-CABLE](https://vb-audio.com/Cable/).

<details>
<summary><h3>🔧 Option A: Hardware Mix (SFX) — Recommended</h3></summary>

**For:** users with more than one audio output (e.g. PC Line-out + dedicated soundcard) and a physical mixer.

1. **Prerequisites**
   - Your soundcard's ASIO driver, or [ASIO4ALL](https://www.asio4all.org/).
   - A physical mixer to combine osu! (music) and KeyASIO (hitsounds).
2. **Routing**
   - osu! music → `Device A` (e.g. motherboard Line-out).
   - KeyASIO hitsounds → `Device B` (e.g. external soundcard).
   - Mix A + B → headphones.
3. **In KeyASIO**
   - Select your ASIO device.
   - Enable sync and set the dashboard switch to **SFX**.
4. **In osu!**
   - Set `Effect Volume` to 0.
   - Adjust your audio offset (likely below -40ms) to sync.

</details>

<details>
<summary><h3>💻 Option B: Software Mix (MIX)</h3></summary>

**For:** users with a single soundcard (laptops / desktops without a mixer).

1. **Prerequisites**
   - Install [VB-CABLE](https://vb-audio.com/Cable/).
2. **Routing**
   - Set osu!'s output to `VB-Cable Input`.
   - (Optional) If you stream, capture `VB-Cable Output` in OBS.
3. **In KeyASIO**
   - Select your real output device (headphones/speakers) with **WASAPI Exclusive** on.
   - Enable sync and set the dashboard switch to **MIX**.
   - KeyASIO reads the beatmap's audio file and mixes it with hitsounds. Route osu!'s own output
     away from your headphones to avoid hearing the music twice.

</details>

---

The dashboard stores this choice in `appsettings.yaml`. Existing settings are preserved on upgrade.

| Setting | Effect |
| --- | --- |
| `sync.enableSync` | Follow the game and play hitsounds. |
| `sync.enableMixSync` | Add song previews and synchronized music. The default is `false`. |
| `audio.musicVolume` and `audio.effectVolume` | Adjust the two inputs independently. |
| `sync.playback.balanceMode` | Choose a stereo panning law. |
| `sync.filters` | Control beatmap hitsounds, storyboard samples, slider sounds and combo breaks. |

---

## ❓ FAQ

<details>
<summary><b>Is this safe for my osu! account?</b></summary>
KeyASIO reads game state passively (like tosu, StreamCompanion or Gosumemory), an approach that has been accepted for similar tools. As always, <b>use at your own risk</b>.
</details>

<details>
<summary><b>Why do I hear no sound in Auto mod?</b></summary>
In Exclusive mode osu! can lose control of the audio device and its internal clock desyncs — this is expected when bypassing the Windows Mixer. Select a different audio device in osu!.
</details>

---

## 🛠️ For Developers

### Build

- **.NET 11 SDK** (net11.0, x64). The solution file is `KeyAsio.Net.slnx`.
- Package versions are centralized in `Directory.Packages.props`.
- NAudio 3.4.0 comes from NuGet except for ASIO. `KeyAsio.Asio` compiles the matching
  [upstream release](https://github.com/naudio/NAudio/tree/v3.4.0/src/NAudio.Asio) with local
  stereo conversion and buffer selection. When updating NAudio, move the submodule and `NAudioVersion` together.
  Existing checkouts switching from the old fork can run `git submodule sync -- dependencies/NAudio`.
- `Milki.Extensions.*`, `ManagedSoundTouch` and `OverlayAPI.LazerProtocol` are also built from submodules.
- Debug and normal development builds use the installed .NET runtime. Satori is only
  selected for a self-contained, single-file Windows x64 Release publish.
- 低延迟设置与实测记录见 [`docs/audio-latency.md`](docs/audio-latency.md)。
- SIMD benchmarks live in `benchmarks/SimdBenchmarks/` (BenchmarkDotNet).
  Run `dotnet run -c Release --project benchmarks/SimdBenchmarks -- --filter "*AsioStereoBenchmark*"`
  to compare NAudio and the selected converter at 128 stereo frames per call. The test
  measures the conversion alone. Hardware and driver latency are outside its scope.

```
git submodule update --init --recursive
dotnet build KeyAsio.Net.slnx -c Release
dotnet test tests/KeyAsio.UnitTests -c Release
dotnet test tests/AudioTests -c Release
dotnet run --project src/Apps/KeyAsio -c Release
```

### Windows x64 packages

CI builds two self-contained, trimmed ReadyToRun executables. Choose **win64-stock** for
standard .NET or **win64-satori** for the experimental Satori GC. Both keep the JIT
available for CPU-specific SIMD paths. Updates keep your current runtime.

Each runtime has two downloads on the [Releases page](https://github.com/Milkitic/KeyASIO.Net/releases).

- **`-setup.exe`** installs KeyASIO for the current user, adds a Start menu entry and
  offers a desktop shortcut. Both installers share the same installation and shortcuts.
  Running the other installer switches runtimes in place and keeps your settings.
- **`-portable.zip`** contains only `KeyASIO.exe`. Extract it to a writable directory and run it.

Run these commands sequentially from the repository root with the SDK in `global.json`.
The win-x64 Release publish defaults to Satori. Set `UseSatoriGC=false` for stock .NET.

```powershell
dotnet publish src/Apps/KeyAsio -c Release -r win-x64 -p:UseSatoriGC=true -o src/Apps/KeyAsio/bin/win64-satori
dotnet publish src/Apps/KeyAsio -c Release -r win-x64 -p:UseSatoriGC=false -o src/Apps/KeyAsio/bin/win64-stock
```

Native libraries extract on first launch. The executable
includes the NAudio license, default logging configuration and memory rules. External
`nlog.config` and `osu_memory_rules.json` next to the executable override the defaults.
When the signing key is present, `src/Signer.ps1` signs the finished executable.

CI publishes a separate `KeyAsio.PublishTests` project with the same runtime and trim
settings. It checks the package layout and exercises the referenced application’s GC,
JIT, settings, release metadata, beatmap parser, localization, audio controls and device
enumeration without opening a playback stream. CI checks stereo panning with the host's
native SIMD support and with AVX disabled. On 512-bit hosts the test also switches off
the panning provider's AVX-512 path to exercise its 256-bit loop.
To run the stock check locally, use

```powershell
dotnet publish tests/KeyAsio.PublishTests -c Release -r win-x64 --self-contained true -p:UseSatoriGC=false -o tests/KeyAsio.PublishTests/bin/win64-stock
./tests/KeyAsio.PublishTests/bin/win64-stock/KeyAsio.PublishTests.exe src/Apps/KeyAsio/bin/win64-stock stock
```

### Publishing a version

Pushing a version tag such as `v4.0.0-beta.1` runs the Windows tests and builds both
installers and portable ZIPs from the verified executables. Alpha tags keep the packages
in Actions. Beta and RC tags create GitHub pre-releases. Stable tags create releases.

Write release notes in `docs/Updates/changelog-v<previous>...v<current>.md` using the
[Markdown template](docs/Updates/template.md), or use a single JSON file with the same
base name and the [release notes schema](docs/Updates/changelog.schema.json). When
neither exists, the workflow lists up to 40 recent commits since the previous tag.
The notes appear in the release body alongside a comparison link.

Preview the notes locally with PowerShell 7. To test packaging, first publish both
executables as above and install Inno Setup 7 or 6.3+. The local packaging command
uses those executables as-is and writes to `artifacts/release/<tag>/`.

```powershell
./eng/tag-release.ps1 -Tag v4.0.0-beta.1 -DryRun
./eng/build-release.ps1 -Tag v4.0.0-beta.1
```

After committing the release changes, run `./eng/tag-release.ps1 -Tag <tag> -Push`
to create an annotated tag on HEAD and push only that tag. Pushing the tag directly
with Git triggers the same workflow.

### Solution layout

```
src/
  Apps/KeyAsio/                 Avalonia + Suki GUI, OS integration, DI composition root
  Common/
    KeyAsio.Application/        Skin discovery, localization, runtime settings and RTSS
    KeyAsio.Configuration/      appsettings.yaml, migration, self-documenting YAML comments
    KeyAsio.Common/             Implementation-independent utilities
    KeyAsio.Secrets/            Sentry configuration and official build verification
  Core/
    KeyAsio.Core.Audio/         ASIO/WASAPI/DirectSound engine, mixing, caching, limiters
    KeyAsio.Core.Memory/        Process memory scanning, signature patterns, declarative reader
    KeyAsio.Core.OsuAudio/      Beatmap hitsound analysis, timeline, nightcore beat synthesis
    KeyAsio.Sync/               Game state, hitsound sequencing, song previews and music sync
```

See [the architecture guide](docs/architecture.md) for module boundaries and playback ownership.

### How it works

**Game state acquisition.** Two sources implement `IGameSyncSource` and are selected by priority:

- `StableMemoryGameSyncSource` opens the osu! process with `PROCESS_VM_READ` and resolves pointers
  declaratively from `osu_memory_rules.json` (signatures → pointer chains → typed values). Reads run on
  two cadences, timing, score, combo and hit statistics at ~2ms and general data (mods, beatmap, username) at ~50ms.
  Mode changes and gameplay rewinds trigger a general read immediately. See the
  [stable offline replay and regression guide](docs/stable-memory.md) for the verified mode table,
  simulated memory tests, offline `.osr` + `.osu` import and optional client checks.
  The reader is single-threaded (`LongRunning`) to avoid pool switching; `timeBeginPeriod(1)` raises
  timer resolution and power throttling is disabled on the reader thread.
- `LazerIpcGameSyncSource` talks to lazer over two named pipes (timing + events) using the OverlayAPI
  delta protocol, and resolves beatmap files from lazer's hash-based store.

Both feed `SyncSessionContext`, which mirrors the game state and computes a **predicted, monotonic
PlayTime** anchored on the last memory read and extrapolated by the playback rate (1.5× for DT/Nightcore,
0.75× for HT). Backward motion is classified as a seek (>100ms) or a freeze (<100ms), so the 2ms read
jitter never reaches the audio engine.

**Sync loop.** `SyncController` runs a `LongRunning` 500Hz loop driven by `Stopwatch`. Each tick dispatches
into a `GameStateMachine` (`Playing` / `Browsing` / `Results` / `NotRunning`). `PlayingState` runs
hitsound sync at up to 1000Hz, drives the autoplay/manual playback queues, and handles slider-loop
pause/resume on `IsAudioPaused` edges.

**Hitsound sequencing.** Per-ruleset sequencers (`Standard` / `Taiko` / `Mania` / `Catch`) implement
`IHitsoundSequencer`. `BeatmapHitsoundLoader` parses the `.osu` with `Coosu.Beatmap`, builds a timeline
of `SampleEvent` (one-shot) and `ControlEvent` (loop / volume / balance), and maintains a **13-second
sliding precache window** so sounds are decoded before they're needed. Playback is dispatched through
`SfxPlaybackService` into the effect mixer.

**Audio engine.** `AudioEngine` owns a dedicated STA thread (`AboveNormal` priority) for all device
calls. The mixer graph is:

```
EffectMixer ──┐
              ├─→ RootMixer (QueueMixingSampleProvider) ─→ Volume ─→ Limiter ─→ output device
MusicMixer  ──┘
```

- **Backends:** ASIO (`AsioDevice`), WASAPI (`WasapiPlayer`, exclusive or shared, event-driven), DirectSound.
- **Caching:** audio is decoded once to 16-bit PCM in native memory (`UnmanagedByteMemoryOwner`),
  keyed by a Blake3 hash of the file content, and converted to float on playback via tiered SIMD
  (`SimdAudioConverter`: AVX-512 → AVX2 → `Vector<short>` → scalar).
- **Hot path:** `QueueMixingSampleProvider` mixes with `TensorPrimitives.Add` (SIMD), queues
  add/remove operations, and recycles finished sources into a shared pool. No allocations on the
  audio thread beyond pool rentals.
- **Limiters:** selectable per config — peak, soft (polynomial), hard, or off.

### Music playback

`BrowsingState` selects a preview when the beatmap changes. `PlayingState` synchronizes cached audio
to the game clock and accounts for the beatmap offset. `VariableSpeedSampleProvider` uses
[ManagedSoundTouch](https://github.com/Milkitic/ManagedSoundTouch) to preserve pitch for Double Time
and Half Time. Nightcore changes both speed and pitch. See [music tests](tests/KeyAsio.UnitTests/Music)
for examples of rate compensation and drift correction.

The desktop app handles update checks, downloads and installation directly. The dashboard and setup
wizard use the same mixing setting. Earlier music DLLs can be removed from existing installations.

### Configuration

`appsettings.yaml` (YamlDotNet, camelCase) is self-documenting — `[Description]` attributes are emitted
as YAML comments on save. Legacy configs are auto-migrated, including enum renames
(`MidSide or ProMixFocus → CenterFocus`, `BinauralMix → LinearStereoPan`, `CrossMix → ConstantPower`,
`Polynomial → Soft`, `Master → Peak`). Top-level sections: `General`, `Input`, `Paths`, `Audio`,
`Logging`, `Performance`, `Sync`, `Update`.

Notable knobs: `Sync.Scanning.{General,Timing}ScanInterval`, `Sync.Playback.{NightcoreBeats,
LimiterType, BalanceMode}`, `Sync.Filters.{DisableBeatmapHitsounds, DisableStoryboardSamples,
DisableSliderTicksAndSlides}`, `Performance.EnableAvx512`, `Update.Channel` (Stable/Beta).

## 🚧 Roadmap (v4 Preview)

A complete rewrite (**KeyASIO v4**) is in progress. Per-version changelogs live in
[`docs/Updates/`](docs/Updates).

---

<p align="center">
  Made for the osu! community.
</p>
