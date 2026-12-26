using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace KeyAsio.Utils;

public static class SliderExtensions
{
    public static readonly AttachedProperty<bool> EnableMouseWheelProperty =
        AvaloniaProperty.RegisterAttached<Slider, bool>("EnableMouseWheel", typeof(SliderExtensions));

    static SliderExtensions()
    {
        Slider.PointerWheelChangedEvent.AddClassHandler<Slider>(OnSliderPointerWheelChanged);
    }

    public static bool GetEnableMouseWheel(Slider element) => element.GetValue(EnableMouseWheelProperty);

    public static void SetEnableMouseWheel(Slider element, bool value) =>
        element.SetValue(EnableMouseWheelProperty, value);

    private static void OnSliderPointerWheelChanged(Slider slider, PointerWheelEventArgs e)
    {
        if (!GetEnableMouseWheel(slider))
        {
            return;
        }

        double step = slider.SmallChange > 0 ? slider.SmallChange : 1;
        slider.Value = Math.Clamp(slider.Value + e.Delta.Y * step, slider.Minimum, slider.Maximum);
        e.Handled = true;
    }
}
