using AFMediaBar.Classes.Models;
using System.Windows;

namespace AFMediaBar.Classes.Services;

/// <summary>把桌面物理坐标缩进屏幕选择器。 / Project physical desktop coordinates into the screen picker.</summary>
internal static class DisplayMapLayout
{
    // Physical coordinates already include monitor scaling. Applying DPI again would move
    // the portrait screen relative to its neighbour. Preserve gaps, offsets and aspect ratios.
    internal static Rect[] Arrange(IReadOnlyList<DisplayMonitorInfo> monitors)
    {
        if (monitors.Count < 2) return [];
        Rect desktop = Rect.Empty;
        foreach (var monitor in monitors)
        {
            if (monitor.MonitorArea.Width <= 0 || monitor.MonitorArea.Height <= 0) return [];
            desktop.Union(monitor.MonitorArea);
        }

        const double width = 192, height = 96, inset = 2;
        double scale = Math.Min(width / desktop.Width, height / desktop.Height);
        if (!double.IsFinite(scale) || scale <= 0) return [];
        double x = (width - desktop.Width * scale) / 2;
        double y = (height - desktop.Height * scale) / 2;
        var result = new List<Rect>(monitors.Count);
        foreach (var monitor in monitors)
        {
            Rect source = monitor.MonitorArea;
            double w = source.Width * scale - inset * 2;
            double h = source.Height * scale - inset * 2;
            // Mirrored displays and dense walls still have the full, keyboard-operable list.
            if (w < 34 || h < 32) return [];
            var rect = new Rect(x + (source.X - desktop.X) * scale + inset,
                                y + (source.Y - desktop.Y) * scale + inset, w, h);
            if (result.Any(rect.IntersectsWith)) return [];
            result.Add(rect);
        }
        return result.ToArray();
    }
}
