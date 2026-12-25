using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Converters;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.SampleProviders.BalancePans;
using KeyAsio.Lang;
using KeyAsio.Sync.Models;
using Material.Icons;
using Material.Icons.Avalonia;
using Milki.Extensions.MouseKeyHook;

namespace KeyAsio.UnitTests;

public class ConvertersTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(AppTheme.System, nameof(SR.Settings_FollowSystem))]
    [InlineData(AppTheme.Light, nameof(SR.Settings_Theme_Light))]
    [InlineData(AppTheme.Dark, nameof(SR.Settings_Theme_Dark))]
    public void EnumDescriptionConverter_AppTheme_ReturnsLocalizedText(AppTheme value, string expectedKey)
    {
        var expected = SR.ResourceManager.GetString(expectedKey);
        var result = EnumDescriptionConverter.Instance.Convert(value, typeof(string), null, Culture);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(UpdateChannel.Stable, nameof(SR.UpdateChannel_Stable))]
    [InlineData(UpdateChannel.Beta, nameof(SR.UpdateChannel_Beta))]
    public void EnumDescriptionConverter_UpdateChannel_ReturnsLocalizedText(UpdateChannel value, string expectedKey)
    {
        var expected = SR.ResourceManager.GetString(expectedKey);
        var result = EnumDescriptionConverter.Instance.Convert(value, typeof(string), null, Culture);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(LimiterType.Off, nameof(SR.Audio_LimiterType_Off))]
    [InlineData(LimiterType.Peak, nameof(SR.Audio_LimiterType_Peak))]
    [InlineData(LimiterType.Soft, nameof(SR.Audio_LimiterType_Soft))]
    [InlineData(LimiterType.Hard, nameof(SR.Audio_LimiterType_Hard))]
    public void EnumDescriptionConverter_LimiterType_ReturnsLocalizedText(LimiterType value, string expectedKey)
    {
        var expected = SR.ResourceManager.GetString(expectedKey);
        var result = EnumDescriptionConverter.Instance.Convert(value, typeof(string), null, Culture);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(BalanceMode.Off, nameof(SR.BalanceMode_Off))]
    [InlineData(BalanceMode.CenterFocus, nameof(SR.BalanceMode_CenterFocus))]
    [InlineData(BalanceMode.ConstantPower, nameof(SR.BalanceMode_ConstantPower))]
    [InlineData(BalanceMode.LinearStereoPan, nameof(SR.BalanceMode_LinearStereoPan))]
    public void EnumDescriptionConverter_BalanceMode_ReturnsLocalizedText(BalanceMode value, string expectedKey)
    {
        var expected = SR.ResourceManager.GetString(expectedKey);
        var result = EnumDescriptionConverter.Instance.Convert(value, typeof(string), null, Culture);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void EnumDescriptionConverter_MultiValueOverload_UsesFirstValue()
    {
        var expected = SR.ResourceManager.GetString(SRKeys.Settings_Theme_Dark);
        var result = EnumDescriptionConverter.Instance.Convert(
            [AppTheme.Dark, "trigger"],
            typeof(string),
            null,
            Culture);

        Assert.Equal(expected, result);
        Assert.Null(EnumDescriptionConverter.Instance.Convert([], typeof(string), null, Culture));
    }

    [Fact]
    public void EnumDescriptionConverter_OtherEnumAndConvertBack()
    {
        var result = EnumDescriptionConverter.Instance.Convert(WavePlayerType.WASAPI, typeof(string), null, Culture);
        Assert.Equal(nameof(WavePlayerType.WASAPI), result);
        Assert.Throws<NotSupportedException>(() =>
            EnumDescriptionConverter.Instance.ConvertBack("x", typeof(AppTheme), null, Culture));
    }

    [Theory]
    [InlineData(HookKeys.LButton, "M1")]
    [InlineData(HookKeys.Space, "␣")]
    [InlineData(HookKeys.Return, "↵")]
    [InlineData(HookKeys.NumPad1, "[1]")]
    [InlineData(HookKeys.D1, "1")]
    [InlineData(HookKeys.A, "A")]
    [InlineData(HookKeys.Oemtilde, "~")]
    public void HookKeyToDisplayConverter_AlwaysReturnsStringNeverControl(HookKeys key, string expected)
    {
        var result = HookKeyToDisplayConverter.Instance.Convert(key, typeof(object), null, Culture);
        Assert.IsType<string>(result);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void HookKeyToDisplayConverter_ConvertBackThrowsNotSupported()
    {
        Assert.Throws<NotSupportedException>(() =>
            HookKeyToDisplayConverter.Instance.ConvertBack("A", typeof(HookKeys), null, Culture));
    }

    [AvaloniaFact]
    public void HookKeyDisplayTemplate_BuildsIconForIconKeysAndTextBlockForLetters()
    {
        Assert.True(HookKeyDisplayTemplate.Instance.Match(HookKeys.LButton));
        Assert.False(HookKeyDisplayTemplate.Instance.Match("LButton"));

        var lButtonControl = HookKeyDisplayTemplate.Instance.Build(HookKeys.LButton);
        var lButtonIcon = Assert.IsType<MaterialIcon>(lButtonControl);
        Assert.Equal(MaterialIconKind.MouseLeftClick, lButtonIcon.Kind);
        Assert.Equal(19, lButtonIcon.Width);
        Assert.Equal(19, lButtonIcon.Height);

        var spaceControl = HookKeyDisplayTemplate.Instance.Build(HookKeys.Space);
        var spaceIcon = Assert.IsType<MaterialIcon>(spaceControl);
        Assert.Equal(MaterialIconKind.KeyboardSpace, spaceIcon.Kind);

        var aControl = HookKeyDisplayTemplate.Instance.Build(HookKeys.A);
        var aText = Assert.IsType<TextBlock>(aControl);
        Assert.Equal("A", aText.Text);
    }

    [Theory]
    [InlineData(true, 150.0)]
    [InlineData(false, 100.0)]
    [InlineData(null, 100.0)]
    public void ExtendedVolumeConverter_ReturnsExpectedMax(object? value, double expected)
    {
        Assert.Equal(expected, ExtendedVolumeConverter.Instance.Convert(value, typeof(double), null, Culture));
    }

    [Fact]
    public void ExtendedVolumeConverter_ConvertBackThrowsNotSupported()
    {
        Assert.Throws<NotSupportedException>(() =>
            ExtendedVolumeConverter.Instance.ConvertBack(100.0, typeof(bool), null, Culture));
    }

    [Theory]
    [InlineData(0, "00:00.000")]
    [InlineData(1234, "00:01.234")]
    [InlineData(-65432, "-01:05.432")]
    public void IntMillisecond2TimeSpanConverter_FormatsMilliseconds(int value, string expected)
    {
        Assert.Equal(expected, IntMillisecond2TimeSpanConverter.Instance.Convert(value, typeof(string), null, Culture));
    }

    [Fact]
    public void IntMillisecond2TimeSpanConverter_NonIntPassthroughAndConvertBack()
    {
        Assert.Equal("abc", IntMillisecond2TimeSpanConverter.Instance.Convert("abc", typeof(string), null, Culture));
        Assert.Throws<NotSupportedException>(() =>
            IntMillisecond2TimeSpanConverter.Instance.ConvertBack("00:00.000", typeof(int), null, Culture));
    }

    [Theory]
    [InlineData(OsuMemoryStatus.NotRunning, false)]
    [InlineData(OsuMemoryStatus.Unknown, false)]
    [InlineData(OsuMemoryStatus.Playing, true)]
    [InlineData(OsuMemoryStatus.SongSelection, true)]
    public void OsuStatusToActiveBoolConverter_MapsStatus(OsuMemoryStatus status, bool expected)
    {
        Assert.Equal(expected, OsuStatusToActiveBoolConverter.Instance.Convert(status, typeof(bool), null, Culture));
    }

    [Fact]
    public void OsuStatusToActiveBoolConverter_NonEnumAndConvertBack()
    {
        Assert.Equal(false, OsuStatusToActiveBoolConverter.Instance.Convert("invalid", typeof(bool), null, Culture));
        Assert.Throws<NotSupportedException>(() =>
            OsuStatusToActiveBoolConverter.Instance.ConvertBack(true, typeof(OsuMemoryStatus), null, Culture));
    }

    [Fact]
    public void AudioEngineTagConverter_FormatsEngineAndRawMode()
    {
        Assert.Equal("WASAPI RAW", AudioEngineTagConverter.Instance.Convert(
            [WavePlayerType.WASAPI, true, false], typeof(string), null, Culture));
        Assert.Equal("WASAPI", AudioEngineTagConverter.Instance.Convert(
            [WavePlayerType.WASAPI, true, true], typeof(string), null, Culture));
        Assert.Equal("WASAPI", AudioEngineTagConverter.Instance.Convert(
            [WavePlayerType.WASAPI, false, false], typeof(string), null, Culture));
        Assert.Equal("ASIO", AudioEngineTagConverter.Instance.Convert(
            [WavePlayerType.ASIO, true, false], typeof(string), null, Culture));
        Assert.Null(AudioEngineTagConverter.Instance.Convert(
            [WavePlayerType.ASIO, true], typeof(string), null, Culture));
    }

    [Fact]
    public void StringColorToBrushConverter_ParsesColorsAndOpacity()
    {
        var brush = Assert.IsType<SolidColorBrush>(
            StringColorToBrushConverter.Instance.Convert("#FF3366", typeof(IBrush), null, Culture));
        Assert.Equal(Color.Parse("#FF3366"), brush.Color);
        Assert.Equal(1.0, brush.Opacity);

        var translucent = Assert.IsType<SolidColorBrush>(
            StringColorToBrushConverter.Instance.Convert("#FF3366", typeof(IBrush), "0.5", Culture));
        Assert.Equal(0.5, translucent.Opacity);

        var doubleOpacity = Assert.IsType<SolidColorBrush>(
            StringColorToBrushConverter.Instance.Convert("#FF3366", typeof(IBrush), 0.25, Culture));
        Assert.Equal(0.25, doubleOpacity.Opacity);

        Assert.Null(StringColorToBrushConverter.Instance.Convert(null, typeof(IBrush), null, Culture));
        Assert.Throws<NotSupportedException>(() =>
            StringColorToBrushConverter.Instance.ConvertBack(brush, typeof(string), null, Culture));
    }

    [Fact]
    public void I18NConverter_ConvertBackThrowsNotSupported()
    {
        Assert.Throws<NotSupportedException>(() =>
            I18NConverter.Instance.ConvertBack("text", typeof(string), null, Culture));
    }
}
