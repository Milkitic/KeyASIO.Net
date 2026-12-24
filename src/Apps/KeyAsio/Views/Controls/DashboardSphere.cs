using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;

namespace KeyAsio.Views.Controls;

[PseudoClasses(":active")]
public partial class DashboardSphere : TemplatedControl
{
    [GeneratedStyledProperty]
    public partial bool IsActive { get; set; }

    [GeneratedStyledProperty]
    public partial string? StatusText { get; set; }

    [GeneratedStyledProperty]
    public partial int ProcessId { get; set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsActiveProperty)
        {
            PseudoClasses.Set(":active", change.GetNewValue<bool>());
        }
    }
}
