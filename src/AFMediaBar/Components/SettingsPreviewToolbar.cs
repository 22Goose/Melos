using System.Windows;
using System.Windows.Controls;

namespace AFMediaBar.Components;

/// <summary>
/// 宽窗口把预览和状态开关并排放，窄窗口按实测宽度换行。
/// Keeps the preview beside its controls when space permits and wraps the controls below it on narrow screens.
/// </summary>
public sealed class SettingsPreviewToolbar : Panel
{
    private const double ColumnGap = 14;
    private const double Gap = 8;
    private const double RowGap = 4;
    private const double CaptionGap = 6;
    // Keep the 296-wide playing sample clear of the controls with 40 on either side plus both frame insets.
    private const double MinimumStage = 398;
    private double _stageReserve = MinimumStage;

    // 预留同一布局的播放宽度。切换到只有唱片的待机状态时，按钮不会跟着挪位置。
    // Reserve the playing width even in standby so the controls stay put across sample changes.
    internal void ReserveStage(double width)
    {
        double next = double.IsFinite(width) ? Math.Max(MinimumStage, width) : MinimumStage;
        if (next == _stageReserve) return;
        _stageReserve = next;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 4) return base.MeasureOverride(availableSize);
        var limit = new Size(availableSize.Width, double.PositiveInfinity);
        InternalChildren[1].Measure(limit);
        InternalChildren[2].Measure(limit);
        return Layout(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 4) Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange)
    {
        var stage = InternalChildren[0];
        var modes = InternalChildren[1];
        var shades = InternalChildren[2];
        var hint = InternalChildren[3];
        var a = modes.DesiredSize;
        var b = shades.DesiredSize;
        double options = Math.Max(a.Width, b.Width);
        double remaining = width - options - ColumnGap;
        bool split = double.IsFinite(width) && remaining >= _stageReserve;
        double preview = split ? remaining : width;
        if (!arrange)
        {
            var available = new Size(preview, double.PositiveInfinity);
            stage.Measure(available);
            hint.Measure(available);
        }
        var c = hint.DesiredSize;
        // 提示与悬停设置按钮共用一行，换行时仍按实际高度排版。
        // Reserve one action row for both hints and hover setup, but allow longer text to wrap.
        if (hint.Visibility != Visibility.Collapsed) c.Height = Math.Max(28, c.Height);
        var scene = stage.DesiredSize;
        if (split)
        {
            double controls = a.Height + (b.Height > 0 ? b.Height + RowGap : 0);
            double height = Math.Max(scene.Height, controls);
            if (arrange)
            {
                double x = preview + ColumnGap;
                double y = (height - controls) / 2;
                stage.Arrange(new Rect(0, (height - scene.Height) / 2, preview, scene.Height));
                modes.Arrange(new Rect(x, y, options, a.Height));
                shades.Arrange(new Rect(x + (options - b.Width) / 2, y + a.Height + RowGap, b.Width, b.Height));
                hint.Arrange(new Rect((preview - c.Width) / 2, height + CaptionGap, c.Width, c.Height));
            }
            return new Size(width, height + CaptionGap + c.Height);
        }

        if (arrange) stage.Arrange(new Rect(0, 0, width, scene.Height));
        double line = scene.Height + CaptionGap;
        var tools = a.Width + (b.Width > 0 ? Gap + b.Width : 0);
        var need = tools + Gap + c.Width;
        if (need <= width)
        {
            double height = Math.Max(Math.Max(a.Height, b.Height), c.Height);
            if (arrange)
            {
                modes.Arrange(new Rect(width - a.Width, line, a.Width, height));
                shades.Arrange(new Rect(width - tools, line, b.Width, height));
                hint.Arrange(new Rect(0, line, width - tools - Gap, height));
            }
            return new Size(Math.Max(scene.Width, need), line + height);
        }

        if (tools <= width)
        {
            var height = Math.Max(a.Height, b.Height);
            if (arrange)
            {
                shades.Arrange(new Rect(0, line, b.Width, height));
                modes.Arrange(new Rect(width - a.Width, line, a.Width, height));
                hint.Arrange(new Rect(0, line + height + RowGap, width, c.Height));
            }
            return new Size(Math.Max(scene.Width, Math.Max(tools, c.Width)), line + height + RowGap + c.Height);
        }

        // 特大字号时让三个按钮独占一行。 / Give the state buttons a full line at large text sizes.
        var together = b.Width + Gap + c.Width <= width;
        var rest = together ? Math.Max(b.Height, c.Height) : b.Height + RowGap + c.Height;
        if (arrange)
        {
            modes.Arrange(new Rect(0, line, width, a.Height));
            double top = line + a.Height + RowGap;
            shades.Arrange(new Rect(0, top, b.Width, together ? rest : b.Height));
            hint.Arrange(together
                ? new Rect(width - c.Width, top, c.Width, rest)
                : new Rect(0, top + b.Height + RowGap, width, c.Height));
        }
        return new Size(width, line + a.Height + RowGap + rest);
    }
}
