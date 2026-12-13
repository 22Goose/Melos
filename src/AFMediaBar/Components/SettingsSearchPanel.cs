using System.Windows;
using System.Windows.Controls;

namespace AFMediaBar.Components;

/// <summary>
/// 给搜索框和分组按钮分配独立的点击区域。字体放大后，两段文字放不下就分行。
/// Gives search and group browsing separate hit targets, stacking them when the labels no longer fit.
/// </summary>
public sealed class SettingsSearchPanel : Panel
{
    private static readonly DependencyPropertyKey IsStackedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsStacked), typeof(bool), typeof(SettingsSearchPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty IsStackedProperty = IsStackedPropertyKey.DependencyProperty;
    public bool IsStacked => (bool)GetValue(IsStackedProperty);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2 || InternalChildren[0] is not TextBox input)
            return base.MeasureOverride(availableSize);

        var button = InternalChildren[1];
        button.Measure(availableSize);
        var action = button.DesiredSize;
        bool empty = input.Text.Length == 0;
        // Only the empty field has a label to measure. A long query stays in its own scroll viewer.
        input.Measure(new Size(empty ? double.PositiveInfinity : Math.Max(0, availableSize.Width - action.Width),
            availableSize.Height));
        var field = input.DesiredSize;
        bool stack = empty && field.Width + action.Width > availableSize.Width;
        if (IsStacked != stack)
            SetValue(IsStackedPropertyKey, stack);
        return stack
            ? new Size(Math.Max(field.Width, action.Width), field.Height + action.Height)
            : new Size(field.Width + action.Width, Math.Max(field.Height, action.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2)
            return base.ArrangeOverride(finalSize);

        var input = InternalChildren[0];
        var button = InternalChildren[1];
        var width = IsStacked ? finalSize.Width : Math.Max(0, finalSize.Width - button.DesiredSize.Width);
        var height = IsStacked ? Math.Min(finalSize.Height, input.DesiredSize.Height) : finalSize.Height;
        input.Arrange(new Rect(0, 0, width, height));
        button.Arrange(IsStacked
            ? new Rect(0, height, finalSize.Width, finalSize.Height - height)
            : new Rect(width, 0, finalSize.Width - width, finalSize.Height));
        return finalSize;
    }
}
