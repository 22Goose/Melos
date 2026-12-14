using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AFMediaBar.Components;

/// <summary>卡片内音量刻度和定位游标，共用原有滑条命中区。 / Inline volume ticks and seek cursor over the native slider.</summary>
public sealed class PanelCueScale : Control
{
    /// <summary>归一化位置。 / Normalized position.</summary>
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(PanelCueScale),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>预览位置或音量百分比。 / Cue position or volume percentage.</summary>
    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    /// <summary>音量用递增刻度。 / Use ascending ticks for volume.</summary>
    public bool IsVolume { get; init; }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2 || !double.IsFinite(Fraction)) return;
        double progress = Math.Clamp(IsVolume ? Fraction / 100 : Fraction, 0, 1);
        if (IsVolume)
        {
            int count = Math.Clamp((int)(w / 3.2), 2, 48);
            int filled = (int)Math.Round(progress * count);
            for (int i = 0; i < count; i++)
            {
                if (i == filled) dc.PushOpacity(0.30);
                double t = (double)i / (count - 1);
                Tick(0.7 + (w - 1.4) * t, 1.25, 4 + t * 10);
            }
            if (filled < count) dc.Pop();
        }
        else
        {
            // A symmetric scale around the actual target, independent of audio capture.
            double center = 1 + (w - 2) * progress;
            for (int i = -14; i <= 14; i++)
            {
                double x = center + i * 3;
                if (x < 0.8 || x > w - 0.8) continue;
                double weight = 1 - Math.Abs(i) / 15.0;
                dc.PushOpacity(weight);
                Tick(x, i == 0 ? 1.6 : 1, i == 0 ? 13 : 3 + (i % 3 == 0 ? 7 : 4) * weight);
                dc.Pop();
            }
        }

        void Tick(double x, double width, double height) =>
            dc.DrawRoundedRectangle(Foreground, null, new Rect(x - width / 2, (h - height) / 2, width, height), width / 2, width / 2);
    }
}
