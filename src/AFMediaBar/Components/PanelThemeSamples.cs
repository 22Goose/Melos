using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Components;

// One set of stills per settings surface. Neither the samples nor their pixel maps retain album artwork.
internal sealed class PanelThemeSamples
{
    private readonly record struct Pigments(Color Base, Color Middle, Color Crest);
    private readonly record struct Map(int Width, int Height, byte[] Luma);
    private static readonly Lazy<Map> WaterMap = new(() => ReadMap(PlayerVisualTheme.Caustics));
    private static readonly Lazy<Map> AuroraMap = new(() => ReadMap(PlayerVisualTheme.Aurora));

    private readonly Pigments _water, _aurora;
    internal SolidColorBrush Stage { get; }
    internal SolidColorBrush Label { get; }
    internal SolidColorBrush Solid { get; }
    internal SolidColorBrush Ink { get; }
    internal BitmapSource Water { get; }
    internal BitmapSource Aurora { get; }

    private PanelThemeSamples(Color stage, Color label, Color solid, Pigments water, Pigments aurora, PanelThemeSamples? last)
    {
        Stage = Brush(stage);
        Label = Brush(label);
        Solid = Brush(solid);
        Ink = Brush(SolidCardThemePalette.ResolvePrimaryInk(solid));
        _water = water;
        _aurora = aurora;
        Water = last?._water == water ? last.Water : Colorize(WaterMap.Value, water);
        Aurora = last?._aurora == aurora ? last.Aurora : Colorize(AuroraMap.Value, aurora);
    }

    internal static PanelThemeSamples Apply(FrameworkElement host, ImageSource? art, FullPanelPresentationSettings preferences)
    {
        bool focus = preferences.UseFocusPalette && !SystemParameters.HighContrast;
        Color? accent = art is null ? null : PanelArtworkPalettePolicy.Resolve(art).Accent;
        Color stage = Color.FromRgb(21, 21, 21);
        if (accent is { } color)
        {
            var field = PanelColorFieldPolicy.Resolve(art, color);
            stage = (focus ? PanelColorFieldPolicy.Soften(field) : field).FieldMid;
        }
        var label = accent ?? Color.FromRgb(220, 220, 220);
        var solid = SolidCardThemePalette.ResolveEffectiveSolidColor(art, preferences, focus);
        var water = Resolve(PlayerVisualTheme.Caustics, preferences.CausticsMaterial);
        var aurora = Resolve(PlayerVisualTheme.Aurora, preferences.AuroraMaterial);
        var last = host.Resources[typeof(PanelThemeSamples)] as PanelThemeSamples;
        if (last != null && last.Stage.Color == stage && last.Label.Color == label && last.Solid.Color == solid &&
            last._water == water && last._aurora == aurora) return last;

        var next = new PanelThemeSamples(stage, label, solid, water, aurora, last);
        host.Resources[typeof(PanelThemeSamples)] = next;
        return next;

        Pigments Resolve(PlayerVisualTheme theme, GradFlowMaterialSettings material)
        {
            var (main, ground, crest) = GradFlowSurface.ResolveMaterialColors(theme, material, accent, focus);
            return new(GradFlowSurface.FromPoint(ground), GradFlowSurface.FromPoint(main), GradFlowSurface.FromPoint(crest));
        }
    }

    internal BitmapSource? Texture(PlayerVisualTheme theme) => theme switch
    {
        PlayerVisualTheme.Caustics => Water,
        PlayerVisualTheme.Aurora => Aurora,
        _ => null
    };

    private static SolidColorBrush Brush(Color color)
    {
        var result = new SolidColorBrush(color);
        result.Freeze();
        return result;
    }

    // Preserve the original water and aurora patterns. A palette change only needs 256 new entries.
    private static Map ReadMap(PlayerVisualTheme theme)
    {
        var gray = new FormatConvertedBitmap(PanelThemeSwatch.Texture(theme)!, PixelFormats.Gray8, null, 0);
        var data = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyPixels(data, gray.PixelWidth, 0);
        return new(gray.PixelWidth, gray.PixelHeight, data);
    }

    private static BitmapSource Colorize(Map map, Pigments colors)
    {
        var entries = new Color[256];
        for (int i = 0; i < entries.Length; i++)
        {
            double v = i / 255.0;
            entries[i] = v < 0.57 ? Mix(colors.Base, colors.Middle, v / 0.57)
                : Mix(colors.Middle, colors.Crest, (v - 0.57) / 0.43);
        }
        var result = BitmapSource.Create(map.Width, map.Height, 96, 96, PixelFormats.Indexed8,
            new BitmapPalette(entries), map.Luma, map.Width);
        result.Freeze();
        return result;

        static Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
}
