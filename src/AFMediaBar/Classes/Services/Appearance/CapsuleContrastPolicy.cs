using System.Windows.Media;
using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 胶囊实际叠色与设置预览共用的文字颜色规则。 / Text contrast shared by the taskbar capsule and its preview.
/// </summary>
internal static class CapsuleContrastPolicy
{
    internal static readonly Color CoverlessAccent = Color.FromRgb(0x93, 0x93, 0x93);
    internal static readonly Color DarkText = Color.FromRgb(0x1C, 0x1C, 0x1C);

    // Also used for the two simulated taskbars, before the first background sample is available.
    internal static Color ReferenceTaskbar(bool dark) =>
        dark ? Color.FromRgb(0x23, 0x23, 0x23) : Color.FromRgb(0xEF, 0xEF, 0xEF);

    internal static Color Composite(Color top, Color surface, double opacity = 1)
    {
        double alpha = top.A / 255.0 * opacity;
        byte Mix(byte front, byte back) => (byte)Math.Round(front * alpha + back * (1 - alpha));
        return Color.FromRgb(Mix(top.R, surface.R), Mix(top.G, surface.G), Mix(top.B, surface.B));
    }

    internal static bool Legible(Color ink, Color fill, Color backdrop, double opacity)
    {
        var background = Composite(fill, backdrop, opacity);
        return PanelArtworkPalettePolicy.ContrastRatio(Composite(ink, background), background) >= 4.5;
    }

    internal const double ShadowOpacity = 0.85;
    internal readonly record struct ClearSurface(Color Background, bool LightText, bool Shadow);
    internal readonly record struct ClearInk(Color Title, Color Lyric, bool LightText);

    internal static ClearSurface? SampleClearSurface(PlayerForegroundDecision sample)
    {
        if ((sample.ExposedBackground ?? sample.InteriorBackground) is not { } background) return null;
        // Keep the sample's hysteresis unless even an opaque black or white stroke is too faint.
        bool light = sample.UsesLightText;
        if (!Legible(light ? Colors.White : Colors.Black, Colors.Transparent, background, 1)) light = !light;
        return new ClearSurface(background, light, sample.NeedsContrastShadow);
    }

    internal static ClearInk InkOnClearSurface(ClearSurface surface, PanelColorFieldPolicy.ColorFieldPalette? palette,
        ClearInk? previous = null)
    {
        var (background, light, shadow) = surface;
        // Reuse only on a fresh sample of the same presentation. A new cover starts from its own colors.
        if (previous is { } old && light != old.LightText && Legible(old.Title, Colors.Transparent, background, 1))
            return new(old.Title, old.Title, old.LightText);

        // Reserve contrast for the rim and rounding. A higher threshold to restore a pigment prevents
        // alternating between paints when the sampled gray changes by one level.
        bool Readable(Color ink, Color underInk, Color? current) =>
            PanelArtworkPalettePolicy.ContrastRatio(Composite(ink, underInk), background) >=
            (current.HasValue && current != ink ? 4.80 : 4.65);

        var backdrop = shadow ? Composite(light ? Colors.Black : Colors.White, background, ShadowOpacity) : background;
        var title = light ? Colors.White : Colors.Black;
        if (palette is { } field && field.IsLightSurface != light && Readable(field.DockInk, backdrop, previous?.Title))
            title = field.DockInk;
        else if (!light && Readable(DarkText, backdrop, previous?.Title))
            title = DarkText;

        // Lyrics replace the title with a different pigment and no contrast shadow.
        var lyric = palette is { } album && album.IsLightSurface != light && Readable(album.LyricSung, background, previous?.Lyric)
            ? album.LyricSung : title;
        return new(title, lyric, light);
    }

    internal static Color SolidInk(Color fill, Color backdrop, PlayerForegroundMode mode)
    {
        if (mode == PlayerForegroundMode.LightText) return Colors.White;
        if (mode == PlayerForegroundMode.DarkText) return DarkText;

        var surface = Composite(fill, backdrop);
        // Keep the normal charcoal on light fills. Around mid-grey both charcoal
        // and white can fall below 4.5, so use opaque black in that narrow band.
        if (PanelArtworkPalettePolicy.ContrastRatio(DarkText, surface) >= 4.5) return DarkText;
        return PanelArtworkPalettePolicy.ContrastRatio(Colors.White, surface) >= 4.5 ? Colors.White : Colors.Black;
    }
}
