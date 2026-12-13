using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace AFMediaBar.Components;

/// <summary>
/// 设置行先给右侧控件分配自然宽度，说明列太窄时才把控件放到下一行。
/// Reserves the control's natural width and moves it below the label only when the text column gets too narrow.
/// </summary>
public sealed class SettingsRowPanel : Panel
{
    private const double ColumnGap = 12;
    private const double RowGap = 7;
    private bool _twoRows;

    public static readonly DependencyProperty StackedProperty = SettingsRow.StackedProperty.AddOwner(
        typeof(SettingsRowPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public bool Stacked
    {
        get => (bool)GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2) return base.MeasureOverride(availableSize);

        var label = InternalChildren[0];
        var control = InternalChildren[1];
        control.Measure(availableSize);
        var action = control.DesiredSize;
        double room = availableSize.Width - action.Width - ColumnGap;
        double em = (TemplatedParent as SettingsRow)?.TitleFontSize ?? TextElement.GetFontSize(label);

        // 很短的标题即使不足七个字宽也能并排。只在窄列下试量一次整行。
        // Short labels can still fit below seven em. Only probe the full width for narrow columns.
        _twoRows = Stacked || room <= 0;
        if (_twoRows || room < 7 * em)
        {
            label.Measure(availableSize);
            _twoRows |= label.DesiredSize.Width > room;
        }
        if (!_twoRows)
            label.Measure(new Size(room, availableSize.Height));

        var text = label.DesiredSize;
        return _twoRows
            ? new Size(Math.Max(text.Width, action.Width), text.Height + RowGap + action.Height)
            : new Size(text.Width + ColumnGap + action.Width, Math.Max(text.Height, action.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2) return base.ArrangeOverride(finalSize);

        var label = InternalChildren[0];
        var control = InternalChildren[1];
        if (_twoRows)
        {
            double y = label.DesiredSize.Height + RowGap;
            label.Arrange(new Rect(0, 0, finalSize.Width, label.DesiredSize.Height));
            control.Arrange(new Rect(0, y, finalSize.Width, Math.Max(0, finalSize.Height - y)));
        }
        else
        {
            double x = Math.Max(0, finalSize.Width - control.DesiredSize.Width);
            label.Arrange(new Rect(0, 0, Math.Max(0, x - ColumnGap), finalSize.Height));
            control.Arrange(new Rect(x, 0, finalSize.Width - x, finalSize.Height));
        }
        return finalSize;
    }
}
