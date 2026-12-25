using Avalonia;
using Avalonia.Controls.Primitives;

namespace KeyAsio.Views.Controls;

public partial class TagBadge : TemplatedControl
{
    [GeneratedStyledProperty]
    public partial string? Text { get; set; }
}
