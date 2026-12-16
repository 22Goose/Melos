using PixelPoint = System.Drawing.Point;
using PixelRect = System.Drawing.Rectangle;

namespace AFMediaBar.Classes.Services.Layout;

// All input coordinates are physical pixels. Before the hold expires, ordinary
// along-bar movement belongs to taskbar positioning, even on a high-DPI display.
internal static class CapsuleCardGesture
{
    internal const int HoverMs = 300;
    internal const int HoldMs = 350;

    internal static bool WithinSlop(PixelPoint down, PixelPoint now, double dpi) =>
        Math.Max(Math.Abs(now.X - down.X), Math.Abs(now.Y - down.Y)) < 4 * Math.Max(1, dpi);

    internal static double InwardDistance(PixelRect bar, TaskbarEdge edge, PixelPoint cursor, double dpi) =>
        (edge switch
        {
            TaskbarEdge.Top => cursor.Y - bar.Bottom,
            TaskbarEdge.Left => cursor.X - bar.Right,
            TaskbarEdge.Right => bar.Left - cursor.X,
            _ => bar.Top - cursor.Y
        }) / Math.Max(1, dpi);

    // Once outside the taskbar the pointer can turn back or cross onto another monitor.
    internal static bool CanDrop(double distance, bool alreadyOutside, bool overBar) =>
        !overBar && (alreadyOutside || distance >= 16);

    internal static double Reveal(double distance)
    {
        var t = Math.Clamp((distance - 16) / 130, 0, 1);
        return 0.63 + 0.33 * (1 - Math.Pow(1 - t, 2));
    }

    internal static PixelPoint Place(PixelPoint cursor, DesktopCardWorkArea monitor, Size size)
    {
        static int Align(int center, int min, int max, uint dpi, double dip)
        {
            int length = (int)Math.Ceiling(dip * (dpi == 0 ? 96 : dpi) / 96.0);
            return Math.Clamp(center - length / 2, min, Math.Max(min, max - length));
        }
        var area = monitor.Bounds;
        return new(Align(cursor.X, area.Left, area.Right, monitor.DpiX, size.Width),
            Align(cursor.Y, area.Top, area.Bottom, monitor.DpiY, size.Height));
    }
}
