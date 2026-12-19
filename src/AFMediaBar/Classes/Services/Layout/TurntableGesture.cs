using AFMediaBar.Classes.Utils;
using Pixel = System.Drawing.Point;

namespace AFMediaBar.Classes.Services.Layout;

// Monitor rectangles and the cursor are physical pixels. A route is armed only
// by the user's movement; holding the card still can never commit a flight.
internal sealed class TurntableGesture(Pixel origin, IReadOnlyList<MonitorUtil.MonitorInfo> screens)
{
    internal IReadOnlyList<MonitorUtil.MonitorInfo> Screens => screens;
    internal bool FromCapsule { get; init; }
    private readonly Queue<(Pixel Point, long Tick)> _tail = new();
    private (Pixel Point, long Tick) _extreme;
    private readonly int _source = Find(screens, origin);
    internal MonitorUtil.MonitorInfo? Target { get; private set; }
    internal string Hint { get; private set; } = "Turntable.Keep";

    private static int Find(IReadOnlyList<MonitorUtil.MonitorInfo> monitors, Pixel p)
    {
        for (var i = 0; i < monitors.Count; i++)
        {
            var b = monitors[i].monitorArea;
            if (p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom) return i;
        }
        return -1;
    }

    internal void Sample(Pixel p, long tick)
    {
        var prior = Hint;
        var previous = Target;
        Target = null;
        Hint = "Turntable.Keep";
        if (_source < 0) return;
        while (_tail.TryPeek(out var first) && tick - first.Tick > 130) _tail.Dequeue();
        var home = screens[_source];
        double dpi = home.dpiX > 0 ? home.dpiX / 96d : 1;
        // A deliberate correction cancels momentum immediately. Retain the
        // turning point so an actual throw in the other direction still works.
        int stroke = prior == "Turntable.Right" ? 1 : prior == "Turntable.Left" ? -1 : 0;
        if (stroke != 0 && _tail.Count > 0 && (_extreme.Point.X - p.X) * stroke >= 8 * dpi)
        {
            _tail.Clear();
            if (tick - _extreme.Tick <= 130) _tail.Enqueue(_extreme);
            stroke = 0;
        }
        _tail.Enqueue((p, tick));
        if (stroke == 0 || (p.X - _extreme.Point.X) * stroke >= 0) _extreme = (p, tick);
        var current = Find(screens, p);
        if (current < 0) return;
        var here = screens[current];
        var b = here.monitorArea;
        double dx = (p.X - origin.X) / dpi, dy = (p.Y - origin.Y) / dpi;
        // A small dead band stops the destination flickering with fingertip tremor.
        double topBand = prior == "Turntable.Here" && previous?.deviceId == here.deviceId ? 26 : 16;
        if (p.Y < b.Top + topBand * Math.Max(1, here.dpiY / 96d) && dy < -42)
        {
            Hint = "Turntable.Here";
            Target = here;
            return;
        }

        // Read the last horizontal stroke, not the diagonal from the original
        // press. It is common to first pull straight up and only then flick.
        int flick = 0;
        foreach (var sample in _tail)
        {
            long elapsed = tick - sample.Tick;
            double run = p.X - sample.Point.X;
            if (elapsed < 22 || Math.Abs(run) < 90 * dpi || Math.Abs(run) / elapsed < 1.05 * dpi ||
                Math.Abs(run) <= 1.45 * Math.Abs(p.Y - sample.Point.Y)) continue;
            flick = Math.Sign(run);
            break;
        }

        var src = home.monitorArea;
        // A taskbar pull starts near the bottom. Its long vertical leg should
        // not disqualify a deliberate drop on the seam between two displays.
        bool lateralPull = FromCapsule && Math.Abs(dx) >= 54;
        if (current != _source)
        {
            // Crossing the seam counts as a throw only close to the seam or
            // with real horizontal momentum. Slow placement on screen 2 works.
            bool right = b.Left >= src.Right, left = b.Right <= src.Left;
            if (!right && !left) return;
            int direction = right ? 1 : -1;
            if (flick != direction)
            {
                if (flick != 0 || Math.Abs(dx) < 46) return;
                if (Math.Abs(p.X - (right ? b.Left : b.Right)) > Math.Max(1, here.dpiX / 96d) * 26) return;
                // On the far side the band uses that display's scale. A gap or
                // a vertically offset corner is not a shared screen edge.
                bool touching = (right ? b.Left == src.Right : b.Right == src.Left) &&
                    p.Y >= src.Top && p.Y < src.Bottom;
                if (Math.Abs(dx) < Math.Abs(dy) * .76 && !(lateralPull && touching)) return;
            }
            Target = here;
            Hint = right ? "Turntable.Right" : "Turntable.Left";
            return;
        }

        int sign = flick != 0 ? flick : Math.Sign(dx);
        double edge = sign > 0 ? src.Right - p.X : p.X - src.Left;
        bool needsSeam = flick == 0 && (Math.Abs(dx) < 54 || Math.Abs(dx) < Math.Abs(dy) * .76 || edge > 18 * dpi);
        if (needsSeam && (!lateralPull || edge > 26 * dpi)) return;
        double best = double.PositiveInfinity;
        foreach (var screen in screens)
        {
            var other = screen.monitorArea;
            if (other.Width <= 0 || other.Height <= 0) continue;
            double gap = sign > 0 ? other.Left - src.Right : src.Left - other.Right;
            if (gap < 0 || other.Bottom <= src.Top || other.Top >= src.Bottom) continue;
            if (needsSeam && (gap > 0 || p.Y < other.Top || p.Y >= other.Bottom)) continue;
            double score = gap + Math.Abs(p.Y - Math.Clamp((double)p.Y, other.Top, other.Bottom)) * 2;
            if (score >= best) continue;
            best = score;
            Target = screen;
            Hint = sign > 0 ? "Turntable.Right" : "Turntable.Left";
        }

    }
}

internal static class TurntableArm
{
    internal const double Length = 233.15, Mount = 215.35, Outer = 146.05, Inner = 60.325, Rest = -.05;
    internal const double Y = 121;
    internal static readonly double X = Math.Sqrt(Mount * Mount - Y * Y);
    internal static double Radius(double ratio) => Outer + (Inner - Outer) * Math.Clamp(ratio, 0, 1);
    internal static double Angle(double ratio)
    {
        double r = Radius(ratio);
        return Math.Atan2(X, Y) - Math.Acos((Length * Length + Mount * Mount - r * r) / (2 * Length * Mount));
    }

    internal static double RadiusAt(double angle) =>
        double.Hypot(X - Length * Math.Sin(angle), Y - Length * Math.Cos(angle));

    internal static double Progress(double angle) => Math.Clamp((Outer - RadiusAt(angle)) / (Outer - Inner), 0, 1);
    internal static double Delta(double a, double b) => Math.Atan2(Math.Sin(a - b), Math.Cos(a - b));
}
