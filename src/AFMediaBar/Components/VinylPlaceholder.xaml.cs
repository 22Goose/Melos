using System.Windows.Controls;
using System.Windows.Media;

namespace AFMediaBar.Components;

/// <summary>
/// 任务栏与设置预览共用的静态唱片，交互和可见性由外层控件负责。
/// Static vinyl shared by the taskbar and its preview. The parent owns input and visibility.
/// </summary>
internal partial class VinylPlaceholder : Grid
{
    public VinylPlaceholder() => InitializeComponent();

    private static SolidColorBrush CreateFrozenSolidBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // The same neutral record reads on either taskbar, including forced text colors.
    private static readonly Lazy<DrawingBrush> Record = new(DrawRecord);
    private static readonly SolidColorBrush RecordRim = CreateFrozenSolidBrush(Color.FromRgb(0x84, 0x84, 0x84));
    private static readonly Point DiscCenter = new(50, 50);
    private sealed record ContrastDisc(
        (SolidColorBrush Paper, SolidColorBrush Ink, SolidColorBrush Label, SolidColorBrush Hole) Colors, DrawingBrush Brush);
    private static ContrastDisc? _contrastDisc;

    private static DrawingBrush FrozenDrawing<T>(T palette, Action<DrawingContext, T> draw)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open()) draw(dc, palette);
        var brush = new DrawingBrush(group);
        brush.Freeze();
        return brush;
    }

    private static void Groove(DrawingContext dc, Brush ink, double width, string arc)
    {
        var pen = new Pen(ink, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, Geometry.Parse(arc));
    }

    private static DrawingBrush DrawRecord() => FrozenDrawing(DiscCenter, static (dc, center) =>
    {
        // Neutral vinyl. The two soft reflections follow the grooves without a hard sector edge.
        static Color Gray(byte level, byte alpha = 255) => Color.FromArgb(alpha, level, level, level);
        static LinearGradientBrush Tone(Point from, Point to, params (byte Level, double At)[] stops)
        {
            var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = from, EndPoint = to };
            foreach (var stop in stops) brush.GradientStops.Add(new GradientStop(Gray(stop.Level), stop.At));
            return brush;
        }
        static RadialGradientBrush Sheen(double angle, byte strength)
        {
            var brush = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                GradientOrigin = new Point(88, 50), Center = new Point(88, 50),
                RadiusX = 34, RadiusY = 19,
                Transform = new RotateTransform(angle, 50, 50)
            };
            brush.GradientStops.Add(new(Gray(255, strength), 0));
            brush.GradientStops.Add(new(Gray(255, (byte)(strength * .80)), .20));
            brush.GradientStops.Add(new(Gray(255, (byte)(strength * .36)), .48));
            brush.GradientStops.Add(new(Gray(255, 0), 1));
            return brush;
        }

        dc.DrawRectangle(Tone(new(8, 15), new(92, 85), (46, 0), (19, .28), (8, .68), (29, 1)), null, new Rect(0, 0, 100, 100));
        dc.DrawEllipse(Sheen(219, 93), null, center, 48, 48);
        dc.DrawEllipse(Sheen(39, 62), null, center, 48, 48);
        var groove = new Pen(new SolidColorBrush(Gray(255, 22)), 1.15);
        foreach (double radius in new[] { 25.5, 32.5, 39.5, 44 })
            dc.DrawEllipse(null, groove, center, radius, radius);
        dc.DrawEllipse(Tone(new(42, 32), new(58, 67), (252, 0), (226, .65), (210, 1)), null, center, 17.8, 17.8);
        dc.DrawEllipse(new SolidColorBrush(Gray(13)), null, center, 4.1, 4.1);
    });

    private static DrawingBrush ContrastRecord()
    {
        // A user can switch contrast themes without leaving high contrast. Keep only the current palette.
        var colors = (Paper: SystemColors.WindowBrush, Ink: SystemColors.WindowTextBrush,
            Label: SystemColors.HighlightBrush, Hole: SystemColors.HighlightTextBrush);
        if (_contrastDisc is { } cached && cached.Colors == colors) return cached.Brush;
        var brush = FrozenDrawing(colors, static (dc, palette) =>
        {
            dc.DrawRectangle(palette.Ink, null, new Rect(0, 0, 100, 100));
            Groove(dc, palette.Paper, 3.8, "M11.2236,51.3541 A38.8,38.8 0 0 1 37.368,13.3139");
            Groove(dc, palette.Paper, 3.8, "M88.7764,48.6459 A38.8,38.8 0 0 1 62.632,86.6861");
            dc.DrawEllipse(palette.Paper, null, DiscCenter, 24.5, 24.5);
            dc.DrawEllipse(palette.Label, null, DiscCenter, 19.5, 19.5);
            dc.DrawEllipse(palette.Hole, null, DiscCenter, 4.8, 4.8);
        });
        _contrastDisc = new(colors, brush);
        return brush;
    }

    private static readonly SolidColorBrush LightArtworkEdge = CreateFrozenSolidBrush(Color.FromArgb(0x12, 255, 255, 255));
    private static readonly SolidColorBrush DarkArtworkEdge = CreateFrozenSolidBrush(Color.FromArgb(0x14, 32, 32, 32));

    internal static Brush RimBrush(bool dark, bool highContrast, bool hasArtwork)
    {
        if (highContrast) return SystemColors.WindowTextBrush;
        if (!hasArtwork) return RecordRim;
        return dark ? LightArtworkEdge : DarkArtworkEdge;
    }

    internal void ApplyAppearance(bool highContrast)
    {
        var surface = highContrast ? ContrastRecord() : Record.Value;
        if (!ReferenceEquals(PlaceholderDiscSurface.Fill, surface))
            PlaceholderDiscSurface.Fill = surface;
    }
}
