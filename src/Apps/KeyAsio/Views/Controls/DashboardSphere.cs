using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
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

    protected override AutomationPeer OnCreateAutomationPeer() => new DashboardSphereAutomationPeer(this);

    private sealed class DashboardSphereAutomationPeer(DashboardSphere owner) : ControlAutomationPeer(owner)
    {
        protected override string GetNameCore()
        {
            var explicitName = AutomationProperties.GetName(owner);
            return !string.IsNullOrEmpty(explicitName) ? explicitName : owner.StatusText ?? string.Empty;
        }
    }
}
