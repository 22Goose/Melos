using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;

namespace AFMediaBar.Classes.Services.Layout;

internal static class SleeveCue
{
    internal static readonly Point Head = new(247,65), Foot = new(193,245);

    internal static double Ratio(Point point)
    {
        var axis = Foot-Head;
        return Math.Clamp(Vector.Multiply(point-Head,axis)/axis.LengthSquared,0,1);
    }

    // Accumulate the angle from the press, not from the last snapped lyric.
    // Returning to the starting notch cancels the seek, including mid-line.
    internal static double? SelectLine(IReadOnlyList<LyricLine> lines, double initial, double angle, double duration)
    {
        if (lines.Count==0 || duration<=0) return null;
        int first = LyricLineIndexPolicy.FindIndex(lines,initial);
        int step = (int)Math.Round(angle*3/Math.PI);
        int next = Math.Clamp(first+step,0,lines.Count-1);
        if (step==0 || first==next || first<0 && step<0) return null;
        return Math.Clamp(lines[next].Start,0,duration);
    }
}
