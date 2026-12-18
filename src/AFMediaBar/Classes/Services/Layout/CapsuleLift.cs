namespace AFMediaBar.Classes.Services.Layout;

// A single grip, in local DIPs, from the pressed bar to the compact album.
// Only the shell changes aspect ratio. The record travels on its own axis.
internal readonly record struct CapsuleLiftPose(
    Rect Shell, double Corner, Point Album, double Radius, double Surface, double Content);

internal static class CapsuleLift
{
    internal const int GatherMs = 156;
    internal const int OpenMs = 198;
    internal const int HoldUntilMs = GatherMs + 38;

    internal static double Gather(double ms) => CapsuleCardGesture.Ease(ms, 0, GatherMs);

    // A short pull can rest as a compact record. Once opening has begun,
    // always finish it, even if the hand stops halfway or turns back.
    internal static double AdvanceOpen(double current, double travel, bool committed, double dt)
    {
        if (!committed && current == 0 && travel < 88) return 0;
        double rate = committed ? 1.18 : .86 + .32 * CapsuleCardGesture.Ease(travel, 88, 178);
        return Math.Min(1, current + rate * Math.Clamp(dt, 0, 50) / OpenMs);
    }

    internal static CapsuleLiftPose Frame(Rect source, Point album, double radius, double grip, double fold)
    {
        fold = Math.Clamp(fold, 0, 1);
        double height = Math.Min(source.Width, source.Height + Math.Min(22, source.Height * .42));
        double width = Math.Min(source.Width, height * 1.10);
        double x = source.Left + Math.Clamp(grip - source.Left, width / 2, source.Width - width / 2);
        double y = source.Top + source.Height * .5;
        // Retire the old edge before either side moves, so there is never a second rim.
        double shrink = CapsuleCardGesture.Ease(fold, .21, 1);
        double h = source.Height + (height - source.Height) * shrink;
        double w = source.Width + (width - source.Width) * shrink;
        double left = source.Left + (x - width / 2 - source.Left) * shrink;
        var shell = new Rect(left, y - h * .5, w, h);
        double r = radius + (height * .384 - radius) * shrink;
        double cx = album.X + (x - album.X) * shrink;
        return new(shell, source.Height / 2 + (height * .23 - source.Height / 2) * shrink,
            new Point(cx, album.Y + (y - album.Y) * shrink), r,
            CapsuleCardGesture.Ease(fold, 0, .21), 1 - CapsuleCardGesture.Ease(fold, .04, .21));
    }
}
