using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls.Primitives;

namespace KeyAsio.Views.Controls;

public partial class StatBadge : TemplatedControl
{
    [GeneratedStyledProperty]
    public partial string? Label { get; set; }

    [GeneratedStyledProperty]
    public partial object? Value { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new StatBadgeAutomationPeer(this);

    private sealed class StatBadgeAutomationPeer(StatBadge owner) : ControlAutomationPeer(owner)
    {
        protected override string GetNameCore()
        {
            var explicitName = AutomationProperties.GetName(owner);
            if (!string.IsNullOrEmpty(explicitName))
            {
                return explicitName;
            }

            var label = owner.Label;
            var value = owner.Value?.ToString();
            if (!string.IsNullOrEmpty(label) && !string.IsNullOrEmpty(value))
            {
                return $"{label}: {value}";
            }

            return !string.IsNullOrEmpty(label) ? label : value ?? string.Empty;
        }
    }
}
