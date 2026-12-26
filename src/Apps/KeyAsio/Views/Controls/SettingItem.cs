using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Material.Icons;

namespace KeyAsio.Views.Controls;

public partial class SettingItem : ContentControl
{
    [GeneratedStyledProperty]
    public partial MaterialIconKind Icon { get; set; }

    [GeneratedStyledProperty]
    public partial string? Header { get; set; }

    [GeneratedStyledProperty]
    public partial string? Description { get; set; }

    [GeneratedStyledProperty(DefaultBindingMode = BindingMode.TwoWay)]
    public partial bool? IsChecked { get; set; }

    [GeneratedStyledProperty]
    public partial ICommand? Command { get; set; }

    [GeneratedStyledProperty]
    public partial object? CommandParameter { get; set; }
}
