[Forum page](https://osu.ppy.sh/community/forums/topics/1602658)

## Release notes

### Summary
**KeyASIO v4 enters its first Beta!** Everything that previously needed external plugins or virtual audio cables is now built straight in. **Music mixing and song previews** are native for both osu!stable and osu!lazer, so single-device users can switch between **SFX** and **MIX** in one click. Streamers get a **zero-driver native OBS Studio plugin (`obs-keyasio`)** that captures Master, Effects, and Music directly from lock-free shared memory — even in **ASIO** or **WASAPI Exclusive** mode, with zero added audio latency. Under the hood, the audio engine moves to **NAudio 3.4.0** low-latency paths (`IAudioClient3`, RAW mode, MMCSS `Pro Audio`, AVX2 ASIO conversion, and preallocated real-time mixer buffers), osu!stable timing sync is far tighter, and releases now ship as **Windows x64 installers and single-file portable packages** in both standard **.NET 11** and experimental **Satori GC** builds with built-in updating.

### Features
- **Zero-Driver OBS Studio Audio Capture (`obs-keyasio`)**: Native 64-bit Windows plugin for OBS Studio 28–32+ that reads audio straight from KeyASIO's lock-free shared-memory ring buffers — no VB-Cable required, works under **ASIO** and **WASAPI Exclusive**, and never blocks the real-time audio thread. Supports independent **Master**, **Effects** (hitsounds), and **Music** channels (great for Twitch VOD track separation), with one-click install/update/uninstall under **Settings → OBS Studio**.
- **Built-In Music Mixing & Song Previews**: Native song-select previews and gameplay music sync for both osu!stable and osu!lazer. Music stays locked to the game clock across pauses, retries, offsets, DT/HT (pitch-preserved), and Nightcore (speed + pitch), with smooth drift compensation and automatic seek recovery. Switch directly between **SFX** and **MIX** from the dashboard or setup wizard without any external plugin.
- **Windows x64 Installers & Dual-Runtime Single-File Builds**: Releases now ship as both per-user installers (`setup.exe`) and single-file ReadyToRun portable archives (`portable.zip`), with two runtime flavors: **stock** (standard .NET 11) and **satori** (experimental low-pause Satori GC). Running the other installer switches runtimes in place while keeping your settings.
- **Built-In In-App Updater**: Download and install updates directly inside KeyASIO with progress display, cancel/skip options, and automatic detection of installed vs. portable copies (launching the installer or atomically swapping the single executable with rollback on failure).

### Enhancements
- **Low-Latency Status Badges & Live Sample Rate Readout**: The dashboard now shows compact badges for the active audio backend, `IAudioClient3` low-latency status, and WASAPI RAW mode / fallback state. Audio settings group Exclusive and RAW toggles with buffer controls and show the actual negotiated sample rate when low-latency mode overrides manual selection.
- **Automatic Cache Refresh on Skin Changes**: Changing or refreshing skins automatically rebuilds cached skin hitsounds without restarting.
- **Balance Mode Renamed**: `ProMixFocus` has been renamed to `CenterFocus` (existing configs migrate automatically).
- **Keyboard Navigation, Scroll-Wheel Sliders & Responsive UI**: Added full keyboard focus/activation for wizard and preset cards, mouse-wheel adjustment on sliders, screen-reader labels, ellipsis tooltips for long audio device names, and cleaner narrow-window wrapping.
- **Unified Sync Engine (Legacy Plugins Removed)**: Hitsounds, music, and updates now live natively in KeyASIO; legacy third-party plugin DLLs are no longer loaded.

### Performance
- **NAudio 3.4.0 Low-Latency WASAPI & ASIO Paths**: WASAPI playback now uses event-driven `IAudioClient3` minimum shared-mode engine periods, MMCSS `Pro Audio` thread scheduling, `GameMedia` audio category, and `IAudioClient2` RAW stream bypass (with automatic fallback when unsupported). ASIO minimum-latency mode directly requests the driver's smallest legal frame buffer.
- **AVX2 Stereo ASIO Conversion**: Vectorized stereo 32-bit float conversion for `Float32`, `Int32`, and `Int16` ASIO drivers to cut per-callback CPU overhead.
- **Preallocated Real-Time Mixer Buffers**: Mixer scratch buffers are reused per block and preallocated before playback (and resized on ASIO buffer changes) to minimize real-time callback allocations and micro-stutters.
- **Zero Music-Cache Overhead in SFX Mode**: Full-track music decoding and caching are skipped completely when `MIX` is off.

### Fixes
- **Sample-Rate-Aware Audio Cache & Device-Switch Stability**: Cached PCM audio is now keyed by target sample rate so switching sample rates never plays mismatched audio; fixed device-switch races, ASIO minimum-buffer selection after sample-rate changes or driver resets, WASAPI RAW fallback detection, and blank device names.
- **Frame-Accurate Seeking & Music Sync Edge Cases**: Fixed an occasional 1-frame offset when seeking cached audio, duplicate hitsounds on rapid beatmap switches, beatmap music starting early during pre-start / retry silence, and song previews stopping at track end instead of looping.
- **Tighter osu!stable Sync**: Switched memory reading to atomic per-frame snapshots and moved score/combo reads to the 2 ms fast polling loop so combo-break sounds align cleanly. Fixed residual song-preview timestamps triggering false hitsounds/retries on gameplay start, same-state map switches, and stale pointers after reconnecting.
- **Clean Exit & Visual Polish**: Fixed closing via the debug console hiding to the tray instead of exiting, custom animated visuals ignoring opacity during fade transitions, and layout glitches on narrow windows.

### Miscellaneous
- Upgraded the runtime and UI stack to **.NET 11** and **Avalonia 12.2.2**.
- Switched code licensing to **GPL-3.0** (with **CC BY-NC-ND 4.0** for visual assets) and refreshed documentation and audio latency guides.

**Full Changelog**: https://github.com/Milkitic/KeyASIO.Net/compare/v4.0.0-alpha.14...v4.0.0-beta.1
