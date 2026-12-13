using System.Windows;
using System.Windows.Controls;

namespace AFMediaBar.Components;

/// <summary>
/// 编辑对象名称放不下时改用短名称，保留外层单选按钮的完整读屏名称。
/// Shows the shorter label when the editor name would wrap, keeping the full name on the radio button.
/// </summary>
public sealed class SettingsChoiceLabel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2) return base.MeasureOverride(availableSize);

        var full = InternalChildren[0];
        var brief = InternalChildren[1];
        // Hidden labels remain measurable when the window is widened or the language changes.
        full.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        bool compact = full.DesiredSize.Width > availableSize.Width;
        full.Visibility = compact ? Visibility.Hidden : Visibility.Visible;
        brief.Visibility = compact ? Visibility.Visible : Visibility.Hidden;
        if (!compact) return full.DesiredSize;

        brief.Measure(availableSize);
        return brief.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement label in InternalChildren)
            if (label.Visibility == Visibility.Visible) label.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
