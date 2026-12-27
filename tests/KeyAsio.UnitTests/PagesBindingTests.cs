using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeyAsio.Application.Localization;
using KeyAsio.Application.Models;
using KeyAsio.Configuration;
using KeyAsio.Core.Audio;
using KeyAsio.Lang;
using KeyAsio.Services;
using KeyAsio.Sync;
using KeyAsio.Sync.Models;
using KeyAsio.ViewModels;
using KeyAsio.Views.Controls;
using KeyAsio.Views.Pages;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SukiUI;
using SukiUI.Controls;
using SukiUI.Dialogs;
using SukiUI.Enums;
using SukiUI.Toasts;

namespace KeyAsio.UnitTests;

public class PagesBindingTests
{
    private static Window CreateStyledWindow(Control content)
    {
        var window = new Window
        {
            Width = 900,
            Height = 700
        };

        window.Styles.Add(new SukiTheme { ThemeColor = SukiColor.Blue });

        var baseUri = new Uri("avares://KeyASIO/");
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/Dimens.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/SettingItemStyles.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/StatBadgeStyles.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/TagBadgeStyles.axaml") });
        window.Styles.Add(new StyleInclude(baseUri) { Source = new Uri("avares://KeyASIO/Styles/Controls.axaml") });

        window.Content = content;
        return window;
    }

    private static MainWindowViewModel CreateViewModel(ISukiDialogManager? dialogManager = null)
    {
        var appSettings = new AppSettings();
        var deviceManager = new Mock<IAudioDeviceManager>();
        deviceManager.Setup(m => m.GetCachedAvailableDevicesAsync())
            .ReturnsAsync(Array.Empty<DeviceDescription>());

        var playbackEngine = new Mock<IPlaybackEngine>();
        var deviceOps = new Mock<IAudioDeviceOperationCoordinator>();
        var audioSettings = new AudioSettingsViewModel(
            NullLogger<AudioSettingsViewModel>.Instance,
            appSettings,
            deviceManager.Object,
            playbackEngine.Object,
            deviceOps.Object);

        var dialogs = dialogManager ?? new SukiDialogManager();
        var toasts = new SukiToastManager();
        var langPref = new Mock<ILanguagePreferenceStore>();
        langPref.Setup(p => p.GetLanguageCode()).Returns("en");
        var languageManager = new LanguageManager(langPref.Object);
        var shared = new ApplicationState(appSettings);
        var syncSession = new SyncSessionContext(appSettings);
        var keyBinding = new KeyBindingViewModel(
            NullLogger<KeyBindingViewModel>.Instance,
            dialogs,
            appSettings,
            null!);
        var presetManager = new PresetManager(appSettings);

        return new MainWindowViewModel(
            NullLogger<MainWindowViewModel>.Instance,
            appSettings,
            null!,
            audioSettings,
            shared,
            syncSession,
            keyBinding,
            dialogs,
            toasts,
            languageManager,
            presetManager,
            null!,
            Mock.Of<ILauncherService>(),
            Mock.Of<IStorageDialogService>());
    }

    [AvaloniaFact]
    public void AudioEnginePage_ActionBarReservesSpaceOnlyWhileVisible()
    {
        using var vm = CreateViewModel();
        var page = new AudioEnginePage { DataContext = vm };
        var window = CreateStyledWindow(page);
        window.Width = 480;
        window.Height = 400;
        try
        {
            window.Show();
            window.UpdateLayout();
            var scroll = page.GetLogicalDescendants().OfType<ScrollViewer>().Single();
            var bar = page.GetLogicalDescendants().OfType<GlassCard>()
                .Single(card => card.Parent == scroll.Parent);
            var fullHeight = scroll.Bounds.Height;
            Assert.False(bar.IsVisible);

            vm.AudioSettings.HasUnsavedAudioChanges = true;
            window.UpdateLayout();
            Assert.True(bar.IsVisible);
            Assert.True(bar.Bounds.Height > 0);
            Assert.True(scroll.Bounds.Bottom <= bar.Bounds.Top);

            vm.AudioSettings.HasUnsavedAudioChanges = false;
            window.UpdateLayout();
            Assert.Equal(fullHeight, scroll.Bounds.Height);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AudioEnginePage_LongDeviceNameLeavesRoomForLabelAndHasFullTooltip()
    {
        using var vm = CreateViewModel();
        var device = new DeviceDescription
        {
            DeviceId = "test",
            FriendlyName = new string('W', 150),
            WavePlayerType = vm.AudioSettings.SelectedDriverType
        };
        vm.AudioSettings.AvailableAudioDevices.Add(device);
        vm.AudioSettings.SelectedAudioDevice = device;
        var page = new AudioEnginePage { DataContext = vm };
        var window = CreateStyledWindow(page);
        window.Width = 480;
        try
        {
            window.Show();
            window.UpdateLayout();
            var picker = page.GetLogicalDescendants().OfType<ComboBox>()
                .Single(b => ReferenceEquals(b.SelectedItem, device));
            var item = Assert.IsType<SettingItem>(picker.Parent);
            var label = item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == item.Header);
            Assert.True(label.Bounds.Width > 0);
            Assert.True(picker.Bounds.Width < item.Bounds.Width);
            Assert.Equal(device.FriendlyName, ToolTip.GetTip(picker));
            Assert.Equal(item.Header, ControlAutomationPeer.CreatePeerForElement(picker).GetName());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsPage_FolderInputUsesVisibleLabel()
    {
        using var vm = CreateViewModel();
        var page = new SettingsPage { DataContext = vm };
        var window = CreateStyledWindow(page);
        try
        {
            window.Show();
            window.UpdateLayout();
            var input = page.GetLogicalDescendants().OfType<TextBox>().Single();
            var label = page.FindControl<TextBlock>("OsuFolderLabel");
            Assert.NotNull(label);
            Assert.False(string.IsNullOrWhiteSpace(label.Text));
            Assert.Equal(label.Text, ControlAutomationPeer.CreatePeerForElement(input).GetName());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsPage_WizardActionButtons_StayCompactAndWrapOnNarrowWidth()
    {
        using var vm = CreateViewModel();
        var page = new SettingsPage { DataContext = vm };
        var window = CreateStyledWindow(page);
        try
        {
            window.Show();
            window.UpdateLayout();

            var buttons = page.GetLogicalDescendants().OfType<Button>().ToArray();
            var startButton = buttons.Single(b => ReferenceEquals(b.Command, vm.OpenWizardCommand));
            var presetButton = buttons.Single(b => ReferenceEquals(b.Command, vm.OpenPresetSelectionCommand));
            var panel = Assert.IsType<FlexPanel>(startButton.Parent);

            Assert.True(startButton.Bounds.Width > 0);
            Assert.True(presetButton.Bounds.Width > 0);
            Assert.Equal(startButton.Bounds.Y, presetButton.Bounds.Y, 0.5);
            Assert.Equal(0, startButton.Bounds.Left, 0.5);
            Assert.Equal(10, presetButton.Bounds.Left - startButton.Bounds.Right, 0.5);

            var horizontalChrome = window.Width - panel.Bounds.Width;
            window.Width = horizontalChrome + Math.Max(startButton.Bounds.Width, presetButton.Bounds.Width) + 20;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.True(
                presetButton.Bounds.Top >= startButton.Bounds.Bottom + 9.5,
                $"Expected wrapped buttons. window={window.Width}, panel={panel.Bounds}, start={startButton.Bounds}, preset={presetButton.Bounds}");
            Assert.Equal(startButton.Bounds.Left, presetButton.Bounds.Left, 0.5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SettingItem_LabelsEditorsWithItsHeaderAndDescription()
    {
        var editors = new Control[] { new ComboBox(), new CheckBox(), new NumericUpDown() };
        var item = new SettingItem { Header = "Output", Description = "Choose an output" };
        var window = CreateStyledWindow(item);
        try
        {
            window.Show();
            foreach (var editor in editors)
            {
                item.Content = editor;
                window.UpdateLayout();
                var peer = ControlAutomationPeer.CreatePeerForElement(editor);
                Assert.Equal(item.Header, peer.GetName());
                Assert.Equal(item.Description, peer.GetHelpText());
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AudioEnginePage_InfoBarSeverity_UpdatesViaXamlBinding()
    {
        var vm = CreateViewModel();
        var page = new AudioEnginePage { DataContext = vm };
        var window = CreateStyledWindow(page);

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var infoBar = page.FindControl<InfoBar>("AudioInfoBar");
            Assert.NotNull(infoBar);

            foreach (var severity in new[]
                     {
                         NotificationType.Error,
                         NotificationType.Warning,
                         NotificationType.Information,
                         NotificationType.Success
                     })
            {
                vm.AudioSettings.InfoBarSeverity = severity;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(severity, infoBar.Severity);
            }
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void MainWindowViewModel_UnsavedAudioChanges_RevertsSelectedPageAndShowsDialog()
    {
        var dialogManager = new SukiDialogManager();
        ISukiDialog? shownDialog = null;
        dialogManager.OnDialogShown += (_, args) => shownDialog = args.Dialog;

        using var vm = CreateViewModel(dialogManager);

        vm.SelectedPage = AppPage.AudioEngine;
        Assert.Equal(AppPage.AudioEngine, vm.SelectedPage);

        vm.AudioSettings.HasUnsavedAudioChanges = true;
        vm.SelectedPage = AppPage.Settings;

        Assert.Equal(AppPage.AudioEngine, vm.SelectedPage);
        Assert.NotNull(shownDialog);
        Assert.Equal(SR.MainWindow_UnsavedChanges_Title, shownDialog.Title);
    }

    [AvaloniaFact]
    public void SyncDisplayViewModel_SetPollingActive_PausesAndResumesWithImmediateTick()
    {
        var appSettings = new AppSettings();
        var session = new SyncSessionContext(appSettings);
        using var syncDisplay = new SyncDisplayViewModel(session);

        syncDisplay.SetPollingActive(false);

        session.BaseMemoryTime = 12345;
        session.ProcessId = 42;
        session.OsuStatus = OsuMemoryStatus.Playing;

        Thread.Sleep(50);
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual("SYNCED", syncDisplay.SyncedStatusText);
        Assert.NotEqual(42, syncDisplay.ProcessId);
        Assert.NotEqual(OsuMemoryStatus.Playing, syncDisplay.OsuStatus);

        syncDisplay.SetPollingActive(true);

        Assert.True(syncDisplay.PlayTime >= 12345);
        Assert.Equal("SYNCED", syncDisplay.SyncedStatusText);
        Assert.Equal(42, syncDisplay.ProcessId);
        Assert.Equal(OsuMemoryStatus.Playing, syncDisplay.OsuStatus);
    }

    [AvaloniaFact]
    public void AboutPage_AmbientGlowBorder_HasNoBlurEffect()
    {
        var vm = CreateViewModel();
        var page = new AboutPage { DataContext = vm };
        var window = CreateStyledWindow(page);

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var glowBorder = page.FindControl<Border>("AmbientGlowBorder");
            Assert.NotNull(glowBorder);
            Assert.Null(glowBorder.Effect);
            Assert.IsType<RadialGradientBrush>(glowBorder.Background);
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    }
}
