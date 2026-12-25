using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Avalonia.Metadata;

namespace KeyAsio.Application.Localization;

public sealed class I18NExtension : MarkupExtension
{
    public I18NExtension()
    {
    }

    public I18NExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string? Key { get; set; }

    private static readonly CompiledBindingPath VersionPath =
        CompiledBinding.Create<LocalizationService, long>(service => service.Version).Path
        ?? throw new InvalidOperationException("Failed to build LocalizationService.Version binding path.");

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
        {
            return string.Empty;
        }

        return new CompiledBinding(VersionPath)
        {
            Mode = BindingMode.OneWay,
            Source = LocalizationService.Instance,
            Converter = I18NValueConverter.Instance,
            ConverterParameter = Key
        };
    }
}

public sealed class I18NValueConverter : IValueConverter
{
    public static readonly I18NValueConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (parameter is not string key) return "";

        return LocalizationService.Instance[key];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
