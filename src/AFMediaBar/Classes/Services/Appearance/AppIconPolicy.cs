using System.Windows.Media;
using Wpf.Ui.Appearance;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 窗口与托盘使用蓝白唱片。仅在系统高对比度下分别挑选适合底色的单色图形。
/// Windows and the tray share the blue record. High contrast uses separate monochrome, surface-aware variants.
/// </summary>
public static class AppIconPolicy
{
    /// <summary>蓝白唱片。 / Full-color record mark.</summary>
    public const string ArtworkUri = "pack://application:,,,/AFMediaBar;component/Assets/Melos.ico";

    /// <summary>深色图形（给浅色背景）。/ Dark artwork, for light backgrounds.</summary>
    public const string DarkArtworkUri = "pack://application:,,,/AFMediaBar;component/Assets/icon_dark.ico";

    /// <summary>白色图形（给深色背景）。/ White artwork, for dark backgrounds.</summary>
    public const string LightArtworkUri = "pack://application:,,,/AFMediaBar;component/Assets/icon_white.ico";

    public const string DarkTrayArtworkUri = "pack://application:,,,/AFMediaBar;component/Assets/tray_dark.ico";
    public const string LightTrayArtworkUri = "pack://application:,,,/AFMediaBar;component/Assets/tray_white.ico";

    /// <summary>高对比度按实际窗口底色选择图形。 / Use the actual window color in high contrast.</summary>
    public static string ResolveArtworkUri(ApplicationTheme theme, Color systemWindowColor) =>
        theme != ApplicationTheme.HighContrast ? ArtworkUri :
        IsDark(systemWindowColor) ? LightArtworkUri : DarkArtworkUri;

    /// <summary>
    /// 颜色是否算深色：按人眼对三通道的敏感度加权后与中灰比较。
    /// Whether a colour counts as dark: the three channels are weighted by human sensitivity and compared against mid grey.
    /// </summary>
    /// <param name="color">待判定的颜色。/ Colour to test.</param>
    public static bool IsDark(Color color) =>
        ((299 * color.R) + (587 * color.G) + (114 * color.B)) / 1000 < 128;

    /// <summary>
    /// 高对比度托盘优先跟随任务栏，系统主题不可用时使用实际窗口底色。
    /// In high contrast, follow the taskbar mode when available, otherwise use the system window color.
    /// </summary>
    public static string ResolveTrayArtworkUri(
        WindowsThemeDetector.ThemeMode systemTheme,
        ApplicationTheme applicationTheme,
        Color systemWindowColor)
    {
        if (applicationTheme != ApplicationTheme.HighContrast) return ArtworkUri;

        var darkTaskbar = systemTheme switch
        {
            WindowsThemeDetector.ThemeMode.Dark => true,
            WindowsThemeDetector.ThemeMode.Light => false,
            _ => IsDark(systemWindowColor)
        };
        return darkTaskbar ? LightTrayArtworkUri : DarkTrayArtworkUri;
    }
}
