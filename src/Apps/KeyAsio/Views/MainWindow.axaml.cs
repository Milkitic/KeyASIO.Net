using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using KeyAsio.Application.Services;
using KeyAsio.Core.Audio;
using KeyAsio.Lang;
using KeyAsio.Services;
using KeyAsio.Utils;
using KeyAsio.ViewModels;
using KeyAsio.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Milki.Extensions.Configuration;
using SukiUI;
using SukiUI.Controls;
using SukiUI.Dialogs;
using SukiUI.Enums;
using SukiUI.Models;
using SukiUI.Toasts;

namespace KeyAsio.Views;

public partial class MainWindow : SukiWindow
{
    private readonly ILogger<MainWindow> _logger;
    private readonly MainWindowViewModel _viewModel;
    private readonly SkinManager _skinManager;

    private Dictionary<AppPage, SukiSideMenuItem> _pageToMenuItem = new();
    private Dictionary<SukiSideMenuItem, AppPage> _menuItemToPage = new();
    private bool _isSyncingNavigation;
    private bool _wizardSubscribed;

    public MainWindow(ILogger<MainWindow> logger, MainWindowViewModel mainWindowViewModel, SkinManager skinManager)
    {
        _logger = logger;
        _skinManager = skinManager;
        DataContext = _viewModel = mainWindowViewModel;
        if (Avalonia.Application.Current != null)
        {
            Avalonia.Application.Current.ActualThemeVariantChanged += OnActualThemeVariantChanged;
        }

        UpdateThemeByDevice(null);

        InitializeComponent();
        InitializePageNavigation();
        BindOptions();
        InitializeTrayIcon();
        PropertyChanged += OnWindowPropertyChanged;
    }

    private void InitializePageNavigation()
    {
        _pageToMenuItem = new Dictionary<AppPage, SukiSideMenuItem>
        {
            [AppPage.Dashboard] = DashboardMenuItem,
            [AppPage.SyncMode] = SyncModeMenuItem,
            [AppPage.AudioEngine] = AudioEngineMenuItem,
            [AppPage.Settings] = SettingsMenuItem,
            [AppPage.About] = AboutMenuItem
        };
        _menuItemToPage = _pageToMenuItem.ToDictionary(kvp => kvp.Value, kvp => kvp.Key);

        SyncSelectedMenuItem(_pageToMenuItem[_viewModel.SelectedPage]);

        SideMenu.PropertyChanged += OnSideMenuPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.AppSettings.Sync.PropertyChanged += OnSyncSettingsPropertyChanged;
    }

    private void OnSideMenuPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != SukiSideMenu.SelectedItemProperty || _isSyncingNavigation) return;

        if (e.NewValue is SukiSideMenuItem item && _menuItemToPage.TryGetValue(item, out var page))
        {
            _viewModel.SelectedPage = page;
            if (_viewModel.SelectedPage != page &&
                _pageToMenuItem.TryGetValue(_viewModel.SelectedPage, out var actualItem))
            {
                Dispatcher.UIThread.Post(() => SyncSelectedMenuItem(actualItem));
            }
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.SelectedPage)) return;

        if (_pageToMenuItem.TryGetValue(_viewModel.SelectedPage, out var targetItem))
        {
            SyncSelectedMenuItem(targetItem);
        }

        UpdateSyncPollingState();
    }

    private void OnSyncSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Configuration.AppSettingsSync.EnableSync))
        {
            UpdateSyncPollingState();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty)
        {
            UpdateSyncPollingState();
        }
    }

    private void SyncSelectedMenuItem(SukiSideMenuItem item)
    {
        if (ReferenceEquals(SideMenu.SelectedItem, item)) return;
        _isSyncingNavigation = true;
        try
        {
            SideMenu.SelectedItem = item;
        }
        finally
        {
            _isSyncingNavigation = false;
        }
    }

    private void UpdateSyncPollingState()
    {
        bool isActive = IsVisible &&
                        WindowState != WindowState.Minimized &&
                        _viewModel.SelectedPage == AppPage.Dashboard &&
                        _viewModel.AppSettings.Sync.EnableSync;
        _viewModel.SyncDisplay.SetPollingActive(isActive);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        UpdateThemeByDevice(_viewModel.AudioSettings.PlaybackEngine.CurrentDeviceDescription);
    }

    private void BindOptions()
    {
        // Close() only hides this window to the tray. Use the tray's explicit exit path.
        if (OperatingSystem.IsWindowsVersionAtLeast(5))
        {
            ConsoleManager.BindExitAction(() => Dispatcher.UIThread.Post(_viewModel.ExitApplication));
        }
    }

    #region For Designer

    public MainWindow()
    {
        if (!Design.IsDesignMode)
            throw new NotSupportedException();
        _logger = null!;
        _viewModel = null!;
        _skinManager = null!;
        InitializeComponent();
    }

    #endregion

    private async void Control_OnLoaded(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Design.IsDesignMode) return;

            if (!_wizardSubscribed)
            {
                _viewModel.RequestShowWizard += OnRequestShowWizard;
                _wizardSubscribed = true;
            }

            UpdateSyncPollingState();
            await Dispatcher.UIThread.InvokeAsync(() => UpdateThemeByDevice(null));

            if (_viewModel.AppSettings.General.IsFirstRun)
            {
                await ShowWizardAsync();
            }

            InitializeStartupLogic();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while checking for updates or initializing audio.");
        }
    }

    private async void OnRequestShowWizard()
    {
        try
        {
            await ShowWizardAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while showing setup wizard.");
        }
    }

    private void ShowUpdateToast(UpdateService updateService)
    {
        _viewModel.MainToastManager.CreateToast()
            .WithTitle(SR.MainWindow_UpdateAvailable_Title)
            .WithContent(string.Format(SR.MainWindow_UpdateAvailable_Content, updateService.NewVersion))
            .WithActionButton(SR.Common_Later, _ => { }, true, SukiButtonStyles.Basic)
            .WithActionButton(SR.Common_Update, _ => updateService.TriggerUpdateCommand.Execute(null), true)
            .Queue();
    }

    private void AudioSettings_OnDeviceChanged(DeviceDescription? device)
    {
        Dispatcher.UIThread.Post(() => UpdateThemeByDevice(device));
    }

    private void InitializeTrayIcon()
    {
        var trayIcons = this.Resources["TrayIcons"] as TrayIcons;
        if (trayIcons == null) return;
        TrayIcon.SetIcons(Avalonia.Application.Current!, trayIcons);
    }

    private void UpdateThemeByDevice(DeviceDescription? device)
    {
        if (device == null)
        {
            BackgroundStyle = SukiBackgroundStyle.Flat;
            UpdatePinkTheme();
            _viewModel.Hue = 150;
        }
        else
        {
            //BackgroundStyle = SukiBackgroundStyle.GradientSoft;
            if (device.WavePlayerType == WavePlayerType.ASIO ||
                device is { WavePlayerType: WavePlayerType.WASAPI, IsExclusive: true })
            {
                UpdateRedTheme();
                _viewModel.Hue = 170;
            }
            else
            {
                UpdatePinkTheme();
                _viewModel.Hue = 150;
            }
        }
    }

    private void UpdatePinkTheme()
    {
        var isDark = Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        if (isDark)
        {
            SukiTheme.GetInstance().ChangeColorTheme(new SukiColorTheme("Pink",
                Color.Parse("#D01373"), Color.Parse("#FFC0CB")));
        }
        else
        {
            // Light theme: Use a darker accent for better visibility
            SukiTheme.GetInstance().ChangeColorTheme(new SukiColorTheme("Pink",
                Color.Parse("#D01373"), Color.Parse("#C2185B")));
        }
    }

    private void UpdateRedTheme()
    {
        var isDark = Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        if (isDark)
        {
            SukiTheme.GetInstance().ChangeColorTheme(new SukiColorTheme("Red",
                Color.Parse("#D03A2F"), Color.Parse("#FF8A80")));
        }
        else
        {
            SukiTheme.GetInstance().ChangeColorTheme(new SukiColorTheme("Red",
                Color.Parse("#D03A2F"), Color.Parse("#B71C1C")));
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!_viewModel.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (Design.IsDesignMode) return;

        PropertyChanged -= OnWindowPropertyChanged;
        SideMenu.PropertyChanged -= OnSideMenuPropertyChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.AppSettings.Sync.PropertyChanged -= OnSyncSettingsPropertyChanged;
        _viewModel.AudioSettings.OnDeviceChanged -= AudioSettings_OnDeviceChanged;
        if (_wizardSubscribed)
        {
            _viewModel.RequestShowWizard -= OnRequestShowWizard;
            _wizardSubscribed = false;
        }

        if (Avalonia.Application.Current != null)
        {
            Avalonia.Application.Current.ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        }
    }

    private Task ShowWizardAsync()
    {
        var tcs = new TaskCompletionSource();
        var vm = Program.Host.Services.GetRequiredService<WizardViewModel>();
        vm.StepIndex = 0;

        void CloseHandler()
        {
            vm.OnRequestClose -= CloseHandler;
            Dispatcher.UIThread.Post(() =>
            {
                _viewModel.DialogManager.DismissDialog();
                tcs.TrySetResult();
            });
        }

        vm.OnRequestClose += CloseHandler;

        _viewModel.DialogManager.CreateDialog()
            .WithContent(new WizardDialogView { DataContext = vm })
            .TryShow();

        return tcs.Task;
    }

    private void InitializeStartupLogic()
    {
        _skinManager.Start();

        if (_viewModel.AppSettings.Logging.EnableErrorReporting == null)
        {
            _viewModel.MainToastManager.CreateToast()
                .WithTitle(SR.MainWindow_ErrorReporting_Title)
                .WithContent(SR.MainWindow_ErrorReporting_Content)
                .WithActionButton(SR.Common_No, _ =>
                {
                    _viewModel.AppSettings.Logging.EnableErrorReporting = false;
                    _viewModel.AppSettings.Save();
                }, true, SukiButtonStyles.Basic)
                .WithActionButton(SR.Common_Yes, _ =>
                {
                    _viewModel.AppSettings.Logging.EnableErrorReporting = true;
                    _viewModel.AppSettings.Save();
                }, true)
                .Queue();
        }

        var updateService = _viewModel.UpdateService;
        updateService.CheckUpdateCallback = (res) =>
        {
            if (res == true)
            {
                ShowUpdateToast(updateService);
            }
            else
            {
                _viewModel.MainToastManager.CreateSimpleInfoToast()
                    .WithTitle(SR.Settings_CheckForUpdates)
                    .WithContent(SR.MainWindow_UpdateLatest_Content)
                    .Queue();
            }
        };
        _ = Task.Run(async () =>
        {
            var result = await updateService.CheckUpdateAsync();
            if (result == true)
            {
                if (_viewModel.AppSettings.Update.SkipVersion != updateService.NewRelease?.TagName)
                {
                    Dispatcher.UIThread.Post(() => ShowUpdateToast(updateService));
                }
            }

            result = await updateService.CheckRulesUpdateAsync();
            if (result == true)
            {
                await updateService.UpdateRulesAsync();
                Dispatcher.UIThread.Post(() =>
                {
                    _viewModel.MainToastManager.CreateSimpleInfoToast()
                        .WithTitle(SR.MainWindow_RulesUpdated_Title)
                        .WithContent(SR.MainWindow_RulesUpdated_Content)
                        .Queue();
                });
            }
        });

        _viewModel.AudioSettings.OnDeviceChanged += AudioSettings_OnDeviceChanged;
        _ = Dispatcher.UIThread.InvokeAsync(async () =>
        {
            await Task.Delay(200);
            await _viewModel.AudioSettings.InitializeDevice();
            if (_viewModel.AudioSettings.DeviceErrorMessage != null)
            {
                _viewModel.MainToastManager.CreateToast()
                    .WithTitle(SR.MainWindow_DeviceInitFailed_Title)
                    .WithContent(_viewModel.AudioSettings.DeviceErrorMessage)
                    .OfType(NotificationType.Error)
                    .Dismiss().After(TimeSpan.FromSeconds(8))
                    .Dismiss().ByClicking()
                    .Queue();
            }
        });
    }
}
