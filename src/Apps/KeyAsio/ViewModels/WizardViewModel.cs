using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeyAsio.Lang;
using KeyAsio.Configuration;
using KeyAsio.Application.Services;
using KeyAsio.Application.Utils;
using KeyAsio.Common;
using KeyAsio.Services;
using KeyAsio.ViewModels.Dialogs;

namespace KeyAsio.ViewModels;

public partial class WizardViewModel : ViewModelBase
{
    private readonly SkinManager _skinManager;
    private readonly IStorageDialogService _storageDialogService;
    private readonly bool _isSkinManagerStarted;

    private CancellationTokenSource? _scanCts;

    public WizardViewModel()
    {
        if (!Design.IsDesignMode)
            throw new InvalidOperationException("This constructor is only for design-time purposes.");
        Steps =
        [
            SR.Wizard_Title, // Welcome
            SR.Wizard_Config_Title, // Configuration
            SR.Wizard_Privacy_Title
        ];
        _skinManager = null!;
        _storageDialogService = null!;
        WizardAudioConfigViewModel = null!;
        PresetSelectionViewModel = null!;
        AppSettings = null!;
    }

    public WizardViewModel(AppSettings appSettings,
        WizardAudioConfigViewModel wizardAudioConfigViewModel,
        PresetSelectionDialogViewModel presetSelectionDialogViewModel,
        SkinManager skinManager,
        IStorageDialogService? storageDialogService = null)
    {
        AppSettings = appSettings;
        _skinManager = skinManager;
        _storageDialogService = storageDialogService ?? AvaloniaStorageDialogService.Default;
        WizardAudioConfigViewModel = wizardAudioConfigViewModel;

        Steps =
        [
            SR.Wizard_Title, // Welcome
            SR.Preset_SelectionTitle, // Preset
            SR.Wizard_Game_Title, // Game Integration
            SR.Wizard_Config_Title, // Audio Configuration
            SR.Wizard_Privacy_Title
        ];

        PresetSelectionViewModel = presetSelectionDialogViewModel;
        PresetSelectionViewModel.DismissOnSelect = false;
        PresetSelectionViewModel.ShowCloseButton = false;
        PresetSelectionViewModel.OnPresetApplied += () => { PresetAppliedMessage = SR.Wizard_PresetApplied; };

        if (!string.IsNullOrWhiteSpace(AppSettings.Paths.OsuFolderPath))
        {
            OsuScanStatus = string.Format(SR.Wizard_Game_PathDetected, AppSettings.Paths.OsuFolderPath);
        }

        // Listen to child VM changes if needed, e.g. to re-evaluate NextCommand
        WizardAudioConfigViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ViewModels.WizardAudioConfigViewModel.IsAudioConfigFinished)
                or nameof(ViewModels.WizardAudioConfigViewModel.CanGoForward))
            {
                NextCommand.NotifyCanExecuteChanged();
            }
            else if (e.PropertyName == nameof(ViewModels.WizardAudioConfigViewModel.CurrentAudioSubStep))
            {
                UpdateNavigationState();
                NextCommand.NotifyCanExecuteChanged();
            }
            else if (e.PropertyName == nameof(ViewModels.WizardAudioConfigViewModel.ValidationSuccess))
            {
                UpdateNavigationState();
                NextCommand.NotifyCanExecuteChanged();
            }
        };
        _isSkinManagerStarted = _skinManager.IsStarted;
        if (_isSkinManagerStarted) _skinManager.Stop();
    }

    public AppSettings AppSettings { get; }
    public WizardAudioConfigViewModel WizardAudioConfigViewModel { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    public partial int StepIndex { get; set; }

    public bool CanGoPrevious => StepIndex > 0;

    [ObservableProperty]
    public partial ObservableCollection<string> Steps { get; set; }

    // Privacy
    [ObservableProperty]
    public partial bool EnableCrashReport { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableUpdates { get; set; } = true;

    [ObservableProperty]
    public partial PresetSelectionDialogViewModel? PresetSelectionViewModel { get; set; }

    [ObservableProperty]
    public partial string PresetAppliedMessage { get; set; } = "";

    [ObservableProperty]
    public partial string OsuScanStatus { get; set; } = SR.Wizard_Game_Scanning;

    [ObservableProperty]
    public partial string PreviousButtonText { get; set; } = SRKeys.Wizard_Previous;

    [ObservableProperty]
    public partial string NextButtonText { get; set; } = SRKeys.Wizard_Next;

    [RelayCommand]
    private async Task BrowseOsuExecutable()
    {
        var filePath = await _storageDialogService.OpenFileAsync(
            SR.Wizard_Game_SelectExecutable_Title,
            SR.Wizard_Game_ExecutableFilterName,
            ["osu!.exe"],
            ["application/vnd.microsoft.portable-executable"]);

        if (!string.IsNullOrEmpty(filePath))
        {
            var folder = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(folder))
            {
                AppSettings.Paths.OsuFolderPath = folder;
                OsuScanStatus = string.Format(SR.Wizard_Game_PathSelected, folder);
                NextCommand.NotifyCanExecuteChanged();
            }
        }
    }

    partial void OnStepIndexChanged(int value)
    {
        UpdateNavigationState();
        NextCommand.NotifyCanExecuteChanged();

        if (value == 2)
        {
            StartOsuScanning();
        }
        else
        {
            StopOsuScanning();
        }
    }

    private void StopOsuScanning()
    {
        var cts = Interlocked.Exchange(ref _scanCts, null);
        if (cts is null) return;
        try
        {
            cts.Cancel();
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void StartOsuScanning()
    {
        StopOsuScanning();
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        _ = ScanLoop(cts.Token);
    }

    private async Task ScanLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var runningPath = OsuLocator.FindFromRunningProcess();
                if (runningPath != null)
                {
                    if (AppSettings.Paths.OsuFolderPath != runningPath)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            AppSettings.Paths.OsuFolderPath = runningPath;
                            OsuScanStatus = string.Format(SR.Wizard_Game_PathDetected, runningPath);
                            NextCommand.NotifyCanExecuteChanged();
                        });
                    }
                }
                else if (string.IsNullOrWhiteSpace(AppSettings.Paths.OsuFolderPath) && OperatingSystem.IsWindows())
                {
                    var regPath = OsuLocator.FindFromRegistry();
                    if (regPath != null)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            AppSettings.Paths.OsuFolderPath = regPath;
                            OsuScanStatus = string.Format(SR.Wizard_Game_PathDetected, regPath);
                            NextCommand.NotifyCanExecuteChanged();
                        });
                    }
                }
            }
            catch
            {
                // Ignore errors during scan
            }

            try
            {
                await Task.Delay(3000, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void UpdateNavigationState()
    {
        var prevText = SRKeys.Wizard_Previous;
        var nextText = SRKeys.Wizard_Next;

        if (StepIndex == 3)
        {
            if (WizardAudioConfigViewModel.CurrentAudioSubStep == AudioSubStep.Configuration)
            {
                prevText = SRKeys.Wizard_BackToSelection;
                nextText = WizardAudioConfigViewModel.SelectedMode == WizardMode.Hardware
                    ? SRKeys.Wizard_Audio_CreateAndTest
                    : SRKeys.Wizard_ApplyAndTest;
            }
            else if (WizardAudioConfigViewModel.CurrentAudioSubStep is AudioSubStep.ConcurrencyCheck
                     or AudioSubStep.AlternativeDeviceCheck
                     or AudioSubStep.SoftwareMixRequired)
            {
                prevText = SRKeys.Wizard_Audio_ReselectDevice;
            }
            else if (WizardAudioConfigViewModel.CurrentAudioSubStep == AudioSubStep.Validation)
            {
                prevText = SRKeys.Wizard_BackToConfig;
                if (!WizardAudioConfigViewModel.ValidationSuccess)
                {
                    nextText = SRKeys.Wizard_Retry;
                }
            }
        }

        PreviousButtonText = prevText;
        NextButtonText = nextText;
    }

    public bool CanGoNext()
    {
        if (StepIndex == 2)
        {
            return !string.IsNullOrWhiteSpace(AppSettings.Paths.OsuFolderPath);
        }

        if (StepIndex == 3)
        {
            return WizardAudioConfigViewModel.CanGoForward;
        }

        return true;
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task Next()
    {
        if (StepIndex == 3)
        {
            if (await WizardAudioConfigViewModel.TryGoForwardAsync()) return;
        }

        if (StepIndex < Steps.Count - 1)
        {
            StepIndex++;
        }
        else
        {
            Finish();
        }
    }

    [RelayCommand]
    private async Task Previous()
    {
        if (StepIndex == 3)
        {
            if (await WizardAudioConfigViewModel.TryGoBackAsync())
            {
                return;
            }
        }

        if (StepIndex > 0)
        {
            StepIndex--;
        }
    }

    [RelayCommand]
    private void Skip()
    {
        Finish();
    }

    private void Finish()
    {
        StopOsuScanning();
        WizardAudioConfigViewModel.StopTestSound();

        // Save settings
        AppSettings.Logging.EnableErrorReporting = EnableCrashReport;
        // _appSettings.Update.EnableAutoUpdate = EnableUpdates; // TODO: will be added

        AppSettings.General.IsFirstRun = false;
        if (_isSkinManagerStarted) _skinManager.Start();
        // Trigger close window
        OnRequestClose?.Invoke();
    }

    public event Action? OnRequestClose;
}
