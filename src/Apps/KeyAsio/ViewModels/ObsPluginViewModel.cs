using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls.Notifications;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeyAsio.Application.Localization;
using KeyAsio.Lang;
using KeyAsio.Services;
using Microsoft.Extensions.Logging;
using SukiUI.Toasts;

namespace KeyAsio.ViewModels;

public sealed partial class ObsPluginViewModel : ObservableObject, IDisposable
{
    private readonly ObsPluginInstaller _installer;
    private readonly ISukiToastManager? _toastManager;
    private readonly LanguageManager? _languageManager;
    private readonly ILogger<ObsPluginViewModel>? _logger;
    private readonly PropertyChangedEventHandler? _languageHandler;
    private bool _disposed;

    public ObsPluginViewModel(
        ObsPluginInstaller installer,
        ISukiToastManager? toastManager = null,
        LanguageManager? languageManager = null,
        ILogger<ObsPluginViewModel>? logger = null)
    {
        _installer = installer;
        _toastManager = toastManager;
        _languageManager = languageManager;
        _logger = logger;

        if (_languageManager != null)
        {
            _languageHandler = (_, args) =>
            {
                if (args.PropertyName == nameof(LanguageManager.SelectedLanguageItem))
                {
                    RefreshStatus();
                }
            };
            _languageManager.PropertyChanged += _languageHandler;
        }

        RefreshStatus();
    }

    [ObservableProperty]
    public partial ObsPluginInstallStatus Status { get; set; }

    public bool IsInstalled => Status is ObsPluginInstallStatus.Installed or ObsPluginInstallStatus.UpdateAvailable;

    public bool CanInstallOrUpdate => Status is ObsPluginInstallStatus.NotInstalled or ObsPluginInstallStatus.UpdateAvailable;

    public string StatusText => Status switch
    {
        ObsPluginInstallStatus.Installed => SR.Settings_ObsPlugin_Status_Installed,
        ObsPluginInstallStatus.UpdateAvailable => SR.Settings_ObsPlugin_Status_UpdateAvailable,
        ObsPluginInstallStatus.NotInstalled => SR.Settings_ObsPlugin_Status_NotInstalled,
        _ => SR.Settings_ObsPlugin_Status_NotBundled
    };

    public string ActionText => Status switch
    {
        ObsPluginInstallStatus.UpdateAvailable => SR.Settings_ObsPlugin_Update,
        _ => SR.Settings_ObsPlugin_Install
    };

    partial void OnStatusChanged(ObsPluginInstallStatus value)
    {
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(CanInstallOrUpdate));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ActionText));
    }

    public void RefreshStatus()
    {
        Status = _installer.GetStatus();
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ActionText));
    }

    [RelayCommand]
    private void InstallOrUpdate()
    {
        var result = _installer.Install();
        RefreshStatus();

        if (result.IsSuccess)
        {
            ShowToast(NotificationType.Success, SR.Settings_ObsPlugin_Title, SR.Settings_ObsPlugin_InstallSuccess);
            return;
        }

        _logger?.LogWarning("Failed to install OBS plugin: {Kind} {Message}", result.ErrorKind, result.ErrorMessage);
        ShowToast(NotificationType.Error, SR.Settings_ObsPlugin_InstallFailed_Title, FormatError(result));
    }

    [RelayCommand]
    private void Uninstall()
    {
        var result = _installer.Uninstall();
        RefreshStatus();

        if (result.IsSuccess)
        {
            ShowToast(NotificationType.Success, SR.Settings_ObsPlugin_Title, SR.Settings_ObsPlugin_UninstallSuccess);
            return;
        }

        _logger?.LogWarning("Failed to uninstall OBS plugin: {Kind} {Message}", result.ErrorKind, result.ErrorMessage);
        ShowToast(NotificationType.Error, SR.Settings_ObsPlugin_UninstallFailed_Title, FormatError(result));
    }

    [RelayCommand]
    private void OpenPluginFolder()
    {
        var root = ObsPluginInstaller.GetDefaultInstallRoot();
        if (!Directory.Exists(root))
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to open OBS plugin folder: {Path}", root);
        }
    }

    private static string FormatError(ObsPluginOperationResult result) => result.ErrorKind switch
    {
        ObsPluginErrorKind.FileLocked => SR.Settings_ObsPlugin_Error_FileLocked,
        ObsPluginErrorKind.PermissionDenied => SR.Settings_ObsPlugin_Error_PermissionDenied,
        ObsPluginErrorKind.NotBundled => SR.Settings_ObsPlugin_Status_NotBundled,
        _ => result.ErrorMessage ?? SR.Settings_ObsPlugin_Error_Unknown
    };

    private void ShowToast(NotificationType type, string title, string content)
    {
        _toastManager?.CreateToast()
            .OfType(type)
            .WithTitle(title)
            .WithContent(content)
            .Dismiss().After(TimeSpan.FromSeconds(5))
            .Queue();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_languageManager != null && _languageHandler != null)
        {
            _languageManager.PropertyChanged -= _languageHandler;
        }
    }
}
