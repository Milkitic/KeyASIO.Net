using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Material.Icons.Avalonia;
using Milki.Extensions.MouseKeyHook;

namespace KeyAsio.Converters;

public sealed class HookKeyDisplayTemplate : IDataTemplate
{
    public static readonly HookKeyDisplayTemplate Instance = new();

    public Control Build(object? param)
    {
        if (param is HookKeys key && HookKeyToDisplayConverter.TryGetIconKind(key) is { } kind)
        {
            return new MaterialIcon { Kind = kind, Width = 19, Height = 19 };
        }

        return new TextBlock
        {
            Text = param is HookKeys k ? HookKeyToDisplayConverter.FormatKey(k) : param?.ToString()
        };
    }

    public bool Match(object? data) => data is HookKeys;
}
