using AFMediaBar.Classes.Utils;

namespace AFMediaBar.Classes.Services.Layout;

internal enum CapsuleLesson { Lift, Focus, Throw, Dock }

internal readonly record struct CapsuleGuideFrame(CapsuleLesson Lesson, int Index, double Fraction,
    double Travel, double Pressure, double Reveal, double Angle, double Opacity, double Squeeze, double Approach);

// The first beat holds for longer than the real threshold. A preview pauses at
// each destination so the release, rather than the flight, explains the result.
internal static class CapsuleGuideTimeline
{
    internal const int LiftMs = 3600, FocusMs = 3320, RouteMs = 2850;
    internal static int Duration(int side) => LiftMs + FocusMs + (side == 0 ? 1 : 2) * RouteMs;

    private static int Start(int index) => index switch
    {
        0 => 0, 1 => LiftMs, _ => LiftMs + FocusMs + (index - 2) * RouteMs
    };

    private static (int Down, int Lift, int Drop, int Release) Beats(int index, int count)
    {
        int down = index == 0 ? 500 : 260;
        int lift = down + CapsuleCardGesture.HoldMs + (index == 0 ? 240 : 0);
        int drop = lift + (index == 2 && count == 4 ? 430 : 1010);
        return (down, lift, drop, drop + (index == 1 ? 285 : 0));
    }

    internal static int Neighbor(Rect source, IReadOnlyList<MonitorUtil.MonitorInfo> monitors)
    {
        bool left = false;
        foreach (var monitor in monitors)
        {
            var other = monitor.monitorArea;
            if (other.Width <= 0 || other.Height <= 0 || other.Bottom <= source.Top || other.Top >= source.Bottom) continue;
            if (other.Left >= source.Right) return 1;
            if (other.Right <= source.Left) left = true;
        }
        return left ? -1 : 0;
    }

    internal static CapsuleGuideFrame Sample(double ms, int side, bool reduced)
    {
        ms = Math.Clamp(ms, 0, Duration(side));
        int count = side == 0 ? 3 : 4;
        int index = 0;
        while (index + 1 < count && ms >= Start(index + 1)) index++;
        var lesson = index == 0 ? CapsuleLesson.Lift : index == 1 ? CapsuleLesson.Focus :
            index == count - 1 ? CapsuleLesson.Dock : CapsuleLesson.Throw;
        double local = ms - Start(index);
        double t = local / (Start(index + 1) - Start(index));
        if (reduced) return new(lesson, index, 1, .52, 1, 0, 0, 1, .046, 1);
        var (down, lift, drop, release) = Beats(index, count);
        bool flick = lesson == CapsuleLesson.Throw;
        // Release on the fast part of the lateral stroke, before the seam.
        // The flight after that is the player's own CapsuleFlight curve.
        double stroke = Math.Clamp((local - lift) / (drop - lift), 0, 1);
        double travel = flick ? stroke * stroke : Ease(stroke);
        double letGo = Ease((local - release) / 210);
        double held = local - down;
        double press = Ease(held / 150) * (1 - letGo);
        double squeeze = (.021 * Ease(held / 84) + .053 * Ease((held - 84) / 181)
            - .028 * Ease((held - 265) / 127)) * (1 - letGo);
        double reveal = lesson is CapsuleLesson.Focus or CapsuleLesson.Throw ?
            Math.Clamp((local - release) / (flick ? 630 : 475), 0, 1) : 0;
        double alpha = Ease(ms / 180) * Ease((Duration(side) - ms) / 230);
        // Integrate the extra spin, keeping the cover angle continuous across cuts.
        double degrees = ms * .028;
        for (int i = 0; i <= index; i++)
        {
            var beat = Beats(i, count);
            double sinceStart = ms - Start(i);
            degrees += (.001 * CapsuleCardGesture.HeldSpeed - .028) *
                (Ramp(sinceStart - beat.Down) - Ramp(sinceStart - beat.Release));
        }
        return new(lesson, index, t, travel, press, reveal, degrees, alpha, squeeze, Ease(local / down));
    }

    private static double Ramp(double ms)
    {
        double t = Math.Clamp(ms, 0, CapsuleCardGesture.PressMs);
        return t * t / (2 * CapsuleCardGesture.PressMs) + Math.Max(0, ms - t);
    }

    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
