using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeyAsio.Utils;
using KeyAsio.ViewModels;
using KeyAsio.Views.Controls;
using SkiaSharp;
using SukiUI;
using SukiUI.Enums;

namespace KeyAsio.UnitTests;

public class CustomControlStylesTests
{
    private static Window CreateStyledWindow(Control content)
    {
        var window = new Window
        {
            Width = 600,
            Height = 400
        };

        window.Styles.Add(new SukiTheme { ThemeColor = SukiColor.Blue });

        var baseUri = new Uri("avares://KeyASIO/");
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/Dimens.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/DashboardSphereStyles.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/SettingItemStyles.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/StatBadgeStyles.axaml") });
        window.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            { Source = new Uri("avares://KeyASIO/Styles/TagBadgeStyles.axaml") });

        window.Content = content;
        return window;
    }

    private static void ShowAndLayout(Window window)
    {
        window.Show();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void SettingItem_DefaultTemplateHasOnlyContentPresenter_AndSwitchClassUsesToggleSwitchTwoWay()
    {
        var item = new SettingItem
        {
            Header = "Audio Option",
            Description = "Details",
            IsChecked = false
        };
        var window = CreateStyledWindow(item);

        try
        {
            ShowAndLayout(window);

            // Default template should contain PART_ContentPresenter and NO ToggleSwitch
            var presenter = item.GetVisualDescendants().OfType<ContentPresenter>()
                .FirstOrDefault(p => p.TemplatedParent == item && p.Name == "PART_ContentPresenter");
            Assert.NotNull(presenter);
            Assert.DoesNotContain(item.GetVisualDescendants().OfType<ToggleSwitch>(),
                t => t.TemplatedParent == item);

            // Switching to .Switch class swaps template to PART_ToggleSwitch without SettingItem's ContentPresenter
            item.Classes.Add("Switch");
            item.ApplyTemplate();
            window.UpdateLayout();

            var toggle = item.GetVisualDescendants().OfType<ToggleSwitch>()
                .FirstOrDefault(t => t.TemplatedParent == item && t.Name == "PART_ToggleSwitch");
            Assert.NotNull(toggle);
            var peer = ControlAutomationPeer.CreatePeerForElement(toggle);
            Assert.Equal(item.Header, peer.GetName());
            Assert.Equal(item.Description, peer.GetHelpText());
            item.Header = "音频选项";
            item.Description = "说明";
            Assert.Equal(item.Header, peer.GetName());
            Assert.Equal(item.Description, peer.GetHelpText());
            Assert.DoesNotContain(item.GetVisualDescendants().OfType<ContentPresenter>(),
                p => p.TemplatedParent == item && p.Name == "PART_ContentPresenter");

            // Verify TwoWay binding between SettingItem.IsChecked and PART_ToggleSwitch.IsChecked
            Assert.False(toggle.IsChecked);

            item.IsChecked = true;
            Assert.True(toggle.IsChecked);

            toggle.IsChecked = false;
            Assert.False(item.IsChecked);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void StatBadge_AndTagBadge_ResolveControlThemesAndRenderValues()
    {
        var statBadge = new StatBadge { Label = "Latency", Value = "2.5 ms" };
        var tagBadge = new TagBadge { Text = "WASAPI" };
        var panel = new StackPanel { Children = { statBadge, tagBadge } };
        var window = CreateStyledWindow(panel);

        try
        {
            ShowAndLayout(window);

            var statTexts = statBadge.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("Latency", statTexts);
            var statPresenter = statBadge.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();
            Assert.NotNull(statPresenter);
            Assert.Equal("2.5 ms", statPresenter.Content);

            var tagText = tagBadge.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
            Assert.NotNull(tagText);
            Assert.Equal("WASAPI", tagText.Text);

            var peer = ControlAutomationPeer.CreatePeerForElement(statBadge);
            Assert.NotNull(peer);
            Assert.Equal("Latency: 2.5 ms", peer.GetName());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DashboardSphere_UpdatesActivePseudoClassAndAutomationPeerName()
    {
        var sphere = new DashboardSphere
        {
            StatusText = "Connected",
            ProcessId = 4321
        };
        var window = CreateStyledWindow(sphere);

        try
        {
            ShowAndLayout(window);

            Assert.DoesNotContain(":active", sphere.Classes);
            sphere.IsActive = true;
            Assert.Contains(":active", sphere.Classes);
            sphere.IsActive = false;
            Assert.DoesNotContain(":active", sphere.Classes);

            var peer = ControlAutomationPeer.CreatePeerForElement(sphere);
            Assert.NotNull(peer);
            Assert.Equal("Connected", peer.GetName());

            sphere.StatusText = "Disconnected";
            Assert.Equal("Disconnected", peer.GetName());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SupporterSphere_HandlesLifecycleCollectionChangesResizeAndThemeChanges()
    {
        var items = new ObservableCollection<SupporterItem>
        {
            new("Alice", "Gold Supporter"),
            new("Bob", "Silver Supporter")
        };

        var sphere = new SupporterSphere
        {
            Width = 300,
            Height = 300,
            ItemsSource = items
        };
        var window = CreateStyledWindow(sphere);

        try
        {
            ShowAndLayout(window);

            // Default automation peer name
            var peer = ControlAutomationPeer.CreatePeerForElement(sphere);
            Assert.NotNull(peer);
            Assert.Equal("Supporters", peer.GetName());

            AutomationProperties.SetName(sphere, "Top Supporters");
            Assert.Equal("Top Supporters", peer.GetName());

            // Batch collection changes (coalesced via DispatcherPriority.Render)
            items.Add(new SupporterItem("Charlie", "Supporter"));
            items.Add(new SupporterItem("Dana", "Gold Supporter"));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

            // Resize without throwing
            sphere.Width = 500;
            sphere.Height = 400;
            window.UpdateLayout();

            sphere.Width = 0;
            sphere.Height = 0;
            window.UpdateLayout();

            sphere.Width = 250;
            sphere.Height = 250;
            window.UpdateLayout();

            // Theme variant switch without throwing
            window.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            window.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

            // Empty collection hit-test and render safety
            items.Clear();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

            // Detach and reattach cleanly
            window.Content = null;
            window.UpdateLayout();
            window.Content = sphere;
            window.UpdateLayout();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SliderExtensions_EnableMouseWheelPropertyWorks()
    {
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 10,
            SmallChange = 2,
            Value = 4
        };

        Assert.False(SliderExtensions.GetEnableMouseWheel(slider));

        SliderExtensions.SetEnableMouseWheel(slider, true);
        Assert.True(SliderExtensions.GetEnableMouseWheel(slider));

        var wheelUp = new PointerWheelEventArgs(
            slider,
            new Pointer(1, PointerType.Mouse, true),
            slider,
            new Point(10, 10),
            0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
            KeyModifiers.None,
            new Vector(0, 1))
        {
            RoutedEvent = InputElement.PointerWheelChangedEvent
        };
        slider.RaiseEvent(wheelUp);
        Assert.True(wheelUp.Handled);
        Assert.Equal(6, slider.Value);

        var wheelFarUp = new PointerWheelEventArgs(
            slider,
            new Pointer(1, PointerType.Mouse, true),
            slider,
            new Point(10, 10),
            1,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
            KeyModifiers.None,
            new Vector(0, 10))
        {
            RoutedEvent = InputElement.PointerWheelChangedEvent
        };
        slider.RaiseEvent(wheelFarUp);
        Assert.Equal(10, slider.Value);

        SliderExtensions.SetEnableMouseWheel(slider, false);
        Assert.False(SliderExtensions.GetEnableMouseWheel(slider));
    }

    [AvaloniaFact]
    public void SupporterSphere_RespectsCurrentOpacityDuringFadeTransitions()
    {
        var items = new ObservableCollection<SupporterItem>();
        for (int i = 0; i < 20; i++)
        {
            var tier = i % 3 == 0 ? "Gold Supporter" : i % 3 == 1 ? "Silver Supporter" : "Supporter";
            items.Add(new SupporterItem($"Supporter_{i}", tier));
        }

        var sphere = new SupporterSphere
        {
            Width = 300,
            Height = 300,
            ItemsSource = items
        };
        var window = CreateStyledWindow(sphere);

        try
        {
            ShowAndLayout(window);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

            var info = new SKImageInfo(300, 300, SKColorType.Rgba8888, SKAlphaType.Premul);

            int RenderAndGetMaxAlpha(double opacity, out bool rendered)
            {
                using var surface = SKSurface.Create(info);
                Assert.NotNull(surface);
                surface.Canvas.Clear(SKColors.Transparent);

                int saveCountBefore = surface.Canvas.SaveCount;
                rendered = sphere.RenderToCanvas(surface.Canvas, opacity);
                Assert.Equal(saveCountBefore, surface.Canvas.SaveCount);

                using var bitmap = new SKBitmap(info);
                Assert.True(surface.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));

                var pixels = bitmap.GetPixelSpan();
                int maxAlpha = 0;
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] > maxAlpha)
                    {
                        maxAlpha = pixels[i];
                    }
                }

                return maxAlpha;
            }

            int maxAlphaFull = RenderAndGetMaxAlpha(1.0, out bool renderedFull);
            Assert.True(renderedFull);
            Assert.True(maxAlphaFull > 100, $"Expected opaque tag pixels > 100 alpha, got {maxAlphaFull}.");

            int maxAlphaHalf = RenderAndGetMaxAlpha(0.5, out bool renderedHalf);
            Assert.True(renderedHalf);
            Assert.True(maxAlphaHalf > 0, "Expected non-zero alpha at 0.5 opacity.");
            Assert.True(
                Math.Abs(maxAlphaHalf - maxAlphaFull * 0.5) <= 3,
                $"Expected ~half alpha ({maxAlphaFull * 0.5:F1}) at 0.5 opacity, got {maxAlphaHalf}.");

            foreach (var hiddenOpacity in new[] { 0.0, -0.5, double.NaN })
            {
                int maxAlphaHidden = RenderAndGetMaxAlpha(hiddenOpacity, out _);
                Assert.Equal(0, maxAlphaHidden);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void HueRotationDrawOperation_RespectsCurrentOpacity()
    {
        using var recorder = new SKPictureRecorder();
        var recordCanvas = recorder.BeginRecording(SKRect.Create(0, 0, 20, 20));
        using var fillPaint = new SKPaint { Color = SKColors.Red, Style = SKPaintStyle.Fill };
        recordCanvas.DrawRect(SKRect.Create(0, 0, 20, 20), fillPaint);
        using var picture = recorder.EndRecording();

        var op = new HueRotationDrawOperation(new Rect(0, 0, 20, 20), picture, 0f);
        var info = new SKImageInfo(20, 20, SKColorType.Rgba8888, SKAlphaType.Premul);

        byte RenderAndGetCenterAlpha(double opacity)
        {
            using var surface = SKSurface.Create(info);
            Assert.NotNull(surface);
            surface.Canvas.Clear(SKColors.Transparent);

            int saveCountBefore = surface.Canvas.SaveCount;
            op.RenderToCanvas(surface.Canvas, opacity);
            Assert.Equal(saveCountBefore, surface.Canvas.SaveCount);

            using var bitmap = new SKBitmap(info);
            Assert.True(surface.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.GetPixel(10, 10).Alpha;
        }

        Assert.Equal(255, RenderAndGetCenterAlpha(1.0));
        byte halfAlpha = RenderAndGetCenterAlpha(0.5);
        Assert.InRange(halfAlpha, (byte)125, (byte)130);
        Assert.Equal(0, RenderAndGetCenterAlpha(0.0));
    }

    [Fact]
    public void HueRotationDrawOperation_EqualsMatchesBoundsPictureAndAngle()
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(SKRect.Create(0, 0, 10, 10));
        canvas.Clear(SKColors.Transparent);
        using var picture1 = recorder.EndRecording();

        using var recorder2 = new SKPictureRecorder();
        var canvas2 = recorder2.BeginRecording(SKRect.Create(0, 0, 10, 10));
        canvas2.Clear(SKColors.Transparent);
        using var picture2 = recorder2.EndRecording();

        var bounds = new Rect(0, 0, 10, 10);
        var op1 = new HueRotationDrawOperation(bounds, picture1, 45f);
        var op2 = new HueRotationDrawOperation(bounds, picture1, 45f);
        var opDiffAngle = new HueRotationDrawOperation(bounds, picture1, 90f);
        var opDiffPicture = new HueRotationDrawOperation(bounds, picture2, 45f);
        var opDiffBounds = new HueRotationDrawOperation(new Rect(0, 0, 20, 20), picture1, 45f);

        Assert.True(op1.Equals(op2));
        Assert.False(op1.Equals(opDiffAngle));
        Assert.False(op1.Equals(opDiffPicture));
        Assert.False(op1.Equals(opDiffBounds));
        Assert.False(op1.Equals(null));
    }
}
