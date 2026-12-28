using System.ComponentModel;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;
using KeyAsio.Configuration.Models;
using Milki.Extensions.Configuration;
using Milki.Extensions.MouseKeyHook;

namespace KeyAsio.Configuration;

public class AppSettings : IConfigurationBase
{
    public AppSettingsGeneral General { get => field ??= new(); init; }
    public AppSettingsInput Input { get => field ??= new(); init; }
    public AppSettingsPaths Paths { get => field ??= new(); init; }
    public AppSettingsAudio Audio { get => field ??= new(); init; }
    public AppSettingsLogging Logging { get => field ??= new(); init; }
    public AppSettingsPerformance Performance { get => field ??= new(); init; }
    public AppSettingsSync Sync { get => field ??= new(); init; }
    public AppSettingsUpdate Update { get => field ??= new(); init; }
}

public partial class AppSettingsGeneral : INotifyPropertyChanged
{
    [Description("Allow multiple instances of the application to run simultaneously.")]
    public bool AllowMultipleInstance { get; set; }

    [Description("Application language.")]
    public string? Language { get; set; }

    [Description("Application theme.")]
    public AppTheme Theme { get; set; } = AppTheme.System;

    public bool IsFirstRun { get; set; } = true;
}

public partial class AppSettingsInput : INotifyPropertyChanged
{
    [Description("Use raw input for capturing keys; otherwise uses low‑level keyboard hook. " +
                 "Switch only if you encounter issues.")]
    public bool UseRawInput { get; set; } = true;

    [Description("Trigger keys for standard mode. Refer to https://docs.microsoft.com/en-us/dotnet/api/System.Windows.Forms.Keys.")]
    public List<HookKeys> OsuKeys { get; set; } = [HookKeys.Z, HookKeys.X];

    [Description("Trigger keys for taiko mode.")]
    public List<HookKeys> TaikoKeys { get; set; } = [HookKeys.Z, HookKeys.X, HookKeys.C, HookKeys.V];

    [Description("Trigger keys for catch mode.")]
    public List<HookKeys> CatchKeys { get; set; } = [HookKeys.Shift, HookKeys.Left, HookKeys.Right];

    [Description("Trigger keys for mania mode (4k-10k). Key is key count, Value is list of keys.")]
    public Dictionary<int, List<HookKeys>> ManiaKeys { get; set; } = new()
    {
        [4] = [HookKeys.D, HookKeys.F, HookKeys.J, HookKeys.K],
        [5] = [HookKeys.D, HookKeys.F, HookKeys.Space, HookKeys.J, HookKeys.K],
        [6] = [HookKeys.S, HookKeys.D, HookKeys.F, HookKeys.J, HookKeys.K, HookKeys.L],
        [7] = [HookKeys.S, HookKeys.D, HookKeys.F, HookKeys.Space, HookKeys.J, HookKeys.K, HookKeys.L],
        [8] = [HookKeys.A, HookKeys.S, HookKeys.D, HookKeys.F, HookKeys.J, HookKeys.K, HookKeys.L, HookKeys.OemSemicolon],
        [9] = [HookKeys.A, HookKeys.S, HookKeys.D, HookKeys.F, HookKeys.Space, HookKeys.J, HookKeys.K, HookKeys.L, HookKeys.OemSemicolon],
        [10] = [HookKeys.Q, HookKeys.W, HookKeys.E, HookKeys.R, HookKeys.V, HookKeys.N, HookKeys.U, HookKeys.I, HookKeys.O, HookKeys.P]
    };
}

public partial class AppSettingsPaths : INotifyPropertyChanged
{
    [Description("osu! folder. Usually auto-detected.")]
    public string? OsuFolderPath { get; set; } = "";

    [Description("Skin used when syncing with osu! stable.")]
    public string? SelectedSkinNameStable { get; set; }

    [Description("Skin used when syncing with osu! lazer.")]
    public string? SelectedSkinNameLazer { get; set; }

    [Description("Allow automatic loading of skins from osu! folder.")]
    public bool AllowAutoLoadSkins { get; set; }

    [Description("Last synced game client type (Stable or Lazer).")]
    public GameClientType ClientType { get; set; } = GameClientType.Stable;
}

public partial class AppSettingsAudio : INotifyPropertyChanged
{
    [Description("Output sample rate (adjustable in GUI).")]
    public int SampleRate { get; set; } = 48000;

    [Description("Playback device configuration (configure in GUI).")]
    public DeviceDescription? PlaybackDevice { get; set; }

    [Description("Master volume. Range: 0–150. " +
                 "For values above 100, consider disabling the Limiter to avoid aggressive compression.")]
    public int MasterVolume { get; set; } = 50;

    [Description("Music track volume.")]
    public int MusicVolume { get; set; } = 100;

    [Description("Effect track volume.")]
    public int EffectVolume { get; set; } = 100;

    [Description("Extend the maximum volume limit to 150%.")]
    public bool EnableExtendedVolume { get; set; }

    [Description("Broadcast mixed and separated audio streams to the OBS Studio plugin via shared memory.")]
    public bool EnableObsBroadcast { get; set; }
}

public partial class AppSettingsLogging : INotifyPropertyChanged
{
    [Description("Enable console window for logs.")]
    public bool EnableDebugConsole { get; set; }

    [Description("Send diagnostic logs and error reports to the developer.")]
    public bool? EnableErrorReporting { get; set; }

    public string? PlayerBase64 { get; set; }
}

public partial class AppSettingsPerformance : INotifyPropertyChanged
{
    [Description("Accelerates processing using AVX-512. " +
                 "Disable on older Intel CPUs (pre-11th Gen) to avoid clock speed throttling.")]
    public bool EnableAvx512 { get; set; } = true;
}

public partial class AppSettingsSync : INotifyPropertyChanged
{
    [Description("Enable memory scanning and correct hitsound playback.")]
    public bool EnableSync { get; set; } = true;

    [Description("Mix beatmap music and song previews with hitsounds.")]
    public bool EnableMixSync { get; set; }

    [Description("Enable RTSS on-screen display monitoring for SyncSessionContext data.")]
    public bool EnableRtssMonitoring { get; set; }

    public AppSettingsSyncScanning Scanning { get => field ??= new(); init; }
    public AppSettingsSyncPlayback Playback { get => field ??= new(); init; }
    public AppSettingsSyncFilters Filters { get => field ??= new(); init; }
}

public partial class AppSettingsSyncScanning : INotifyPropertyChanged
{
    [Description("Lower values update generic fields more promptly. " +
                 "Intended for delay-insensitive fields; increase to reduce CPU usage.")]
    public int GeneralScanInterval { get; set; } = 50;

    [Description("Lower values update timing fields more promptly. " +
                 "Intended for delay‑sensitive fields; keep as low as possible. " +
                 "Increase if audio cutting occurs.")]
    public int TimingScanInterval { get; set; } = 2;
}

public partial class AppSettingsSyncPlayback : INotifyPropertyChanged
{
    [Description("Slider‑tail playback behavior. " +
                 "Normal: always play; KeepReverse: play only on multi‑reverse sliders; Ignore: never play.")]
    public SliderTailPlaybackBehavior TailPlaybackBehavior { get; set; } = SliderTailPlaybackBehavior.Normal;

    [Description("Force use of nightcore beats.")]
    public bool NightcoreBeats { get; set; }

    [Description("Prevents clipping when hitsounds stack. " +
                 "'Soft' mode is recommended; disable for raw audio. " +
                 "Note: 'Peak' mode increases CPU usage.")]
    public LimiterType LimiterType { get; set; } = LimiterType.Peak;

    [Description("Stereo balance processing mode.")]
    public BalanceMode BalanceMode { get; set; } = BalanceMode.CenterFocus;

    [Description("Balance factor.")]
    public float BalanceFactor { get; set; } = 0.2f;
}

public partial class AppSettingsSyncFilters : INotifyPropertyChanged
{
    [Description("Ignore beatmap hitsounds and use user skin instead.")]
    public bool DisableBeatmapHitsounds { get; set; }

    [Description("Ignore beatmap storyboard samples.")]
    public bool DisableStoryboardSamples { get; set; }

    [Description("Ignore slider ticks and slides.")]
    public bool DisableSliderTicksAndSlides { get; set; }

    [Description("Ignore combo break sound.")]
    public bool DisableComboBreakSfx { get; set; }

    [Description("Ignore beatmap line volume changes.")]
    public bool IgnoreLineVolumes { get; set; }
}

public partial class AppSettingsUpdate : INotifyPropertyChanged
{
    public string? SkipVersion { get; set; }
    
    [Description("Update channel.")]
    public UpdateChannel Channel { get; set; } = UpdateChannel.Stable;
}

public enum UpdateChannel
{
    [Description("UpdateChannel_Stable")]
    Stable = 0,
    [Description("UpdateChannel_Beta")]
    Beta = 1,
    // [Description("UpdateChannel_Alpha")]
    // Alpha = 2
}
