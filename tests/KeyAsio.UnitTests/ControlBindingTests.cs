using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using KeyAsio.ViewModels.Dialogs;
using KeyAsio.Views.Controls;
using KeyAsio.Views.Dialogs;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Octokit;
using SukiUI.Dialogs;

namespace KeyAsio.UnitTests;

public class ControlBindingTests
{
    [AvaloniaFact]
    public void SettingItem_CheckStateBindsBothWaysByDefault()
    {
        var source = new CheckBox { IsChecked = true };
        var item = new SettingItem();
        var binding = CompiledBinding.Create<CheckBox, bool?>(box => box.IsChecked);
        binding.Source = source;
        using var subscription = item.Bind(SettingItem.IsCheckedProperty, binding);

        Assert.True(item.IsChecked);
        item.SetCurrentValue(SettingItem.IsCheckedProperty, false);
        Assert.False(source.IsChecked);
        source.IsChecked = null;
        Assert.Null(item.IsChecked);
    }

    [AvaloniaFact]
    public void DashboardSphere_ActiveStyleTracksPropertyChanges()
    {
        var sphere = new DashboardSphere();
        sphere.IsActive = true;
        Assert.Contains(":active", sphere.Classes);
        sphere.ClearValue(DashboardSphere.IsActiveProperty);
        Assert.DoesNotContain(":active", sphere.Classes);
    }

    [AvaloniaFact]
    public void UpdateDialog_WrapsActionsAndShowsOnlyCancelWhileUpdating()
    {
        var model = new DownloadProgressViewModel(new Release(), Mock.Of<ISukiDialogManager>(),
            NullLogger.Instance, () => { });
        var view = new UpdateDialogView { DataContext = model };
        var buttons = view.GetLogicalDescendants().OfType<Button>().ToArray();
        foreach (var button in buttons)
        {
            button.Width = 90;
            button.Height = 32;
        }

        // At this width two actions fit on the first line and the third wraps.
        var size = new Size(220, 480);
        view.Measure(size);
        view.Arrange(new Rect(size));
        var actions = buttons.Where(b => b.IsEffectivelyVisible).ToArray();
        Assert.Equal(3, actions.Length);
        Assert.Equal(actions[0].Bounds.Y, actions[1].Bounds.Y);
        Assert.True(actions[2].Bounds.Top >= actions[1].Bounds.Bottom);
        Assert.Equal(actions[1].Bounds.Right, actions[2].Bounds.Right);

        model.IsUpdateStarted = true;
        var cancel = Assert.Single(buttons, b => b.IsEffectivelyVisible);
        Assert.Same(model.CancelCommand, cancel.Command);
        Assert.Equal(model.CancelText, cancel.Content);
    }
}
