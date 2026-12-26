using System.Collections.ObjectModel;
using Avalonia.Controls.Notifications;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Lang;
using KeyAsio.Services;
using SukiUI.Toasts;

namespace KeyAsio.ViewModels;

public enum WizardMode
{
    NotSelected,
    Hardware,
    Software
}

public enum AudioSubStep
{
    Selection,
    Configuration,
    ConcurrencyCheck,
    AlternativeDeviceCheck,
    SoftwareMixRequired,
    Validation
}

public partial class WizardAudioConfigViewModel : ViewModelBase
{
    private readonly IAudioDeviceManager _audioDeviceManager;
    private readonly IAudioDeviceOperationCoordinator _deviceOperations;
    private readonly IWizardTestSoundService _testSoundService;
    private readonly ISukiToastManager _toastManager;
    private readonly AppSettings _appSettings;
    private readonly ILauncherService _launcherService;
    private IReadOnlyList<DeviceDescription> _allAudioDevices = [];

    public WizardAudioConfigViewModel(
        IAudioDeviceManager audioDeviceManager,
        IAudioDeviceOperationCoordinator deviceOperations,
        ISukiToastManager toastManager,
        AppSettings appSettings,
        IWizardTestSoundService testSoundService,
        ILauncherService? launcherService = null)
    {
        _audioDeviceManager = audioDeviceManager;
        _deviceOperations = deviceOperations;
        _testSoundService = testSoundService;
        _toastManager = toastManager;
        _appSettings = appSettings;
        _launcherService = launcherService ?? AvaloniaLauncherService.Default;

        AvailableDriverTypes = [WavePlayerType.ASIO, WavePlayerType.WASAPI];
        SelectedDriverType = WavePlayerType.ASIO;

        _ = LoadDevicesAsync();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHardwareConfig))]
    [NotifyPropertyChangedFor(nameof(IsSoftwareConfig))]
    [NotifyPropertyChangedFor(nameof(IsHardwareMode))]
    [NotifyPropertyChangedFor(nameof(CanGoForward))]
    public partial WizardMode SelectedMode { get; set; } = WizardMode.NotSelected;

    // Config Page
    [ObservableProperty]
    public partial ObservableCollection<WavePlayerType> AvailableDriverTypes { get; set; }

    [ObservableProperty]
    public partial WavePlayerType SelectedDriverType { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<DeviceDescription> AvailableAudioDevices { get; set; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoForward))]
    public partial DeviceDescription? SelectedAudioDevice { get; set; }

    // Software mixing
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoForward))]
    public partial bool IsVirtualDriverDetected { get; set; }

    // Audio Config Sub-stepper
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectionMode))]
    [NotifyPropertyChangedFor(nameof(IsHardwareConfig))]
    [NotifyPropertyChangedFor(nameof(IsSoftwareConfig))]
    [NotifyPropertyChangedFor(nameof(IsConcurrencyCheck))]
    [NotifyPropertyChangedFor(nameof(IsAlternativeDeviceCheck))]
    [NotifyPropertyChangedFor(nameof(IsSoftwareMixRequired))]
    [NotifyPropertyChangedFor(nameof(IsValidationStep))]
    [NotifyPropertyChangedFor(nameof(CanGoForward))]
    public partial AudioSubStep CurrentAudioSubStep { get; set; } = AudioSubStep.Selection;

    public bool IsSelectionMode => CurrentAudioSubStep == AudioSubStep.Selection;

    public bool IsHardwareConfig =>
        CurrentAudioSubStep == AudioSubStep.Configuration && SelectedMode == WizardMode.Hardware;

    public bool IsSoftwareConfig =>
        CurrentAudioSubStep == AudioSubStep.Configuration && SelectedMode == WizardMode.Software;

    public bool IsConcurrencyCheck => CurrentAudioSubStep == AudioSubStep.ConcurrencyCheck;

    public bool IsAlternativeDeviceCheck => CurrentAudioSubStep == AudioSubStep.AlternativeDeviceCheck;

    public bool IsSoftwareMixRequired => CurrentAudioSubStep == AudioSubStep.SoftwareMixRequired;

    public bool IsHardwareMode => SelectedMode == WizardMode.Hardware;

    public bool IsValidationStep => CurrentAudioSubStep == AudioSubStep.Validation;

    [ObservableProperty]
    public partial bool IsAudioConfigFinished { get; set; }

    [ObservableProperty]
    public partial string HardwareDriverWarning { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowHardwareDriverWarning { get; set; }

    [ObservableProperty]
    public partial bool IsValidationRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoForward))]
    public partial bool ValidationSuccess { get; set; }

    [ObservableProperty]
    public partial string ValidationMessage { get; set; } = "";

    [ObservableProperty]
    public partial string ValidationInstruction { get; set; } =
        SR.Wizard_Audio_ValidationInstruction_Default;

    [ObservableProperty]
    public partial string SoftwareMixRequiredMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool HasAlternativeGameDevices { get; set; }

    [ObservableProperty]
    public partial bool IsConcurrencyTestSoundPlaying { get; set; }

    public async Task<bool> TryGoBackAsync()
    {
        if (CurrentAudioSubStep == AudioSubStep.Configuration)
        {
            await BackToSelection();
            return true;
        }

        if (CurrentAudioSubStep is AudioSubStep.ConcurrencyCheck
            or AudioSubStep.AlternativeDeviceCheck
            or AudioSubStep.SoftwareMixRequired
            or AudioSubStep.Validation)
        {
            await ReturnToConfigurationAsync();
            return true;
        }

        return false;
    }

    public async Task<bool> TryGoForwardAsync()
    {
        if (CurrentAudioSubStep == AudioSubStep.Configuration)
        {
            await ApplyAndTestConfig();
            return true;
        }

        if (CurrentAudioSubStep == AudioSubStep.Validation)
        {
            if (ValidationSuccess)
            {
                // Allow proceeding to next main step
                return false;
            }
            else
            {
                // Retry
                await ApplyAndTestConfig();
                return true;
            }
        }

        return false;
    }

    public bool CanGoForward
    {
        get
        {
            if (IsSelectionMode) return false;
            if (IsHardwareConfig) return SelectedAudioDevice != null;
            if (IsSoftwareConfig) return SelectedAudioDevice != null;
            if (IsValidationStep) return true; // Can always retry or proceed if success
            return false;
        }
    }

    public void StopTestSound()
    {
        _testSoundService.Stop();
        IsConcurrencyTestSoundPlaying = false;
    }

    [ObservableProperty]
    public partial bool ShowVirtualDriverWarning { get; set; }

    [ObservableProperty]
    public partial string? VirtualDriverWarning { get; set; }

    [RelayCommand]
    private void SelectMode(WizardMode mode)
    {
        StopTestSound();
        SelectedMode = mode;
        if (mode == WizardMode.Hardware)
        {
            _appSettings.Sync.EnableMixSync = false;
            SelectedDriverType = WavePlayerType.ASIO;
            UpdateDeviceList(_allAudioDevices);
        }
        else if (mode == WizardMode.Software)
        {
            _appSettings.Sync.EnableMixSync = true;
            CheckVirtualDriver();
            SelectedDriverType = WavePlayerType.WASAPI;
            UpdateDeviceList(_allAudioDevices);
        }

        CurrentAudioSubStep = AudioSubStep.Configuration;
    }

    [RelayCommand]
    private async Task BackToSelection()
    {
        StopTestSound();
        SelectedMode = WizardMode.NotSelected;
        CurrentAudioSubStep = AudioSubStep.Selection;
        IsAudioConfigFinished = false;
        ValidationSuccess = false;
        await _deviceOperations.DeactivateAsync();
    }

    [RelayCommand]
    private async Task ApplyAndTestConfig()
    {
        StopTestSound();
        CurrentAudioSubStep = AudioSubStep.Validation;
        IsValidationRunning = true;
        ValidationMessage = SR.Wizard_Audio_InitializingEngine;
        ValidationSuccess = false;

        if (SelectedAudioDevice is null)
        {
            ValidationMessage = SR.Wizard_Audio_SelectDeviceRequired;
            IsValidationRunning = false;
            return;
        }

        var result = await _deviceOperations.ApplyAsync(SelectedAudioDevice, _appSettings.Audio.SampleRate);
        if (result.IsSuccess)
        {
            if (SelectedMode == WizardMode.Hardware)
            {
                try
                {
                    _testSoundService.Start();
                    IsConcurrencyTestSoundPlaying = true;
                    CurrentAudioSubStep = AudioSubStep.ConcurrencyCheck;
                    ValidationMessage = SR.Wizard_Audio_ExclusiveDeviceReady;
                }
                catch (Exception exception)
                {
                    ValidationSuccess = false;
                    ValidationMessage = string.Format(SR.Wizard_Audio_TestSoundFailed, exception.Message);
                }
            }
            else
            {
                ValidationSuccess = true;
                IsAudioConfigFinished = true;
                ValidationMessage = SR.Wizard_Audio_ConfigSuccess;
                ValidationInstruction = SR.Wizard_Audio_ValidationInstruction_Software;
            }
        }
        else
        {
            ValidationSuccess = false;
            ValidationMessage = string.Format(SR.Wizard_Audio_InitFailed,
                result.Error?.Message ?? SR.Wizard_Audio_UnknownError);
            IsAudioConfigFinished = false;
        }

        IsValidationRunning = false;
    }

    [RelayCommand]
    private void ConfirmSameDeviceAudio()
    {
        CompleteHardwareRouting(
            SR.Wizard_Audio_DeviceConfigured,
            SR.Wizard_Audio_ValidationInstruction_SameDevice);
    }

    [RelayCommand]
    private async Task ReportSameDeviceSilent()
    {
        if (HasAlternativeGameDevices)
        {
            CurrentAudioSubStep = AudioSubStep.AlternativeDeviceCheck;
            return;
        }

        await RequireSoftwareMixAsync(SR.Wizard_Audio_SingleDeviceNoShare);
    }

    [RelayCommand]
    private void ConfirmAlternativeDeviceAudio()
    {
        CompleteHardwareRouting(
            SR.Wizard_Audio_DeviceConfigured,
            SR.Wizard_Audio_ValidationInstruction_AltDevice);
    }

    [RelayCommand]
    private async Task ReportNoAlternativeDevice()
    {
        await RequireSoftwareMixAsync(SR.Wizard_Audio_NoAlternativeDevice);
    }

    [RelayCommand]
    private async Task RetryHardwareSetup()
    {
        await ReturnToConfigurationAsync();
    }

    [RelayCommand]
    private async Task SwitchToSoftwareMix()
    {
        StopTestSound();
        await _deviceOperations.DeactivateAsync();

        SelectedMode = WizardMode.Software;
        _appSettings.Sync.EnableMixSync = true;
        SelectedDriverType = WavePlayerType.WASAPI;
        UpdateDeviceList(_allAudioDevices);
        CheckVirtualDriver();
        CurrentAudioSubStep = AudioSubStep.Configuration;
    }

    private void CompleteHardwareRouting(string title, string instruction)
    {
        StopTestSound();
        ValidationSuccess = true;
        IsAudioConfigFinished = true;
        ValidationMessage = title;
        ValidationInstruction = instruction;
        CurrentAudioSubStep = AudioSubStep.Validation;
    }

    private async Task RequireSoftwareMixAsync(string message)
    {
        StopTestSound();
        await _deviceOperations.DeactivateAsync();
        SoftwareMixRequiredMessage = message;
        ValidationSuccess = false;
        IsAudioConfigFinished = false;
        CurrentAudioSubStep = AudioSubStep.SoftwareMixRequired;
    }

    private async Task ReturnToConfigurationAsync()
    {
        StopTestSound();
        IsValidationRunning = false;
        ValidationSuccess = false;
        IsAudioConfigFinished = false;
        await _deviceOperations.DeactivateAsync();
        CurrentAudioSubStep = AudioSubStep.Configuration;
    }

    [RelayCommand]
    private async Task DownloadVirtualDriver()
    {
        try
        {
            const string url = "https://vb-audio.com/Cable/";
            var launched = await _launcherService.LaunchUrlAsync(url);
            if (!launched)
            {
                _toastManager.CreateToast()
                    .WithTitle(SR.Wizard_Audio_OpenLinkFailed_Title)
                    .WithContent(url)
                    .OfType(NotificationType.Error)
                    .Queue();
            }
        }
        catch (Exception ex)
        {
            _toastManager.CreateToast()
                .WithTitle(SR.Wizard_Audio_OpenLinkFailed_Title)
                .WithContent(ex.Message)
                .OfType(NotificationType.Error)
                .Queue();
        }
    }

    [RelayCommand]
    private void RetryVirtualDriverCheck()
    {
        CheckVirtualDriver();
    }

    private async Task LoadDevicesAsync()
    {
        var devices = await _audioDeviceManager.GetCachedAvailableDevicesAsync();
        _allAudioDevices = devices;
        HasAlternativeGameDevices = devices
            .Where(device => device.WavePlayerType == WavePlayerType.WASAPI && device.DeviceId is not null)
            .Select(device => device.DeviceId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count() > 1;
        UpdateDeviceList(devices);
    }

    partial void OnSelectedDriverTypeChanged(WavePlayerType value)
    {
        UpdateDeviceList(_allAudioDevices);
    }

    private void UpdateDeviceList(IReadOnlyList<DeviceDescription> allDevices)
    {
        var filtered = allDevices
            .Where(device => device.WavePlayerType == SelectedDriverType)
            .Where(device => SelectedMode != WizardMode.Hardware ||
                             SelectedDriverType != WavePlayerType.WASAPI ||
                             device.DeviceId is not null)
            .Select(device => SelectedMode == WizardMode.Hardware &&
                              device.WavePlayerType == WavePlayerType.WASAPI
                ? device with { IsExclusive = true, Latency = 3 }
                : device)
            .ToList();

        AvailableAudioDevices = new ObservableCollection<DeviceDescription>(filtered);
        SelectedAudioDevice = AvailableAudioDevices.FirstOrDefault();

        if (SelectedMode == WizardMode.Hardware)
        {
            ShowHardwareDriverWarning = AvailableAudioDevices.Count == 0;
            HardwareDriverWarning = SelectedDriverType == WavePlayerType.ASIO
                ? SR.Wizard_Audio_NoAsioDriverWarning
                : SR.Wizard_Audio_NoWasapiDeviceWarning;
        }
        else
        {
            ShowHardwareDriverWarning = false;
        }
    }

    private void CheckVirtualDriver()
    {
        // Simple check for VB-Cable or Voicemeeter
        // This is a simplified check.
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var devices = await _audioDeviceManager.GetCachedAvailableDevicesAsync();
            var wasapiDevices = devices.Where(d => d.WavePlayerType == WavePlayerType.WASAPI).ToList();
            IsVirtualDriverDetected = wasapiDevices.Any(d =>
                d.FriendlyName?.Contains("CABLE", StringComparison.OrdinalIgnoreCase) == true ||
                d.FriendlyName?.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase) == true);

            if (!IsVirtualDriverDetected)
            {
                ShowVirtualDriverWarning = true;
                VirtualDriverWarning = SR.Wizard_Audio_NoVirtualDriverWarning;
            }
            else
            {
                ShowVirtualDriverWarning = false;
                VirtualDriverWarning = null;
            }
        });
    }
}
