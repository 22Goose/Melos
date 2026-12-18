using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Utils;
using AFMediaBar.Components;
using Pixel = System.Drawing.Point;
using AFMediaBar.Classes.Services;
using AFMediaBar.Resources;

namespace AFMediaBar.Views.Windows;

// An independent instance of the actual taskbar control survives Explorer
// hiding its taskbar. It shares the low-frequency visible-lyrics clock only.
internal sealed partial class GameCapsuleWindow : Window
{
    private readonly TaskBarMediaControl _bar = new() { IsHitTestVisible = false };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly ScaleTransform _press = new(), _arrival = new();
    private readonly Grid _face = new();
    private readonly MediaSessionService _media;
    private readonly MonitorUtil.MonitorInfo _screen;
    private readonly nint _foreground;
    private MonitorUtil.MonitorInfo _current;
    private double _anchorX, _anchorY;
    private string? _lastCue;
    private double _dpi;
    private nint _handle;
    private Pixel _position, _start, _origin, _last;
    private bool _moving, _closed;
    private readonly TextBlock _cue = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        FontSize = 13, FontWeight = FontWeights.Medium, Foreground = Brushes.White,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private TurntableGesture? _route;
    internal bool Automatic => _foreground != 0;
    private bool _unlocked;
    private Button? _button;
    private MediaSnapshot? _snapshot, _atPress;
    internal TaskBarMediaControl Controls => _bar;
    private readonly Border _back = new() { CornerRadius = new CornerRadius(80) };
    private static readonly Brush Dark = Underlay(18,21,26), Pale = Underlay(246,246,244);

    private static Brush Underlay(byte r,byte g,byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(206,r,g,b));
        brush.Freeze();
        return brush;
    }

    internal GameCapsuleWindow(nint foreground, MonitorUtil.MonitorInfo screen, MediaSessionService media)
    {
        _foreground = foreground;
        _screen = _current = screen;
        _media = media;
        _dpi = Math.Max(1,screen.dpiX/96d);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = ShowInTaskbar = Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (Automatic || !Animate) Content = _back;
        else
        {
            // Fixed, transparent clearance for the album. No HWND resizing on a drag.
            _back.Margin = new Thickness(0, 12, 0, 12);
            _carryLayer = new Canvas { IsHitTestVisible = false };
            Content = new Grid { Children = { _back, _carryLayer } };
        }
        _face.Children.Add(_bar);
        _face.Children.Add(_cue);
        _back.Child = _face;
        _back.SizeChanged += (_, e) => _back.CornerRadius = new CornerRadius(e.NewSize.Height / 2);
        _back.RenderTransformOrigin = new(.5,.5);
        _back.RenderTransform = new TransformGroup { Children = { _press, _arrival } };
        _watch.Tick += Poll;
    }

    internal bool Matches(nint foreground, MonitorUtil.MonitorInfo screen) => _foreground == foreground &&
        _screen.monitorArea == screen.monitorArea && _screen.dpiX == screen.dpiX && _screen.dpiY == screen.dpiY;

    internal void Present(MediaSnapshot snapshot, double width)
    {
        _bar.ApplyLayout(WindowMode.Taskbar,LayoutOrientation.Horizontal);
        _bar.ApplyTaskbarExperienceSettings();
        _bar.ApplyAppearanceSettings();
        _bar.SetFullscreenGameSuspension(Automatic, Automatic);
        Update(snapshot);
        var area = _screen.monitorArea;
        if (Automatic)
        {
            double cap = Math.Min(560,area.Width/_dpi-20);
            _bar.ApplyPrimaryLength(Math.Min(Math.Max(1,cap),Math.Max(_bar.MinimumPrimaryLength,
                width is >= 160 and <= 560 ? width : 328)));
        }
        else
        {
            _baseWidth = Math.Max(320, _bar.MinimumPrimaryLength);
            _bar.ApplyPrimaryLength(_baseWidth);
            _preferredWidth = SettingsManager.Current.TaskbarExperience.Normalize().FloatingCapsuleWidth;
            ApplyWidth(_preferredWidth);
        }
        TrayTrackPreview.PreparePassiveWindow(this);
        _handle = new WindowInteropHelper(this).Handle;
        Opacity = 0;
        Show();
        UpdateLayout();
        var target = new Pixel((int)(area.Left+(area.Width-ActualWidth*_dpi)/2),(int)(area.Bottom-(ActualHeight+44)*_dpi));
        Place(target);
        Opacity = 1;
        if (Automatic)
        {
            if (Animate) _back.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(175))
                { FillBehavior = FillBehavior.Stop });
            _watch.Start();
        }
        else FocusLyricsWindow.PresentationChanged += SyncFocus;
    }

    internal void Update(MediaSnapshot snapshot)
    {
        _snapshot = snapshot;
        if (!_bar.TryApplyTimelineSnapshot(snapshot)) _bar.UpdateSongInfo(snapshot);
        _back.Background = _bar.SongTitle.Foreground is SolidColorBrush ink &&
            ink.Color.R*.2126+ink.Color.G*.7152+ink.Color.B*.0722 < 128 ? Pale : Dark;
    }

    private void Place(Pixel point, Rect? screen = null)
    {
        _position = GameCapsuleGesture.Constrain(point,screen ?? _screen.monitorArea,
            (int)Math.Ceiling(ActualWidth*_dpi),(int)Math.Ceiling(ActualHeight*_dpi),_dpi);
        MoveTo(_position);
    }

    private void MoveTo(Pixel point)
    {
        _position = point;
        NativeMethods.SetWindowPos(_handle,-1,_position.X,_position.Y,0,0,
            NativeMethods.SWP_NOACTIVATE|NativeMethods.SWP_NOSIZE);
    }

    private static bool Held(int key) => (NativeMethods.GetAsyncKeyState(key)&0x8000)!=0;

    private void AcceptDrag(bool enable)
    {
        if (_unlocked == enable) return;
        int style = NativeMethods.GetWindowLong(_handle,NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(_handle,NativeMethods.GWL_EXSTYLE,enable ?
            style & ~NativeMethods.WS_EX_TRANSPARENT : style | NativeMethods.WS_EX_TRANSPARENT);
        _unlocked = enable;
        if (!enable) _back.ToolTip = null;
        Cursor = enable ? Cursors.SizeAll : Cursors.Arrow;
    }

    internal void SetPassive(bool fullscreen)
    {
        if (_closed || Automatic || _returning) return;
        _passive = fullscreen;
        if (fullscreen) Finish(false);
        _bar.SetFullscreenGameSuspension(fullscreen,fullscreen);
        SyncFocus();
    }

    private void Poll(object? sender,EventArgs e)
    {
        if (Automatic)
        {
            if (_foreground != NativeMethods.GetForegroundWindow() ||
                !SettingsManager.Current.TaskbarExperience.FullscreenCapsuleEnabled) Close();
            return;
        }
        if (Held(0x1B) || !IsMouseCaptured) { Finish(false); return; }
        if (!Held(SystemParameters.SwapButtons ? 2 : 1))
        {
            if (_resizeEdge != 0) TrackResize();
            Finish(_moving);
            return;
        }
        TrackPointer();
    }

    private void Pressure(double scale)
    {
        var animation = new DoubleAnimation(scale,TimeSpan.FromMilliseconds(
            MotionPolicy.ResolveCurrent().UseDecorativeEffects && !SystemParameters.HighContrast ? 150 : 0))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _press.BeginAnimation(ScaleTransform.ScaleXProperty,animation);
        _press.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
    }

    // Route only deliberate taps to the existing transport commands. Suppress
    // normal hover expansion and never activate a player on a missed drag.
    private Button? ButtonAt(Point p)
    {
        bool Hit(Button b) => b.IsVisible && b.IsEnabled &&
            new Rect(b.RenderSize).Contains(TranslatePoint(p,b));
        if (Hit(_bar.TaskbarRestPreviousButton)) return _bar.TaskbarRestPreviousButton;
        if (Hit(_bar.TaskbarRestPlayPauseButton)) return _bar.TaskbarRestPlayPauseButton;
        if (Hit(_bar.TaskbarRestNextButton)) return _bar.TaskbarRestNextButton;
        return null;
    }

    // Avoid display enumeration for motion within the current monitor.
    private Rect ScreenFor(Pixel cursor)
    {
        var area = _current.monitorArea;
        if (cursor.X < area.Left || cursor.X >= area.Right || cursor.Y < area.Top || cursor.Y >= area.Bottom)
            _current = MonitorUtil.GetMonitorAt(new() { X=cursor.X,Y=cursor.Y });
        _dpi = Math.Max(1,_current.dpiX/96d);
        return _current.monitorArea;
    }

    internal void Follow(Pixel cursor, double anchor, string? hint)
    {
        if (_closed) return;
        var bounds = ScreenFor(cursor);
        bounds = GameCapsuleGesture.DragBounds(bounds,_screens,cursor.Y-ActualHeight*_dpi*.5,ActualHeight*_dpi);
        _goal = GameCapsuleGesture.Constrain(new(cursor.X-(int)(ActualWidth*_dpi*anchor),
            cursor.Y-(int)(ActualHeight*_dpi*.5)),bounds,(int)Math.Ceiling(ActualWidth*_dpi),
            (int)Math.Ceiling(ActualHeight*_dpi),_dpi);
        Cue(hint);
        if (_animating) MotionFrame(null,EventArgs.Empty);
        else MoveTo(_goal);
    }

    internal void Land(MonitorUtil.MonitorInfo? destination)
    {
        if (_closed) return;
        // Fast flicks can be released before the capsule has caught up.
        // Finish that same stroke before taking the first flight frame.
        if (_animating && !_gliding)
        {
            _pendingFlight = destination;
            _landing = true;
            AcceptDrag(false);
            return;
        }
        _landing = false;
        _landed = true;
        SetPassive(false);
        if (destination is not { } target || FocusFlightTransitionWindow.IsFlightActive) { DropOnDesktop(); return; }
        var connected = MonitorUtil.GetMonitors().FirstOrDefault(m =>
            m.deviceId == target.deviceId && m.monitorArea == target.monitorArea);
        if (connected.monitorArea.Width <= 0) { DropOnDesktop(); return; }
        if (FocusLyricsWindow.TryActivateExisting(connected,enterFullscreen:true))
        {
            Close();
            return;
        }
        var palette = PanelArtworkPalettePolicy.Resolve(_snapshot?.Artwork);
        var field = PanelColorFieldPolicy.ResolveCardStage(_snapshot?.Artwork,palette.Accent,palette.Highlight,
            SettingsManager.Current.FullPanelPresentation.VisualTheme,SystemParameters.HighContrast);
        _inFlight = true;
        AcceptDrag(false);
        var source = _tile ?? _back;
        if (_tile != null) _tile.UpdateLayout();
        FocusFlightTransitionWindow.FlyFromElement(this,source,_media,field,startCornerRadius:source.CornerRadius.TopLeft,
            explicitTargetMonitor:connected,onFlightStarted:HideForFlight,onFlightCompleted:EndFlight);
        if (_inFlight && !FocusFlightTransitionWindow.IsFlightActive) EndFlight();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_resizeEdge != 0 || _route != null || !_unlocked || !NativeMethods.GetCursorPos(out var p) || !CaptureMouse()) return;
        e.Handled = true;
        StopMotion();
        _origin = _position;
        _button = ButtonAt(e.GetPosition(this));
        _atPress = _snapshot;
        _start = _last = new(p.X,p.Y);
        _anchorX = (_start.X-_origin.X)/_dpi;
        _anchorY = (_start.Y-_origin.Y)/_dpi;
        _moving = false;
        int edge = ResizeEdge(e.GetPosition(this));
        if (edge != 0)
        {
            BeginResize(edge, e.ClickCount == 2);
            return;
        }
        _screens = MonitorUtil.GetMonitors();
        _route = new(_start,_screens);
        _route.Sample(_start,Environment.TickCount64);
        _watch.Interval = TimeSpan.FromMilliseconds(28);
        _watch.Start();
        if (_button == null) Press();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_resizeEdge != 0) return; // Coalesce layout work on the capture timer.
        if (_route != null && IsMouseCaptured) TrackPointer();
        else if (_unlocked) ShowResizeCursor(ResizeEdge(e.GetPosition(this)) != 0);
    }

    private void TrackPointer()
    {
        if (_resizeEdge != 0) { TrackResize(); return; }
        if (_route == null || !NativeMethods.GetCursorPos(out var p)) { Finish(false); return; }
        Pixel cursor = new(p.X,p.Y);
        if (!_moving && CapsuleCardGesture.WithinSlop(_start,cursor,_dpi)) return;
        if (!_moving && _button != null) Press();
        _moving = true;
        _route.Sample(cursor,Environment.TickCount64);
        if (_last != cursor)
        {
            var bounds = ScreenFor(cursor);
            bounds = GameCapsuleGesture.DragBounds(bounds,_screens,cursor.Y-_anchorY*_dpi,ActualHeight*_dpi);
            Place(new(cursor.X-(int)Math.Round(_anchorX*_dpi),cursor.Y-(int)Math.Round(_anchorY*_dpi)),bounds);
            _last = cursor;
        }
        Cue(TaskbarWindow.IsCardReturnTarget(cursor) ? "FloatingCapsule.Return" :
            _route.Target != null ? _route.Hint : null);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_route == null && _resizeEdge == 0) return;
        e.Handled = true;
        if (_resizeEdge != 0) { TrackResize(); Finish(!Held(0x1B)); return; }
        TrackPointer();
        bool commit = !Held(0x1B) && _route != null;
        var button = _button;
        bool tap = commit && !_moving && button != null && _atPress?.SourceId == _snapshot?.SourceId &&
            _atPress?.Title == _snapshot?.Title && ButtonAt(e.GetPosition(this)) == button;
        Finish(commit);
        if (tap) button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (!_unlocked) return;
        e.Handled = true;
        if (_route != null || _resizeEdge != 0) Finish(false);
        else ReturnToDock();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Finish(false);
    }

    private void Finish(bool commit)
    {
        if (_resizeEdge != 0) { FinishResize(commit); return; }
        if (_route == null) return;
        var target = _route.Target;
        _route = null;
        _button = null;
        _atPress = null;
        _watch.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_closed) return;
        if (!commit || !_moving)
        {
            Settle();
            if (_moving) GlideBack(_origin,false);
        }
        else if (TaskbarWindow.IsCardReturnTarget(_last)) ReturnToDock();
        else Land(target);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        StopMotion();
        EndCarry();
        FocusLyricsWindow.PresentationChanged -= SyncFocus;
        _bar.EndLift(false);
        _bar.RequestPlaybackAsync = null;
        _watch.Stop();
        _watch.Tick -= Poll;
        Finish(false);
        base.OnClosed(e);
    }
}
