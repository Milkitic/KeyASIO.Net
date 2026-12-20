using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;
using Avalonia.Data.Converters;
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

    private static string Describe<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] T>(T value)
        where T : struct, Enum
    {
        string name = value.ToString();
        string? key = typeof(T).GetField(name)?.GetCustomAttribute<DescriptionAttribute>()?.Description;
        return key == null ? name : SR.ResourceManager.GetString(key) ?? key;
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
        throw new NotImplementedException();
    }
}
