# obs-keyasio

A zero-driver, user-mode OBS Studio audio capture plugin for **KeyASIO.Net**.

Instead of routing through VB-Cable or losing capture when KeyASIO uses ASIO / WASAPI Exclusive mode, `obs-keyasio` reads PCM audio directly from KeyASIO's lock-free shared-memory ring buffers (`Local\KeyASIO_AudioTap_v1_*`).

## Features

- Works while KeyASIO is running **ASIO** or **WASAPI Exclusive** mode.
- Zero blocking on KeyASIO's real-time audio thread (single-producer multi-consumer shared memory).
- Selectable channel per source:
  - **Master (Mix)** — post-limiter final mix
  - **Effects (Hitsounds)** — hitsounds only (post-EffectVolume)
  - **Music** — music only (post-MusicVolume), ideal for Twitch VOD track separation
- Compatible with OBS Studio **28–32+** (64-bit Windows).
- Zero external runtime dependencies (static CRT, imports only `KERNEL32.dll`).

## Building

Requires Visual Studio Build Tools with C++ x64 toolchain (no OBS SDK download needed):

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File plugins/obs-keyasio/build.ps1
```

Output: `plugins/obs-keyasio/build/obs-keyasio.dll`

## Installation

### Recommended (One-Click)

In **KeyASIO → Settings → OBS Studio**, click **Install Plugin** and enable **OBS Audio Broadcast**.

### Manual Installation

Copy the files into:

```text
C:\ProgramData\obs-studio\plugins\obs-keyasio\
├── bin\64bit\obs-keyasio.dll
└── data\locale\
    ├── en-US.ini
    ├── zh-CN.ini
    └── ja-JP.ini
```

For portable OBS Studio, copy the `obs-keyasio` folder into `<OBS>\obs-plugins` or follow your portable plugin layout.

Restart OBS Studio, then click **+ → KeyASIO Audio Capture** in your Sources list.
