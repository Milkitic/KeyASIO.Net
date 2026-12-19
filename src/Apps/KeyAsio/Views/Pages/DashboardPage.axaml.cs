using Avalonia.Controls;
using Avalonia.Interactivity;
using KeyAsio.ViewModels;
using KeyAsio.Plugins.Contracts.Sync;

namespace KeyAsio.Views.Pages;

public partial class DashboardPage : UserControl
{
    public DashboardPage()
    {
        InitializeComponent();
    }

    private void CbControlStatus_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && sender is CheckBox checkBox)
        {
            viewModel.SyncSession.OsuStatus = checkBox.IsChecked == true
                ? OsuMemoryStatus.MainView
                : OsuMemoryStatus.NotRunning;
        }
    }
}