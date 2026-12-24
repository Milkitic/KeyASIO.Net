using System.Globalization;
using Avalonia.Data.Converters;
using KeyAsio.Core.Audio;

namespace KeyAsio.Converters;

public sealed class AudioEngineTagConverter : IMultiValueConverter
{
    public static readonly AudioEngineTagConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        // values[0]: WavePlayerType, values[1]: WasapiRawMode, values[2]: WasapiRawModeUnavailable
        if (values.Count < 3 || values[0] is not WavePlayerType playerType) return null;

        var rawModeActive = values[1] is true && values[2] is not true;
        return rawModeActive && playerType == WavePlayerType.WASAPI
            ? $"{playerType} RAW"
            : playerType.ToString();
    }
}
