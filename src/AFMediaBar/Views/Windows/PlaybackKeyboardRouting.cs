using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AFMediaBar.Classes.Services;

namespace AFMediaBar.Views.Windows;

/// <summary>窗口预览按键时，优先尊重子控件。/ Respect focused child controls before handling playback shortcuts.</summary>
internal static class PlaybackKeyboardRouting
{
    internal static PanelKeyboardAction Resolve(DependencyObject? focus, Key key, ModifierKeys modifiers,
        bool repeat, bool desktop = false)
    {
        var buttonOwnsSpace = false;
        for (var current = focus; current is not null;)
        {
            if (current is TextBoxBase or PasswordBox or Selector or Slider or ScrollBar or MenuBase or MenuItem or Popup)
                return PanelKeyboardAction.None;
            buttonOwnsSpace |= current is ButtonBase;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        // The desktop card has always used plain arrows to switch tracks outside the progress slider.
        if (desktop && modifiers == ModifierKeys.None && key is Key.Left or Key.Right)
            modifiers = ModifierKeys.Control;
        return PanelKeyboardShortcutPolicy.Resolve(key, modifiers, nativeInput: false, buttonOwnsSpace, repeat);
    }

    internal static double? SliderTarget(Key key, double position, double duration)
    {
        if (!double.IsFinite(position) || !double.IsFinite(duration) || duration <= 0)
            return null;
        double? target = key switch
        {
            Key.Left or Key.Down => position - 5,
            Key.Right or Key.Up => position + 5,
            Key.PageDown => position - duration * .05,
            Key.PageUp => position + duration * .05,
            Key.Home => 0,
            Key.End => duration,
            _ => null
        };
        return target.HasValue ? Math.Clamp(target.Value, 0, duration) : null;
    }
}
