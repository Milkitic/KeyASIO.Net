using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeyAsio.Lang;
using KeyAsio.Services;
using KeyAsio.Utils;
using Microsoft.Extensions.Logging;
using Octokit;
using SukiUI.Dialogs;

namespace KeyAsio.ViewModels.Dialogs;

public partial class DownloadProgressViewModel(
    Release release,
    ISukiDialogManager dialogs,
    ILogger logger,
    Action skipVersion,
    ILauncherService? launcherService = null) : ObservableObject
{
    private readonly ILauncherService _launcherService = launcherService ?? AvaloniaLauncherService.Default;
    public string SkipVersionText => SR.Update_SkipVersion;
    public string ManualUpdateText => SR.Update_ManualUpdate;
    public string UpdateNowText => SR.Common_Update;
    public string CancelText => SR.Common_Cancel;
    public string LaterText => SR.Common_Later;
    public string Title => $"{(IsUpdateStarted ? SR.Update_UpdatingTitle : SR.Update_UpdateDetails)} {release.TagName}";
    public string ReleaseNotes => release.Body;
    public bool CanManualUpdate => !string.IsNullOrWhiteSpace(release.HtmlUrl);

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial double DownloadProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial bool IsUpdateStarted { get; set; }

    [RelayCommand]
    private void Cancel()
    {
        StartUpdateCommand.Cancel();
        dialogs.DismissDialog();
    }

    [RelayCommand]
    private async Task StartUpdate(CancellationToken cancellationToken)
    {
        IsUpdateStarted = true;
        StatusMessage = SR.Update_Initializing;
        ErrorMessage = null;
        DownloadProgress = 0;
        var progress = new Progress<(string Status, double Percent)>(update =>
        {
            StatusMessage = update.Status;
            DownloadProgress = update.Percent;
        });

        try
        {
            if (AppExtensions.CurrentDesktop?.MainWindow?.DataContext is not MainWindowViewModel mainWindow)
                throw new InvalidOperationException("The main window is unavailable.");
            await UpdateInstaller.InstallAsync(release, progress, cancellationToken);
            mainWindow.ExitApplication();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Update canceled");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Update failed");
            ErrorMessage = string.Format(SR.Update_Failed, exception.Message);
            IsUpdateStarted = false;
        }
    }

    [RelayCommand]
    private void SkipVersion()
    {
        skipVersion();
        dialogs.DismissDialog();
    }

    [RelayCommand]
    private async Task ManualUpdate()
    {
        if (!CanManualUpdate) return;
        try
        {
            var launched = await _launcherService.LaunchUrlAsync(release.HtmlUrl);
            if (!launched)
            {
                ErrorMessage = string.Format(SR.Update_Failed, release.HtmlUrl);
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = string.Format(SR.Update_Failed, exception.Message);
        }
    }
}
