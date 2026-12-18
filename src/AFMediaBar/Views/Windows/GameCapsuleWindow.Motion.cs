using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Utils;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using Pixel = System.Drawing.Point;

namespace AFMediaBar.Views.Windows;

internal sealed partial class GameCapsuleWindow
{
    internal Func<Point?>? DockPoint { get; set; }
    private Pixel _from, _goal;
    private IReadOnlyList<MonitorUtil.MonitorInfo> _screens = [];
    private long _motionStart;
    private bool _animating, _gliding, _returning, _holding;
    private bool _landed, _passive, _inFlight;
    private MonitorUtil.MonitorInfo? _pendingFlight;
    private bool _landing;
    private FrameworkElement? _cueSlot;

    private static bool Animate => !SystemParameters.HighContrast && MotionPolicy.ResolveCurrent().UseDecorativeEffects;

    private void Press()
    {
        var grip = Math.Clamp(_anchorX/Math.Max(1,ActualWidth),0,1);
        _back.RenderTransformOrigin = new(grip,.5);
        _bar.PressToLift(_press,grip);
        _holding = true;
    }

    internal void LiftFrom(TaskBarMediaControl source,double anchor,IReadOnlyList<MonitorUtil.MonitorInfo>? screens)
    {
        _screens = screens ?? [];
        var hand = source.PointToScreen(new Point(source.ActualWidth*anchor,source.ActualHeight*.5));
        _from = new((int)Math.Round(hand.X-ActualWidth*_dpi*anchor),(int)Math.Round(hand.Y-ActualHeight*_dpi*.5));
        _back.RenderTransformOrigin = new(anchor,.5);
        _press.ScaleX = _press.ScaleY = (source.RenderTransform as ScaleTransform)?.ScaleX ?? 1;
        _bar.SongImageSpin.Angle = source.AlbumAngle;
        _bar.PressToLift(_press,anchor,true);
        _holding = true;
        Opacity = 1;
        if (Animate)
        {
            BeginCarry(anchor, source.ActualWidth);
            StartMotion(false);
        }
    }

    internal void Park()
    {
        if (Opacity == 0) return;
        StopMotion();
        EndCarry();
        Cue(null);
        Opacity = 0;
        _bar.EndLift(false);
        _press.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        _press.BeginAnimation(ScaleTransform.ScaleYProperty,null);
        _holding = false;
    }

    private void DropOnDesktop()
    {
        EndCarry();
        Settle();
        ApplyWidth(_preferredWidth);
        var point = _animating ? _goal : _position;
        var fit = GameCapsuleGesture.Constrain(point,DesktopBounds,
            (int)Math.Ceiling(ActualWidth*_dpi),(int)Math.Ceiling(ActualHeight*_dpi),_dpi);
        if (point != fit) GlideBack(fit,false);
    }

    private void Settle()
    {
        Cue(null);
        if (!_holding) return;
        _holding = false;
        _bar.EndLift(true);
        Pressure(1);
    }

    internal void ReturnToDock()
    {
        if (_closed || _returning) return;
        EndCarry();
        if (Opacity == 0 || !Animate || DockPoint?.Invoke() is not { } dock) { Close(); return; }
        AcceptDrag(false);
        Cue(null);
        Pressure(.94);
        GlideBack(new((int)(dock.X-ActualWidth*_dpi/2),(int)(dock.Y-ActualHeight*_dpi/2)),true);
    }

    private void GlideBack(Pixel point,bool close)
    {
        StopMotion();
        if (!close) ScreenFor(point);
        _from = _position;
        _goal = point;
        _returning = close;
        if (Animate) StartMotion(true);
        else if (close) Close();
        else MoveTo(point);
    }

    private void StartMotion(bool glide)
    {
        _gliding = glide;
        _motionStart = Stopwatch.GetTimestamp();
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += MotionFrame;
    }

    private void StopMotion()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= MotionFrame;
    }

    private void MotionFrame(object? sender,EventArgs e)
    {
        if (!_animating || _closed) return;
        double elapsed = Stopwatch.GetElapsedTime(_motionStart).TotalMilliseconds;
        double t = _gliding ? CapsuleFlight.Dock(elapsed) : CapsuleFlight.Pickup(elapsed);
        int Mix(int a,int b) => (int)Math.Round(a+(b-a)*t);
        Pixel next = new(Mix(_from.X,_goal.X),Mix(_from.Y,_goal.Y));
        if (next != _position) MoveTo(next);
        if (_returning) Opacity = Math.Min(1,(1-t)*2);
        if (!_gliding && !AdvanceCarry(elapsed)) return;
        if (t < 1) return;
        StopMotion();
        if (_returning) Close();
        else if (_landing)
        {
            var target = _pendingFlight;
            _pendingFlight = null;
            Land(target);
        }
    }

    // Keep the cover and title legible while a direction temporarily takes
    // over the transport slot. Compact layouts can omit transport altogether.
    private void Cue(string? hint)
    {
        if (_lastCue == hint) return;
        _lastCue = hint;
        bool motion = Animate;
        void Fade(UIElement element,double value,int ms)
        {
            double from = element.Opacity;
            element.BeginAnimation(OpacityProperty,null);
            element.Opacity = value;
            if (motion) element.BeginAnimation(OpacityProperty,new DoubleAnimation(from,value,
                TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop });
        }
        if (hint == null)
        {
            if (_cueSlot != null) Fade(_cueSlot,1,115);
            _cueSlot = null;
            Fade(_cue,0,68);
            return;
        }

        FrameworkElement slot = _bar.TaskbarMediaControlsSurface.IsVisible ?
            _bar.TaskbarMediaControlsSurface : _bar.SongInfoStackPanel;
        if (!slot.IsVisible || slot.ActualWidth < 16) return;
        if (_cueSlot != slot)
        {
            if (_cueSlot != null) Fade(_cueSlot,1,90);
            _cueSlot = slot;
            Fade(slot,0,62);
        }
        (string key,string arrow,int dx,int dy) = hint switch
        {
            "Turntable.Left" => ("Left","←",-1,0),
            "Turntable.Right" => ("Right","→",1,0),
            "Turntable.Here" => ("Top","↑",0,-1),
            _ => ("Dock","↓",0,1)
        };
        double width = Math.Min(slot.ActualWidth,86);
        double x = slot.TranslatePoint(new(slot.ActualWidth/2,slot.ActualHeight/2),_face).X-width/2;
        _cue.Width = width;
        _cue.Foreground = _back.Background == Dark ? Brushes.White : Brushes.Black;
        _cue.Text = width < 64 ? arrow : Translations.Get("FloatingCapsule."+key);
        var offset = new TranslateTransform(x,0);
        _cue.RenderTransform = offset;
        if (_cue.Visibility != Visibility.Visible) _cue.Opacity = 0;
        _cue.Visibility = Visibility.Visible;
        Fade(_cue,1,115);
        if (!motion) return;
        double end = dx == 0 ? 0 : x;
        offset.BeginAnimation(dx == 0 ? TranslateTransform.YProperty : TranslateTransform.XProperty,
            new DoubleAnimation(end-(dx+dy)*5,end,TimeSpan.FromMilliseconds(148))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    private void HideForFlight()
    {
        if (!_closed) Opacity = 0;
    }

    private void EndFlight()
    {
        if (_closed) return;
        // The overlay owns the handoff. Focus may have already been closed
        // by Escape before the curtain finishes fading. Never resurrect its source.
        Close();
    }

    private void SyncFocus()
    {
        if (!_landed || _closed || _returning || _inFlight || _landing) return;
        bool covered = FocusLyricsWindow.FullscreenOn(MonitorUtil.GetMonitor(_handle)) != 0;
        AcceptDrag(!_passive && !covered);
        if (Topmost == covered) Topmost = !covered;
        if (covered || Opacity < 1)
        {
            _back.BeginAnimation(OpacityProperty,null);
            if (!covered && Animate)
                _back.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(153))
                    { FillBehavior = FillBehavior.Stop });
            Opacity = covered ? 0 : 1;
        }
    }
}
