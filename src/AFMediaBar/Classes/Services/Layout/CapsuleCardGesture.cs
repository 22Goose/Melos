using PixelPoint = System.Drawing.Point;
using PixelRect = System.Drawing.Rectangle;

namespace AFMediaBar.Classes.Services.Layout;

internal readonly record struct LiftedAlbum(double Radius, double Angle, Point CenterOnScreen);

// All input coordinates are physical pixels. Before the hold expires, ordinary
// along-bar movement belongs to taskbar positioning, even on a high-DPI display.
internal static class CapsuleCardGesture
{
    internal const int HoverMs = 300;
    internal const int HoldMs = 350;
    // Start folding while the button is still down. An inward pull can lift sooner.
    internal const int PressMs = 158;
    // A stationary press can prepare the transparent window during the existing fold.
    // Directional pulls still bypass the wait. An ordinary click never has to wait for a timer.
    internal static int RemainingHold(long elapsedMs) => (int)Math.Clamp(HoldMs - elapsedMs, 0, HoldMs);
    internal const int FoldMs = 252;
    internal const int SpinPeriodMs = 1800;
    internal const double HeldSpeed = 360000d / SpinPeriodMs;

    // The regular player transform keeps spinning while the hand winds up.
    // Add only the missing angular velocity, in degrees per second.
    internal static double PressDegrees(double currentSpeed) => (HeldSpeed - currentSpeed) * PressMs / 2000;

    internal static double CoastDegrees(double targetSpeed, int duration, double t) =>
        (HeldSpeed + (targetSpeed - HeldSpeed) * t / 2) * t * duration / 1000;

    internal static double PressScale(double width) => 1 - Math.Min(.036, 10 / Math.Max(1, width));

    internal static (double Left, double Width) FoldTarget(Rect bounds, double diameter, double cursorX)
    {
        double width = Math.Min(bounds.Width, Math.Max(bounds.Height + 6, diameter + 14));
        return (Math.Clamp(cursorX - width / 2, bounds.Left, bounds.Left + (bounds.Width - width)), width);
    }

    // A short acceleration followed by a longer coast. Keep the disc and
    // its edge on exactly the same curve, including wide/large-text capsules.
    private static double Gather(double t)
    {
        t = Math.Clamp(t, 0, 1);
        double u = 1 - t;
        return 1 - u * u * u * (1 + 3 * t);
    }

    internal static double DiscTravel(double t) => Gather((t - .055) / .945);

    // The tail closes first. The other edge follows the centre of the moving disc.
    internal static Rect FoldBounds(Size size, double left, double width, double t)
    {
        double near = DiscTravel(t);
        double far = Gather(t / .88);
        double x = left * near;
        return new Rect(x, 0, size.Width + (left + width - size.Width) * far - x, size.Height);
    }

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
    // An intentional long hold can leave the tray slowly. Keep the wider
    // guard for a quick sweep so an ordinary press near the rim cannot tear it off.
    internal static bool CanDrop(double distance, bool alreadyOutside, bool overBar, bool longPress = false) =>
        !overBar && (alreadyOutside || distance >= (longPress ? 4 : 16));

    internal static double Reveal(double distance)
    {
        var t = Math.Clamp((distance - 16) / 130, 0, 1);
        return 0.63 + 0.33 * (1 - Math.Pow(1 - t, 2));
    }

    // Distance is measured from the inner taskbar edge, in DIPs. The same
    // curve runs in reverse when the hand changes direction.
    internal static double PullPhase(double distance, double scale = 1) =>
        Math.Clamp((distance - 16) / (270 * scale), 0, 1);

    // Integral of a trapezoidal velocity profile. The middle of the stroke
    // grows a fixed distance per unit of hand movement, with soft endpoints.
    private static double Stroke(double t, double ramp, double coast)
    {
        t = Math.Clamp(t, 0, 1);
        double area = 1 - (ramp + coast) / 2;
        if (t < ramp) return t * t / (2 * ramp * area);
        if (t > 1 - coast) return 1 - (1 - t) * (1 - t) / (2 * coast * area);
        return (t - ramp / 2) / area;
    }

    // Keep the grip attached to the pointer. Only the opening of the case
    // has inertia. Integrate a critically damped spring in real seconds.
    internal static double FollowPhase(double phase, double goal, ref double speed, double seconds)
    {
        double dt = Math.Clamp(seconds, 0, .025);
        const double rate = 62;
        double error = phase - goal;
        // Never keep opening against a hand already pulling back.
        if (error * speed >= 0) speed = 0;
        double tangent = speed + rate * error;
        double decay = Math.Exp(-rate * dt);
        double next = goal + (error + dt * tangent) * decay;
        const double limit = 3.9;
        speed = Math.Clamp((speed - rate * dt * tangent) * decay, -limit, limit);
        if ((next - goal) * error <= 0)
        {
            next = goal;
            speed = 0;
        }
        next = Math.Clamp(phase + Math.Clamp(next - phase, -limit * dt, limit * dt), 0, 1);
        if (Math.Abs(next - goal) < .0006 && Math.Abs(speed) < .07)
        {
            speed = 0;
            return goal;
        }
        return next;
    }

    // Cubic Hermite, matching the outgoing drag velocity and arriving at rest.
    internal static double LandPhase(double start, double initialSlope, double t)
    {
        double u = Math.Clamp(t, 0, 1);
        return start + (1 - start) * u * u * (3 - 2 * u) +
            Math.Clamp(initialSlope, 0, 2 * (1 - start)) * u * (1 - u) * (1 - u);
    }

    internal static double Ease(double phase, double start, double end)
    {
        double t = Math.Clamp((phase - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Compute the aperture and all mechanical positions from a single phase.
    // The record stays circular while the case opens toward the lyrics.
    internal readonly record struct DeckPose(Rect Aperture, double LeftCorner, double RightCorner, double Label, double Radius,
        double Vinyl, double Words, double Controls);

    internal readonly record struct PickupPose(double Label, double Hardware, double Arm, double Travel, double Clearance);

    // The sleeve is upright when resting. The groove must be uncovered before
    // the stylus swings in, including when the pointer reverses partway.
    internal static PickupPose Inspect(DeckPose deck, double inspection, bool artwork)
    {
        double open = Ease(inspection, 0, .64);
        double core = Math.Min(deck.Label, 32.592);
        double label = artwork ? deck.Label + (core - deck.Label) * open : core;
        return new(label, Ease(inspection, .04, .59), Ease(inspection, .23, .61),
            Ease(inspection, .46, .90), 1 - Ease(inspection, .90, 1));
    }

    // Continue in the direction of the turn, stopping with the cover upright.
    internal static double SettleCover(double angle, double progress)
    {
        double start = (angle % 360 + 360) % 360;
        // When nearly upright a full extra revolution would flash by.
        if (start < 38) start += 360;
        return (start - 360) * (1 - Ease(progress, 0, 1));
    }

    internal static DeckPose Pose(double phase, double labelRadius = 16)
    {
        const double x = DesktopCardLayoutPolicy.SpindleX, y = DesktopCardLayoutPolicy.SpindleY;
        const double width = DesktopCardLayoutPolicy.DeckWidth, height = DesktopCardLayoutPolicy.DeckHeight;
        double start = Math.Clamp(labelRadius, 6, 32);
        double vinyl = Ease(phase, 0, .22);
        const double platter = DesktopCardLayoutPolicy.PlatterRadius, lip = DesktopCardLayoutPolicy.PlatterLip;
        double radius = start + (platter - start) * Stroke(phase / .58, .09, .35);
        double rim = radius + 1 + (lip - 1) * vinyl * (radius / platter);
        double label = radius * (1 - .15 * vinyl);

        // Let the sleeve take over horizontal travel as the turntable slows.
        // Measuring both edges from the spindle keeps the growing record
        // clear of the work area boundary instead of pushing the hand away.
        double extension = Stroke((phase - .17) / .83, .51, .23);
        double left = (x - rim) * (1 - Ease(phase, .36, .94));
        double top = (y - rim) * (1 - Ease(phase, .28, .525));
        double bottom = y + rim + (height - y - rim) * Ease(phase, .38, .97);
        double span = 2 * rim + (width - 2 * (platter + lip)) * extension;
        var rect = new Rect(left, top, span, bottom - top);
        // The right shoulder clears the counterweight first. The left stays
        // concentric with the rim while the platter is still growing.
        double leftCorner = rim + (19 - rim) * Ease(phase, .45, .96);
        double rightCorner = rim + (19 - rim) * Ease(phase, .26, .78);
        return new(rect, leftCorner, rightCorner, label, radius, vinyl,
            Ease(phase, .575, .77), Ease(phase, .82, 1));
    }

    // The first frame belongs to the album, even if the pointer has already
    // left the bar. Use the same physical spindle offset as PlaceDeck.
    internal static PixelPoint SpindleOrigin(Point album, DesktopCardWorkArea work, DesktopCardGeometrySpec spec) =>
        new((int)Math.Round(album.X - (spec.ShadowMarginHorizontal + DesktopCardLayoutPolicy.SpindleX * spec.ScaleFactor) *
                                      (work.DpiX == 0 ? 1 : work.DpiX / 96d)),
            (int)Math.Round(album.Y - (spec.ShadowMarginTop + DesktopCardLayoutPolicy.SpindleY * spec.ScaleFactor) *
                                      (work.DpiY == 0 ? 1 : work.DpiY / 96d)));

    // During the lift only the revealed portion has to fit the work area.
    // At rest the full card, including its shadow, must fit. Never swap the
    // grip from the spindle to the window centre when the button is released.
    internal static PixelPoint PlaceDeck(PixelPoint cursor, DesktopCardWorkArea screen, DesktopCardGeometrySpec spec,
        Rect visible, double phase)
    {
        int Axis(int coordinate, int min, int max, uint dpi, double grip, double margin,
            double near, double far, double length)
        {
            double scale = (dpi == 0 ? 96 : dpi) / 96d;
            double inset = 1 - Ease(phase, .68, 1);
            int low = min - (int)Math.Floor((margin + near * spec.ScaleFactor) * scale * inset);
            int high = max - (int)Math.Ceiling((length - (length - margin - far * spec.ScaleFactor) * inset) * scale);
            return Math.Clamp((int)Math.Round(coordinate - (margin + grip * spec.ScaleFactor) * scale), low, Math.Max(low, high));
        }
        var b = screen.Bounds;
        return new(Axis(cursor.X, b.Left, b.Right, screen.DpiX, DesktopCardLayoutPolicy.SpindleX,
                       spec.ShadowMarginHorizontal, visible.Left, visible.Right, spec.WindowWidth),
                   Axis(cursor.Y, b.Top, b.Bottom, screen.DpiY, DesktopCardLayoutPolicy.SpindleY,
                       spec.ShadowMarginTop, visible.Top, visible.Bottom, spec.WindowHeight));
    }

    // An early drop may still carry part of the lift from the taskbar. Once
    // the HWND moves to its final position, keep that offset inside its bounds.
    internal static Vector ConstrainLanding(DesktopCardGeometrySpec spec, Rect visible, Vector offset)
    {
        double x = spec.ShadowMarginHorizontal, y = spec.ShadowMarginTop;
        double s = spec.ScaleFactor;
        return new Vector(
            Math.Clamp(offset.X, -x - visible.Left * s, spec.WindowWidth - x - visible.Right * s),
            Math.Clamp(offset.Y, -y - visible.Top * s, spec.WindowHeight - y - visible.Bottom * s));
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
