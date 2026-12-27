using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeyAsio.Application.Abstractions;
using KeyAsio.Application.Localization;
using KeyAsio.Application.Models;
using KeyAsio.Application.Services;
using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Core.Audio.Caching;
using KeyAsio.Lang;
using KeyAsio.Services;
using KeyAsio.Sync;
using KeyAsio.Sync.Sources;
using KeyAsio.ViewModels;
using KeyAsio.ViewModels.Dialogs;
using KeyAsio.Views.Controls;
using KeyAsio.Views.Dialogs;
using Microsoft.Extensions.Logging.Abstractions;
using Milki.Extensions.MouseKeyHook;
using Moq;
using Octokit;
using SukiUI;
using SukiUI.Dialogs;
using SukiUI.Toasts;

namespace KeyAsio.UnitTests;

public class WizardUiTests
{
    private static (WizardViewModel Wizard, WizardAudioConfigViewModel Audio, Mock<ILauncherService> Launcher)
        CreateWizardViewModel(IReadOnlyList<DeviceDescription>? devices = null)
    {
        var appSettings = new AppSettings();
        var deviceManager = new Mock<IAudioDeviceManager>();
        deviceManager.Setup(m => m.GetCachedAvailableDevicesAsync())
            .ReturnsAsync(devices ?? []);

        var deviceOperations = new Mock<IAudioDeviceOperationCoordinator>();
        deviceOperations
            .Setup(x => x.ApplyAsync(It.IsAny<DeviceDescription?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns((DeviceDescription? device, int _, CancellationToken _) =>
                Task.FromResult(new AudioDeviceOperationResult(true, device)));

        var toastManager = new Mock<ISukiToastManager>();
        var testSoundService = new Mock<IWizardTestSoundService>();
        var launcherService = new Mock<ILauncherService>();
        launcherService.Setup(x => x.LaunchUrlAsync(It.IsAny<string>())).ReturnsAsync(true);

        var audioVm = new WizardAudioConfigViewModel(
            deviceManager.Object,
            deviceOperations.Object,
            toastManager.Object,
            appSettings,
            testSoundService.Object,
            launcherService.Object);

        var presetManager = new PresetManager(appSettings);
        presetManager.Initialize();

        var dialogManager = new Mock<ISukiDialogManager>();
        var audioSettingsVm = new AudioSettingsViewModel(
            NullLogger<AudioSettingsViewModel>.Instance,
            appSettings,
            deviceManager.Object,
            Mock.Of<IPlaybackEngine>(),
            deviceOperations.Object);

        var presetVm = new PresetSelectionDialogViewModel(
            presetManager,
            dialogManager.Object,
            toastManager.Object,
            audioSettingsVm);

        var syncContext = new SyncSessionContext(appSettings);
        var coordinator = new GameSyncSourceCoordinator(
            syncContext,
            [],
            NullLogger<GameSyncSourceCoordinator>.Instance);

        var skinManager = new SkinManager(
            Mock.Of<IApplicationDispatcher>(),
            Mock.Of<IAppSettingsPersistence>(),
            NullLogger<SkinManager>.Instance,
            appSettings,
            new AudioCacheManager(NullLogger<AudioCacheManager>.Instance),
            new ApplicationState(appSettings),
            coordinator,
            null,
            syncContext);

        var wizardVm = new WizardViewModel(
            appSettings,
            audioVm,
            presetVm,
            skinManager,
            Mock.Of<IStorageDialogService>());

        return (wizardVm, audioVm, launcherService);
    }

    private static void WithThemedWindow(Control view, Action<Window> test)
    {
        var styles = Avalonia.Application.Current!.Styles;
        var theme = new SukiTheme();
        var window = new Window { Width = 620, Height = 360 };
        styles.Add(theme);
        try
        {
            window.Styles.Add(new StyleInclude(new Uri("avares://KeyASIO/"))
                { Source = new Uri("avares://KeyASIO/Styles/Controls.axaml") });
            window.Content = view;
            window.Show();
            test(window);
        }
        finally
        {
            window.Close();
            styles.Remove(theme);
        }
    }

    private static void PressKey(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public void WizardAudioConfigView_CanSelectSoftwareWithKeyboard()
    {
        var (_, audio, _) = CreateWizardViewModel();
        WithThemedWindow(new WizardAudioConfigView { DataContext = audio }, window =>
        {
            PressKey(window, PhysicalKey.Tab);
            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.IsFocused);
            Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(button).GetName()));
            PressKey(window, PhysicalKey.Enter);
            Assert.Equal(WizardMode.Software, audio.SelectedMode);
        });
    }

    [AvaloniaFact]
    public void WizardAudioConfigView_ClickingHardwareCardSelectsHardware()
    {
        var (_, audio, _) = CreateWizardViewModel();
        WithThemedWindow(new WizardAudioConfigView { DataContext = audio }, window =>
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.CommandParameter is WizardMode.Hardware);
            var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.Equal(WizardMode.Hardware, audio.SelectedMode);
        });
    }

    [AvaloniaFact]
    public void PresetSelectionDialog_KeyboardSkipsActivePresetAndAppliesOtherChoice()
    {
        var (wizard, _, _) = CreateWizardViewModel();
        var presets = wizard.PresetSelectionViewModel;
        Assert.NotNull(presets);
        presets.CurrentPresetMode = PresetMode.Fast;
        WithThemedWindow(new PresetSelectionDialog { DataContext = presets }, window =>
        {
            PressKey(window, PhysicalKey.Tab);
            PressKey(window, PhysicalKey.Space);
            Assert.Equal(PresetMode.Extreme, presets.CurrentPresetMode);
        });
    }

    [AvaloniaFact]
    public void WizardDialogView_PreviousButton_HiddenAtStep0AndVisibleAtStep1()
    {
        var (wizardVm, _, _) = CreateWizardViewModel();
        var view = new WizardDialogView { DataContext = wizardVm };

        var previousButton = view.GetLogicalDescendants()
            .OfType<Button>()
            .Single(b => ReferenceEquals(b.Command, wizardVm.PreviousCommand));

        Assert.False(wizardVm.CanGoPrevious);
        Assert.False(previousButton.IsVisible);

        wizardVm.StepIndex = 1;
        Dispatcher.UIThread.RunJobs();

        Assert.True(wizardVm.CanGoPrevious);
        Assert.True(previousButton.IsVisible);

        wizardVm.StepIndex = 0;
        Dispatcher.UIThread.RunJobs();

        Assert.False(wizardVm.CanGoPrevious);
        Assert.False(previousButton.IsVisible);
    }

    [AvaloniaFact]
    public void WizardAudioConfigView_VirtualDriverWarningNull_FallsBackViaTargetNullValue()
    {
        var cableDevice = new DeviceDescription
        {
            WavePlayerType = WavePlayerType.WASAPI,
            DeviceId = "cable",
            FriendlyName = "CABLE Input (VB-Audio Virtual Cable)"
        };
        var (_, audioVm, _) = CreateWizardViewModel([cableDevice]);

        audioVm.SelectModeCommand.Execute(WizardMode.Software);
        Dispatcher.UIThread.RunJobs();

        Assert.True(audioVm.IsVirtualDriverDetected);
        Assert.False(audioVm.ShowVirtualDriverWarning);
        Assert.Null(audioVm.VirtualDriverWarning);

        var view = new WizardAudioConfigView { DataContext = audioVm };
        Dispatcher.UIThread.RunJobs();

        var expectedText = LocalizationService.Instance[SRKeys.Wizard_VirtualDriver_Detected];
        var textBlocks = view.GetLogicalDescendants().OfType<TextBlock>().ToArray();
        Assert.DoesNotContain(textBlocks, tb => tb.Text == "Avalonia.Data.CompiledBinding");
        var detectedTextBlock = Assert.Single(textBlocks, tb => tb.Text == expectedText);
        Assert.True(detectedTextBlock.IsVisible);

        audioVm.IsVirtualDriverDetected = false;
        audioVm.ShowVirtualDriverWarning = true;
        audioVm.VirtualDriverWarning = "Warning text";
        Dispatcher.UIThread.RunJobs();

        Assert.False(detectedTextBlock.IsVisible);
        var warningTextBlock = Assert.Single(textBlocks, tb => tb.Text == "Warning text");
        Assert.True(warningTextBlock.IsVisible);
    }

    [AvaloniaFact]
    public async Task WizardViewModel_Finish_StopsScanningWithoutUnobservedExceptions()
    {
        var (wizardVm, _, _) = CreateWizardViewModel();
        var closed = false;
        wizardVm.OnRequestClose += () => closed = true;

        var unobserved = new List<Exception>();
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            unobserved.Add(e.Exception);
            e.SetObserved();
        };

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            wizardVm.StepIndex = 2;
            await Task.Delay(50);

            wizardVm.SkipCommand.Execute(null);
            Assert.True(closed);

            await Task.Delay(50);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.Empty(unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    [AvaloniaFact]
    public async Task KeyItemWrapper_Trigger_SetsIsActiveAndResetsWithoutThrowing()
    {
        var wrapper = new KeyItemWrapper(HookKeys.Z);
        Assert.False(wrapper.IsActive);

        wrapper.Trigger();
        Assert.True(wrapper.IsActive);

        // Repeated trigger should safely reset the pending timer
        wrapper.Trigger();
        Assert.True(wrapper.IsActive);

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (wrapper.IsActive && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Assert.False(wrapper.IsActive);
    }

    [AvaloniaFact]
    public async Task DownloadProgressViewModel_ManualUpdate_UsesInjectedLauncherService()
    {
        var launcher = new Mock<ILauncherService>();
        launcher.Setup(x => x.LaunchUrlAsync("https://example.com/release")).ReturnsAsync(true);

        var release = new Release(
            url: "https://api.example.com/release",
            htmlUrl: "https://example.com/release",
            assetsUrl: "https://api.example.com/assets",
            uploadUrl: "https://api.example.com/upload",
            id: 1,
            nodeId: "node",
            tagName: "v1.0.0",
            targetCommitish: "master",
            name: "1.0.0",
            body: "notes",
            draft: false,
            prerelease: false,
            createdAt: DateTimeOffset.UtcNow,
            publishedAt: DateTimeOffset.UtcNow,
            author: null,
            tarballUrl: null,
            zipballUrl: null,
            assets: []);

        var vm = new DownloadProgressViewModel(
            release,
            Mock.Of<ISukiDialogManager>(),
            NullLogger.Instance,
            () => { },
            launcher.Object);

        await vm.ManualUpdateCommand.ExecuteAsync(null);

        launcher.Verify(x => x.LaunchUrlAsync("https://example.com/release"), Times.Once);
        Assert.Null(vm.ErrorMessage);
    }
}
