using System.Globalization;
using Avalonia.Data.Converters;
using Material.Icons;
using Milki.Extensions.MouseKeyHook;

namespace KeyAsio.Converters;

public class HookKeyToDisplayConverter : IValueConverter
{
    public static readonly HookKeyToDisplayConverter Instance = new();

    public static MaterialIconKind? TryGetIconKind(HookKeys key) => key switch
    {
        // Mouse
        HookKeys.LButton => MaterialIconKind.MouseLeftClick,
        HookKeys.RButton => MaterialIconKind.MouseRightClick,
        HookKeys.XButton1 => MaterialIconKind.MouseMoveVertical,
        HookKeys.XButton2 => MaterialIconKind.MouseMoveVertical,

        // Arrows
        HookKeys.Up => MaterialIconKind.ArrowUp,
        HookKeys.Down => MaterialIconKind.ArrowDown,
        HookKeys.Left => MaterialIconKind.ArrowLeft,
        HookKeys.Right => MaterialIconKind.ArrowRight,

        // Editing & Navigation
        HookKeys.Space => MaterialIconKind.KeyboardSpace,
        HookKeys.Return => MaterialIconKind.KeyboardReturn,
        HookKeys.Back => MaterialIconKind.KeyboardBackspace,
        HookKeys.Tab => MaterialIconKind.KeyboardTab,
        HookKeys.Delete => MaterialIconKind.Delete,
        HookKeys.Home => MaterialIconKind.ArrowCollapseUp,
        HookKeys.End => MaterialIconKind.ArrowCollapseDown,
        HookKeys.PageUp => MaterialIconKind.ChevronDoubleUp,
        HookKeys.PageDown => MaterialIconKind.ChevronDoubleDown,

        // Modifiers
        HookKeys.LShiftKey or HookKeys.RShiftKey or HookKeys.ShiftKey or HookKeys.Shift => MaterialIconKind
            .AppleKeyboardShift,
        HookKeys.LControlKey or HookKeys.RControlKey or HookKeys.ControlKey or HookKeys.Control => MaterialIconKind
            .AppleKeyboardCommand,
        HookKeys.LMenu or HookKeys.RMenu or HookKeys.Menu or HookKeys.Alt => MaterialIconKind.AppleKeyboardOption,
        HookKeys.LWin or HookKeys.RWin => MaterialIconKind.MicrosoftWindows,

        // Media
        HookKeys.VolumeUp => MaterialIconKind.VolumeHigh,
        HookKeys.VolumeDown => MaterialIconKind.VolumeMedium,
        HookKeys.VolumeMute => MaterialIconKind.VolumeOff,
        HookKeys.MediaPlayPause => MaterialIconKind.PlayPause,
        HookKeys.MediaNextTrack => MaterialIconKind.SkipNext,
        HookKeys.MediaPreviousTrack => MaterialIconKind.SkipPrevious,
        HookKeys.MediaStop => MaterialIconKind.Stop,
        HookKeys.LaunchMail => MaterialIconKind.Mail,
        HookKeys.LaunchApplication1 => MaterialIconKind.Application,
        HookKeys.LaunchApplication2 => MaterialIconKind.Calculator,

        // System
        HookKeys.CapsLock => MaterialIconKind.KeyboardCapslock,
        HookKeys.PrintScreen => MaterialIconKind.MonitorScreenshot,

        _ => null
    };

    public static string FormatKey(HookKeys key) => key switch
    {
        HookKeys.Divide => "[/]",
        HookKeys.Multiply => "[*]",
        HookKeys.Subtract => "[-]",
        HookKeys.Add => "[+]",
        HookKeys.Decimal => "[.]",
        HookKeys.NumPad1 => "[1]",
        HookKeys.NumPad2 => "[2]",
        HookKeys.NumPad3 => "[3]",
        HookKeys.NumPad4 => "[4]",
        HookKeys.NumPad5 => "[5]",
        HookKeys.NumPad6 => "[6]",
        HookKeys.NumPad7 => "[7]",
        HookKeys.NumPad8 => "[8]",
        HookKeys.NumPad9 => "[9]",
        HookKeys.NumPad0 => "[0]",

        HookKeys.D1 => "1",
        HookKeys.D2 => "2",
        HookKeys.D3 => "3",
        HookKeys.D4 => "4",
        HookKeys.D5 => "5",
        HookKeys.D6 => "6",
        HookKeys.D7 => "7",
        HookKeys.D8 => "8",
        HookKeys.D9 => "9",
        HookKeys.D0 => "0",

        HookKeys.Insert => "INS",
        HookKeys.Clear => "CLR",
        HookKeys.Pause => "PSE",
        HookKeys.NumLock => "NUM",

        HookKeys.LButton => "M1",
        HookKeys.RButton => "M2",
        HookKeys.MButton => "M3",
        HookKeys.XButton1 => "M4",
        HookKeys.XButton2 => "M5",
        HookKeys.Up => "↑",
        HookKeys.Down => "↓",
        HookKeys.Left => "←",
        HookKeys.Right => "→",
        HookKeys.Space => "␣",
        HookKeys.Return => "↵",
        HookKeys.Back => "⌫",
        HookKeys.Tab => "↹",
        HookKeys.Escape => "ESC",
        HookKeys.Delete => "DEL",
        HookKeys.Home => "Home",
        HookKeys.End => "End",
        HookKeys.PageUp => "PgUp",
        HookKeys.PageDown => "PgDn",
        HookKeys.LShiftKey or HookKeys.RShiftKey or HookKeys.ShiftKey or HookKeys.Shift => "⇧",
        HookKeys.LControlKey or HookKeys.RControlKey or HookKeys.ControlKey or HookKeys.Control => "Ctrl",
        HookKeys.LMenu or HookKeys.RMenu or HookKeys.Menu or HookKeys.Alt => "Alt",
        HookKeys.LWin or HookKeys.RWin => "Win",
        HookKeys.Oemtilde => "~",
        HookKeys.OemMinus => "-",
        HookKeys.Oemplus => "+",
        HookKeys.OemOpenBrackets => "[",
        HookKeys.OemCloseBrackets => "]",
        HookKeys.OemPipe => "\\",
        HookKeys.OemSemicolon => ";",
        HookKeys.OemQuotes => "'",
        HookKeys.Oemcomma => ",",
        HookKeys.OemPeriod => ".",
        HookKeys.OemQuestion => "/",
        _ => key.ToString()
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is HookKeys key ? FormatKey(key) : value;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
