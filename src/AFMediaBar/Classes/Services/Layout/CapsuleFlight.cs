namespace AFMediaBar.Classes.Services.Layout;

// All rectangles and the path stay in physical screen coordinates across DPI boundaries.
internal static class CapsuleFlight
{
    private static double Ease(double t, double a, double b)
    {
        double x = Math.Clamp((t-a)/(b-a),0,1);
        return x*x*x*(10+x*(6*x-15));
    }

    internal static bool FromTop(Rect source, Rect target) =>
        target.Contains(new Point(source.Left+source.Width*.5,source.Top+source.Height*.5)) &&
        source.Top <= target.Top+Math.Max(2*source.Height,target.Height*.10);

    // A pull from the top unrolls downwards with the upper edge planted.
    // A throw first carries the intact capsule, then opens on the destination.
    internal static FocusFlightFrame Frame(Rect source, Rect target, double progress, double? startCorner = null)
    {
        double t = double.IsFinite(progress) ? Math.Clamp(progress,0,1) : 0;
        double corner = Math.Clamp(startCorner ?? source.Height/2, 0, source.Height/2);
        if (t == 0) return new(source.Left,source.Top,source.Width,source.Height,corner,1,0,0,0);
        if (t == 1) return new(target.Left,target.Top,target.Width,target.Height,0,0,1,0,0);
        bool top = FromTop(source,target);
        double x = Ease(t,top ? .025 : .35,top ? .77 : .93);
        double y = Ease(t,top ? .16 : .45,1);
        double dissolve = Ease(t,top ? .035 : .34,top ? .32 : .59);
        double width = source.Width+(target.Width-source.Width)*x;
        double height = source.Height+(target.Height-source.Height)*y;
        double left, upper, tilt = 0;
        if (top)
        {
            left = source.Left+(target.Left-source.Left)*x;
            upper = source.Top+(target.Top-source.Top)*Ease(t,0,.28);
        }
        else
        {
            double dx = target.Left+target.Width/2-source.Left-source.Width/2;
            double dy = target.Top+target.Height/2-source.Top-source.Height/2;
            // Start with a little velocity in the throwing direction. Bank
            // towards the receiving screen and level off before expansion.
            double u = Math.Clamp(t/.70,0,1);
            double travel = u*(1.08+u*(.84-.92*u));
            double arc = 16*travel*travel*(1-travel)*(1-travel);
            double rise = Math.Min(74,Math.Abs(dx)*.038);
            left = source.Left+source.Width/2+dx*travel-width/2;
            upper = source.Top+source.Height/2+dy*travel-height/2-rise*arc;
            tilt = -Math.Clamp(dx/720,-1,1)*2.8*arc*(1-Ease(t,.32,.53));
        }
        double radius = Math.Min(Math.Min(width,height)/2,corner+height*.085*Ease(t,.15,.50))
            *(1-Ease(t,.64,1));
        double glow = .48*Ease(t,0,.21)*(1-Ease(t,.46,.93));
        return new(left,upper,width,height,radius,1-dissolve,dissolve,glow,tilt);
    }

    // The old type must be gone before the newly typeset line is visible.
    internal static (double Image,double Line) TypeHandoff(double field) =>
        (1-Math.Clamp(field/.57,0,1),Ease(field,.57,1));

    // Catch up to the hand in an absolute interval, independent of pointer
    // sampling rate. Once joined, never filter the hand's position again.
    internal static double Pickup(double elapsedMs) => 1-Math.Pow(1-Math.Clamp(elapsedMs/132,0,1),3);

    internal static double Dock(double elapsedMs) => Ease(elapsedMs,0,218);
}
