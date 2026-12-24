using Avalonia;
using Avalonia.Controls.Primitives;

namespace KeyAsio.Views.Controls;

public partial class StatBadge : TemplatedControl
{
    [GeneratedStyledProperty]
    public partial string Label { get; set; }

    [GeneratedStyledProperty]
    public partial object Value { get; set; }
}