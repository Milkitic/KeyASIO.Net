using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using KeyAsio.Core.Audio;
using Milki.Extensions.Configuration.Converters;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace KeyAsio.Configuration.Serialization;

public class MyYamlConfigurationConverter : YamlConfigurationConverter
{
    private MyYamlConfigurationConverter()
    {
    }

    public static MyYamlConfigurationConverter Instance { get; } = new();

    protected override void ConfigSerializeBuilder(SerializerBuilder builder)
    {
        base.ConfigSerializeBuilder(builder);
        builder.WithTypeConverter(new BindKeysConverter());
    }

    protected override void ConfigDeserializeBuilder(DeserializerBuilder builder)
    {
        base.ConfigDeserializeBuilder(builder);
        builder.WithTypeConverter(new BindKeysConverter());
    }

    public override object DeserializeSettings(string content,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type type)
    {
        if (type == typeof(AppSettings))
        {
            // Migrate renamed and removed balance modes so existing user settings remain valid.
            content = Regex.Replace(
                content,
                "(?im)^(\\s*balanceMode\\s*:\\s*)[\"']?(?:MidSide|ProMixFocus)[\"']?(\\s*(?:#.*)?)$",
                "$1CenterFocus$2");
            content = Regex.Replace(
                content,
                "(?im)^(\\s*balanceMode\\s*:\\s*)[\"']?BinauralMix[\"']?(\\s*(?:#.*)?)$",
                "$1LinearStereoPan$2");
            content = Regex.Replace(
                content,
                "(?im)^(\\s*balanceMode\\s*:\\s*)[\"']?CrossMix[\"']?(\\s*(?:#.*)?)$",
                "$1ConstantPower$2");
            content = Regex.Replace(
                content,
                "(?im)^(\\s*limiterType\\s*:\\s*)[\"']?Polynomial[\"']?(\\s*(?:#.*)?)$",
                "$1Soft$2");
            content = Regex.Replace(
                content,
                "(?im)^(\\s*limiterType\\s*:\\s*)[\"']?Master[\"']?(\\s*(?:#.*)?)$",
                "$1Peak$2");

            if (!content.StartsWith("default:") && !LooksLikeNewYaml(content))
            {
                return ToYaml((LegacyAppSettings)base.DeserializeSettings(content, typeof(LegacyAppSettings)));
            }

            var builder = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .IgnoreFields()
                .WithTypeConverter(new BindKeysConverter());
            var deserializer = builder.Build();
            var yamlModel = deserializer.Deserialize<AppSettings>(content);
            return yamlModel;
        }

        return base.DeserializeSettings(content, type);
    }

    private static bool LooksLikeNewYaml(string content)
    {
        var tokens = new[] { "input", "paths", "audio", "logging", "performance", "sync" };
        using var sr = new StringReader(content);
        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var span = line.AsSpan().TrimStart();
            foreach (var t in tokens)
            {
                if (span.StartsWith(t, StringComparison.OrdinalIgnoreCase))
                {
                    var idx = span.IndexOf(':');
                    if (idx == t.Length) return true;
                }
            }
        }
        return false;
    }

    public override string SerializeSettings(object obj)
    {
        if (obj is AppSettings yamlModel)
        {
            var builder = new SerializerBuilder()
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.FriendlyName),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.WasapiLatencyMs),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.WasapiRawModeUnavailable),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.WasapiLowLatencyActive),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.WasapiLowLatencyUnavailableReason),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.AsioFramesPerBuffer),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.AsioLatencyMs),
                    new YamlIgnoreAttribute())
                .WithAttributeOverride(typeof(DeviceDescription), nameof(DeviceDescription.AsioActualSamples),
                    new YamlIgnoreAttribute())
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .WithEmissionPhaseObjectGraphVisitor(args => new DescriptionCommentsObjectGraphVisitor(args.InnerVisitor))
                .DisableAliases()
                .IgnoreFields()
                .WithTypeConverter(new BindKeysConverter());
            var converter = builder.Build();
            var content = converter.Serialize(yamlModel);
            return content;
        }

        return base.SerializeSettings(obj);
    }

    private static AppSettings ToYaml(LegacyAppSettings s)
    {
        return new AppSettings
        {
            Input = new AppSettingsInput
            {
                UseRawInput = s.UseRawInput,
                OsuKeys = s.Keys
            },
            Paths = new AppSettingsPaths
            {
                OsuFolderPath = s.OsuFolder,
                SelectedSkinNameStable = s.SelectedSkin
            },
            Audio = new AppSettingsAudio
            {
                SampleRate = s.SampleRate,
                PlaybackDevice = s.Device,
                MasterVolume = (int)s.Volume,
                MusicVolume = s.RealtimeOptions.MusicTrackVolume,
                EffectVolume = s.RealtimeOptions.EffectTrackVolume
            },
            Logging = new AppSettingsLogging
            {
                EnableDebugConsole = s.Debugging,
                EnableErrorReporting = s.SendLogsToDeveloperConfirmed ? s.SendLogsToDeveloper : null,
                PlayerBase64 = s.PlayerBase64
            },
            Performance = new AppSettingsPerformance
            {
            },
            Sync = new AppSettingsSync
            {
                EnableSync = s.RealtimeOptions.RealtimeMode,
                EnableMixSync = s.RealtimeOptions.EnableMusicFunctions,
                Scanning = new AppSettingsSyncScanning
                {
                    GeneralScanInterval = s.RealtimeOptions.GeneralScanInterval,
                    TimingScanInterval = s.RealtimeOptions.TimingScanInterval
                },
                Playback = new AppSettingsSyncPlayback
                {
                    TailPlaybackBehavior = s.RealtimeOptions.SliderTailPlaybackBehavior,
                    NightcoreBeats = s.RealtimeOptions.ForceNightcoreBeats,
                    LimiterType = s.EnableLimiter ? LimiterType.Peak : LimiterType.Off,
                    BalanceFactor = s.RealtimeOptions.BalanceFactor,
                },
                Filters = new AppSettingsSyncFilters
                {
                    DisableBeatmapHitsounds = s.RealtimeOptions.IgnoreBeatmapHitsound,
                    DisableStoryboardSamples = s.RealtimeOptions.IgnoreStoryboardSamples,
                    DisableSliderTicksAndSlides = s.RealtimeOptions.IgnoreSliderTicksAndSlides,
                    DisableComboBreakSfx = s.RealtimeOptions.IgnoreComboBreak,
                    IgnoreLineVolumes = s.RealtimeOptions.IgnoreLineVolumes
                }
            }
        };
    }

    private static LegacyAppSettings FromYaml(AppSettings y)
    {
        var s = new LegacyAppSettings();
        if (y.Input != null)
        {
            s.UseRawInput = y.Input.UseRawInput;
            if (y.Input.OsuKeys != null) s.Keys = y.Input.OsuKeys.ToList();
        }
        if (y.Paths != null)
        {
            s.OsuFolder = y.Paths.OsuFolderPath;
            s.SelectedSkin = y.Paths.SelectedSkinNameStable ?? s.SelectedSkin;
        }
        if (y.Audio != null)
        {
            s.SampleRate = y.Audio.SampleRate;
            s.Device = y.Audio.PlaybackDevice;
            s.Volume = y.Audio.MasterVolume;
            s.RealtimeOptions.MusicTrackVolume = y.Audio.MusicVolume;
            s.RealtimeOptions.EffectTrackVolume = y.Audio.EffectVolume;
        }
        if (y.Logging != null)
        {
            s.Debugging = y.Logging.EnableDebugConsole;
            s.SendLogsToDeveloper = y.Logging.EnableErrorReporting ?? true;
            s.SendLogsToDeveloperConfirmed = y.Logging.EnableErrorReporting.HasValue;
            s.PlayerBase64 = y.Logging.PlayerBase64 ?? "";
        }
        if (y.Performance != null)
        {
        }
        if (y.Sync != null)
        {
            s.RealtimeOptions.RealtimeMode = y.Sync.EnableSync;
            if (y.Sync.Scanning != null)
            {
                s.RealtimeOptions.GeneralScanInterval = y.Sync.Scanning.GeneralScanInterval;
                s.RealtimeOptions.TimingScanInterval = y.Sync.Scanning.TimingScanInterval;
            }
            if (y.Sync.Playback != null)
            {
                s.RealtimeOptions.SliderTailPlaybackBehavior = y.Sync.Playback.TailPlaybackBehavior;
                s.RealtimeOptions.ForceNightcoreBeats = y.Sync.Playback.NightcoreBeats;
                s.EnableLimiter = y.Sync.Playback.LimiterType != LimiterType.Off;
                s.RealtimeOptions.BalanceFactor = y.Sync.Playback.BalanceFactor;
                s.RealtimeOptions.EnableMusicFunctions = y.Sync.EnableMixSync;
            }
            if (y.Sync.Filters != null)
            {
                s.RealtimeOptions.IgnoreBeatmapHitsound = y.Sync.Filters.DisableBeatmapHitsounds;
                s.RealtimeOptions.IgnoreStoryboardSamples = y.Sync.Filters.DisableStoryboardSamples;
                s.RealtimeOptions.IgnoreSliderTicksAndSlides = y.Sync.Filters.DisableSliderTicksAndSlides;
                s.RealtimeOptions.IgnoreComboBreak = y.Sync.Filters.DisableComboBreakSfx;
                s.RealtimeOptions.IgnoreLineVolumes = y.Sync.Filters.IgnoreLineVolumes;
            }
        }
        return s;
    }
}
