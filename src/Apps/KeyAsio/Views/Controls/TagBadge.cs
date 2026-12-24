using Avalonia;
using Avalonia.Controls.Primitives;

namespace KeyAsio.Views.Controls;

public class TagBadge : TemplatedControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<TagBadge, string>(nameof(Text));

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
