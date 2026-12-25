using System.Globalization;
using Avalonia.Data.Converters;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;
using KeyAsio.Lang;

namespace KeyAsio.Converters;

public class EnumDescriptionConverter : IValueConverter, IMultiValueConverter
{
    public static readonly EnumDescriptionConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            AppTheme theme => Describe(theme),
            UpdateChannel channel => Describe(channel),
            LimiterType limiter => Describe(limiter),
            BalanceMode balance => Describe(balance),
            Enum other => other.ToString(),
            _ => value
        };
    }

    private static string Describe(AppTheme value)
    {
        var key = value switch
        {
            AppTheme.System => SRKeys.Settings_FollowSystem,
            AppTheme.Light => SRKeys.Settings_Theme_Light,
            AppTheme.Dark => SRKeys.Settings_Theme_Dark,
            _ => null
        };
        return Localize(key, value.ToString());
    }

    private static string Describe(UpdateChannel value)
    {
        var key = value switch
        {
            UpdateChannel.Stable => SRKeys.UpdateChannel_Stable,
            UpdateChannel.Beta => SRKeys.UpdateChannel_Beta,
            _ => null
        };
        return Localize(key, value.ToString());
    }

    private static string Describe(LimiterType value)
    {
        var key = value switch
        {
            LimiterType.Off => SRKeys.Audio_LimiterType_Off,
            LimiterType.Peak => SRKeys.Audio_LimiterType_Peak,
            LimiterType.Soft => SRKeys.Audio_LimiterType_Soft,
            LimiterType.Hard => SRKeys.Audio_LimiterType_Hard,
            _ => null
        };
        return Localize(key, value.ToString());
    }

    private static string Describe(BalanceMode value)
    {
        var key = value switch
        {
            BalanceMode.Off => SRKeys.BalanceMode_Off,
            BalanceMode.CenterFocus => SRKeys.BalanceMode_CenterFocus,
            BalanceMode.ConstantPower => SRKeys.BalanceMode_ConstantPower,
            BalanceMode.LinearStereoPan => SRKeys.BalanceMode_LinearStereoPan,
            _ => null
        };
        return Localize(key, value.ToString());
    }

    private static string Localize(string? key, string fallback)
    {
        return key == null ? fallback : SR.ResourceManager.GetString(key) ?? key;
    }

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is { Count: > 0 })
        {
            return Convert(values[0], targetType, parameter, culture);
        }

        return null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
