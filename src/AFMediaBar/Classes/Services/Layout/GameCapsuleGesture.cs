using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Utils;
using Pixel = System.Drawing.Point;

namespace AFMediaBar.Classes.Services.Layout;

internal static class GameCapsuleGesture
{
    internal static bool ShouldDock(int clickCount, int resizeEdge, bool onPlaybackButton) =>
        clickCount == 2 && resizeEdge == 0 && !onPlaybackButton;

    // Choose the axis before the existing taskbar move handler takes capture.
    internal static bool IsPull(Pixel origin, Pixel point, TaskbarEdge edge, double dpi)
    {
        double dx = point.X-origin.X, dy = point.Y-origin.Y;
        double inward = edge switch
        {
            TaskbarEdge.Top => dy, TaskbarEdge.Left => dx, TaskbarEdge.Right => -dx, _ => -dy
        };
        double along = edge is TaskbarEdge.Left or TaskbarEdge.Right ? dy : dx;
        return inward >= 4*Math.Max(1,dpi) && inward > Math.Abs(along);
    }

    // While held, the same capsule can bridge a real horizontal seam.
    // Reserve the gutter for the outer edges and for the final drop.
    internal static Rect DragBounds(Rect display, IReadOnlyList<MonitorUtil.MonitorInfo> screens,
        double top, double height)
    {
        double left = display.Left, right = display.Right;
        for (int i = 0; i < screens.Count; i++)
        {
            var neighbor = screens[i].monitorArea;
            if (neighbor.Top > top || neighbor.Bottom < top+height) continue;
            if (neighbor.Right == display.Left) left = neighbor.Left;
            if (neighbor.Left == display.Right) right = neighbor.Right;
        }
        return new Rect(left,display.Top,right-left,display.Height);
    }

    internal static int FitWidth(double requested, Rect workArea, double dpi)
    {
        int available = Math.Max(1, (int)Math.Floor((workArea.Width - 2 * Math.Round(10 * dpi)) / dpi));
        return Math.Min(available, (int)Math.Round(Math.Clamp(requested,
            TaskbarExperienceSettings.MinimumFloatingCapsuleWidth, TaskbarExperienceSettings.MaximumFloatingCapsuleWidth)));
    }

    // Use the original rectangle on every move. Rounding the last delta instead
    // would accumulate drift at fractional DPI and lose small mouse movements.
    internal static Pixel ResizeOrigin(Pixel origin, Size before, Size after, int edge, Rect workArea, double dpi)
    {
        var point = new Pixel(origin.X + (edge < 0 ? (int)Math.Round((before.Width - after.Width) * dpi) : 0),
            origin.Y + (int)Math.Round((before.Height - after.Height) * dpi / 2));
        return Constrain(point, workArea, (int)Math.Ceiling(after.Width * dpi), (int)Math.Ceiling(after.Height * dpi), dpi);
    }

    internal static Pixel Constrain(Pixel target, Rect display, int width, int height, double dpi)
    {
        int gutter = (int)Math.Round(10*dpi);
        int left = (int)display.Left+gutter, top = (int)display.Top+gutter;
        return new(Math.Clamp(target.X,left,Math.Max(left,(int)display.Right-width-gutter)),
            Math.Clamp(target.Y,top,Math.Max(top,(int)display.Bottom-height-gutter)));
    }
}
