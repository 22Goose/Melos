using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 任务栏归属依照 Shell 的物理边缘判断，不受胶囊排版方向或邻屏缩放影响。
/// Resolves a shell bar's physical edge independently of capsule layout and neighbouring display scales.
/// </summary>
internal static class TaskbarMonitorPolicy
{
    internal static LayoutOrientation PhysicalOrientation(RECT tray) =>
        tray.Bottom - tray.Top > tray.Right - tray.Left
            ? LayoutOrientation.Vertical
            : LayoutOrientation.Horizontal;

    // A hidden window can extend almost entirely onto an adjacent display. Among overlapping
    // displays, use the shell class, matching edge span and trigger strip before intersection area.
    internal static DisplayMonitorInfo? ResolveOwner(
        IReadOnlyList<DisplayMonitorInfo> monitors, RECT tray, bool? mainTaskbar)
    {
        if (monitors.Count == 1)
            return monitors[0];

        bool horizontal = PhysicalOrientation(tray) == LayoutOrientation.Horizontal;
        DisplayMonitorInfo? owner = null;
        (bool Shell, bool Span, bool Trigger, double Area) best = default;
        foreach (var monitor in monitors)
        {
            var bounds = monitor.MonitorArea;
            double width = Math.Min(bounds.Right, tray.Right) - Math.Max(bounds.Left, tray.Left);
            double height = Math.Min(bounds.Bottom, tray.Bottom) - Math.Max(bounds.Top, tray.Top);
            if (width <= 0 || height <= 0)
                continue;

            bool spansEdge = horizontal
                ? tray.Left == bounds.Left && tray.Right == bounds.Right
                : tray.Top == bounds.Top && tray.Bottom == bounds.Bottom;
            bool trigger = spansEdge && (horizontal ? height : width) <= TaskbarMotionPolicy.HiddenEdgePixels;
            var rank = (mainTaskbar == monitor.IsPrimary, spansEdge, trigger, width * height);
            if (owner is not null && rank.CompareTo(best) <= 0)
                continue;
            best = rank;
            owner = monitor;
        }
        return owner;
    }

    // WPF seeds the initial origin in primary-screen DIPs. Reserve enough physical space
    // for both that initial rectangle and a resize to the destination screen's DPI.
    internal static Point InitialOrigin(RECT tray, Rect monitor, Size size, double primaryScale, double targetScale)
    {
        var x = (double)tray.Left;
        var y = (double)tray.Top;
        if (!monitor.IsEmpty && monitor.Width > 0 && monitor.Height > 0)
        {
            var scale = double.IsFinite(targetScale) ? Math.Max(primaryScale, targetScale) : primaryScale;
            x = Math.Clamp(x, monitor.Left, Math.Max(monitor.Left, monitor.Right - size.Width * scale));
            y = Math.Clamp(y, monitor.Top, Math.Max(monitor.Top, monitor.Bottom - size.Height * scale));
        }
        return new Point(x / primaryScale, y / primaryScale);
    }
}
