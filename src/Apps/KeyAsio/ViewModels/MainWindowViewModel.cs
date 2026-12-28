using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeyAsio.Lang;
using KeyAsio.Secrets;
using KeyAsio.Services;
using KeyAsio.Configuration;
using KeyAsio.Configuration.Models;
using KeyAsio.Application.Localization;
using KeyAsio.Application.Models;
using KeyAsio.Sync;
using KeyAsio.ViewModels.Dialogs;
using KeyAsio.Views.Dialogs;
using Microsoft.Extensions.Logging;
using SukiUI.Dialogs;
using SukiUI.Toasts;

namespace KeyAsio.ViewModels;

public enum AppPage
{
    Dashboard,
    SyncMode,
    AudioEngine,
    Settings,
    About
}

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public event Action? RequestShowWizard;

    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly PresetManager _presetManager;
    private readonly PresetSelectionDialogViewModel _presetSelectionDialog;
    private readonly ILauncherService _launcherService;
    private readonly IStorageDialogService _storageDialogService;
    private readonly PropertyChangedEventHandler _languageManagerPropertyChangedHandler;
    private bool _isNavigating;
    private bool _disposed;

    public MainWindowViewModel()
    {
        if (!Design.IsDesignMode)
        {
            throw new NotSupportedException();
        }

        _launcherService = AvaloniaLauncherService.Default;
        _storageDialogService = AvaloniaStorageDialogService.Default;

        DialogManager = new SukiDialogManager();
        MainToastManager = new SukiToastManager();
        AppSettings = new AppSettings();
        AudioSettings = new AudioSettingsViewModel();
        Shared = new ApplicationState(AppSettings);
        SyncSession = new SyncSessionContext(AppSettings);
        SyncDisplay = new SyncDisplayViewModel(SyncSession);
        About = new AboutPageViewModel(_launcherService);

        KeyBinding = new KeyBindingViewModel(null!, DialogManager, AppSettings, null!);

        LanguageManager = new LanguageManager(null!);
        _presetManager = new PresetManager(AppSettings);
        _presetSelectionDialog = null!;
        ObsPlugin = new ObsPluginViewModel(new ObsPluginInstaller());

        UpdateService = null!;
        _logger = null!;
        IsVerified = VerifyUtils.IsOfficialBuildUnsafe();
#if DEBUG
        IsDevelopment = true;
#endif

        _languageManagerPropertyChangedHandler = (_, args) =>
        {
            if (args.PropertyName == nameof(LanguageManager.SelectedLanguageItem))
            {
                OnPropertyChanged(nameof(WindowTitle));
            }
        };
        LanguageManager.PropertyChanged += _languageManagerPropertyChangedHandler;
    }

    public MainWindowViewModel(ILogger<MainWindowViewModel> logger,
        AppSettings appSettings,
        UpdateService updateService,
        AudioSettingsViewModel audioSettingsViewModel,
        ApplicationState sharedViewModel,
        SyncSessionContext syncSession,
        KeyBindingViewModel keyBindingViewModel,
        ISukiDialogManager dialogManager,
        ISukiToastManager toastManager,
        LanguageManager languageManager,
        PresetManager presetManager,
        PresetSelectionDialogViewModel presetSelectionDialog,
        ILauncherService? launcherService = null,
        IStorageDialogService? storageDialogService = null,
        ObsPluginViewModel? obsPluginViewModel = null)
    {
        _launcherService = launcherService ?? AvaloniaLauncherService.Default;
        _storageDialogService = storageDialogService ?? AvaloniaStorageDialogService.Default;

        AppSettings = appSettings;
        UpdateService = updateService;
        _logger = logger;
        AudioSettings = audioSettingsViewModel;
        Shared = sharedViewModel;
        SyncSession = syncSession;
        SyncDisplay = new SyncDisplayViewModel(SyncSession);
        About = new AboutPageViewModel(_launcherService);

        DialogManager = dialogManager;
        MainToastManager = toastManager;
        AudioSettings.ToastManager = MainToastManager;

        KeyBinding = keyBindingViewModel;

        LanguageManager = languageManager;
        _presetManager = presetManager;
        _presetSelectionDialog = presetSelectionDialog;
        ObsPlugin = obsPluginViewModel ?? new ObsPluginViewModel(new ObsPluginInstaller(), toastManager, languageManager);
        IsVerified = VerifyUtils.IsOfficialBuildUnsafe();
#if DEBUG
        IsDevelopment = true;
#endif

        _languageManagerPropertyChangedHandler = (_, args) =>
        {
            if (args.PropertyName == nameof(LanguageManager.SelectedLanguageItem))
            {
                OnPropertyChanged(nameof(WindowTitle));
            }
        };
        LanguageManager.PropertyChanged += _languageManagerPropertyChangedHandler;
    }

    public LanguageManager LanguageManager { get; }
    public ISukiDialogManager DialogManager { get; }
    public ISukiToastManager MainToastManager { get; }
    public AppSettings AppSettings { get; }
    public UpdateService UpdateService { get; }
    public AudioSettingsViewModel AudioSettings { get; }
    public ApplicationState Shared { get; }
    public SyncSessionContext SyncSession { get; }
    public SyncDisplayViewModel SyncDisplay { get; }
    public KeyBindingViewModel KeyBinding { get; }
    public ObsPluginViewModel ObsPlugin { get; }
    public AboutPageViewModel About { get; }
    public bool IsDevelopment { get; }

    public string WindowTitle =>
        (!IsVerified || IsDevelopment)
            ? $"{SR.App_Title} (Development Build)"
            : SR.App_Title;

    public SliderTailPlaybackBehavior[] SliderTailBehaviors { get; } = Enum.GetValues<SliderTailPlaybackBehavior>();
    public UpdateChannel[] UpdateChannels { get; } = Enum.GetValues<UpdateChannel>();
    public AppTheme[] AvailableThemes { get; } = Enum.GetValues<AppTheme>();

    [ObservableProperty]
    public partial AppPage SelectedPage { get; set; } = AppPage.Dashboard;

    [ObservableProperty]
    public partial bool IsVerified { get; set; }

    partial void OnIsVerifiedChanged(bool value)
    {
        OnPropertyChanged(nameof(WindowTitle));
    }

    [ObservableProperty]
    public partial bool IsExiting { get; set; }

    [ObservableProperty]
    public partial int Hue { get; set; } = 150;

    [RelayCommand]
    public void OpenPresetSelection()
    {
        DialogManager.CreateDialog()
            .WithTitle(SR.Preset_SelectionTitle)
            .WithContent(new PresetSelectionDialog { DataContext = _presetSelectionDialog })
            .TryShow();
    }

    [RelayCommand]
    public void ShowMainWindow()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow?.Show();
            desktop.MainWindow?.Activate();
            desktop.MainWindow?.Focus();
        }
    }

    [RelayCommand]
    public void ExitApplication()
    {
        IsExiting = true;
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    [RelayCommand]
    public void NavigateToSettings()
    {
        NavigateTo(AppPage.Settings);
    }

    [RelayCommand]
    public void NavigateToAudioEngine()
    {
        NavigateTo(AppPage.AudioEngine);
    }

    [RelayCommand]
    private async Task BrowseOsuFolderAsync()
    {
        try
        {
            var path = await _storageDialogService.OpenFolderAsync(SR.Settings_SelectOsuFolder_Title);
            if (!string.IsNullOrWhiteSpace(path))
            {
                AppSettings.Paths.OsuFolderPath = path;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to open osu! folder selection dialog.");
        }
    }

    [RelayCommand]
    public void ShowDeviceError()
    {
        if (AudioSettings.DeviceErrorMessage == null) return;

        DialogManager.CreateDialog()
            .WithTitle(SR.MainWindow_DeviceFault_Title)
            .WithContent(new ScrollViewer
            {
                Content = new SelectableTextBlock
                {
                    Text = AudioSettings.DeviceFullErrorMessage ?? AudioSettings.DeviceErrorMessage,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new FontFamily("Consolas, Menlo, Monospace")
                },
                MaxHeight = 300
            })
            .WithActionButton(SR.Common_OK, _ => { }, true)
            .TryShow();
    }

    [RelayCommand]
    public void OpenUrl(string url) => _ = LaunchUrlSafeAsync(url);

    private async Task LaunchUrlSafeAsync(string url)
    {
        try
        {
            await _launcherService.LaunchUrlAsync(url);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to open URL: {Url}", url);
        }
    }

    [RelayCommand]
    public void OpenWizard()
    {
        RequestShowWizard?.Invoke();
    }

    partial void OnSelectedPageChanged(AppPage oldValue, AppPage newValue)
    {
        if (_isNavigating) return;

        if (!AudioSettings.HasUnsavedAudioChanges || oldValue != AppPage.AudioEngine || newValue == oldValue) return;
        _isNavigating = true;
        SelectedPage = oldValue;
        _isNavigating = false;

        DialogManager.CreateDialog()
            .WithTitle(SR.MainWindow_UnsavedChanges_Title)
            .WithContent(SR.MainWindow_UnsavedChanges_Content)
            .OfType(NotificationType.Warning)
            .WithActionButton(SR.Common_Save, async _ =>
            {
                try
                {
                    await AudioSettings.ApplyAudioSettings();
                    if (!AudioSettings.HasUnsavedAudioChanges)
                    {
                        NavigateTo(newValue);
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to save audio settings before navigation.");
                }
            }, true, classes: "")
            .WithActionButton(SR.Common_DontSave, _ =>
            {
                AudioSettings.DiscardAudioSettings();
                NavigateTo(newValue);
            }, true, classes: "")
            .WithActionButton(SR.Common_Cancel, _ => { NavigateTo(oldValue); }, true)
            .TryShow();
    }

    private void NavigateTo(AppPage page)
    {
        _isNavigating = true;
        SelectedPage = page;
        _isNavigating = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        LanguageManager.PropertyChanged -= _languageManagerPropertyChangedHandler;
        ObsPlugin.Dispose();
        SyncDisplay.Dispose();

        GC.SuppressFinalize(this);
    }
}
