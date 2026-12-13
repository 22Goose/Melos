namespace AFMediaBar.Classes.Services;

/// <summary>
/// 在各播放器自己的落点容差内，还要排除原位与自然播放。/ Require a signed displacement beyond normal playback
/// in addition to each player's own pixel or timestamp tolerance.
/// </summary>
internal static class SeekMovement
{
    internal static bool IsProven(double origin, double target, double natural, double observed,
        double minimumFraction = .4, double maximumThreshold = 1)
    {
        if (!double.IsFinite(origin) || !double.IsFinite(target) ||
            !double.IsFinite(natural) || !double.IsFinite(observed))
            return false;

        var delta = target - origin;
        if (delta == 0)
            return true; // A no-op still needs a fresh in-range clock, as checked by the caller.
        if (observed == origin)
            return false;

        var directionalMovement = (observed - natural) * Math.Sign(delta);
        return directionalMovement >= Math.Min(maximumThreshold, Math.Abs(delta) * minimumFraction);
    }
}
