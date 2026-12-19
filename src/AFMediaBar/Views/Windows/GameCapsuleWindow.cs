using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models;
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
    private bool _unlocked, _playbackOnly;
    private Button? _fullscreenPress;
    private Button? _button;
    private MediaSnapshot? _snapshot, _atPress;
    internal TaskBarMediaControl Controls => _bar;
    private FloatingCapsuleSettingsWindow? _preferences;
    private readonly Border _back = new() { CornerRadius = new CornerRadius(80) };
    private static readonly SolidColorBrush Dark = Underlay(18,21,26), Pale = Underlay(246,246,244);

    private static SolidColorBrush Underlay(byte r,byte g,byte b)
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
        if (!Automatic)
        {
            var rail = new ProgressSurface(this) { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            _bar.AttachProgressInput(rail);
            _face.Children.Add(rail);
        }
        _face.Children.Add(_cue);
        _back.Child = _face;
        _back.SizeChanged += (_, e) => _back.CornerRadius = new CornerRadius(e.NewSize.Height / 2);
        _back.RenderTransformOrigin = new(.5,.5);
        _back.RenderTransform = new TransformGroup { Children = { _press, _arrival } };
        _watch.Tick += Poll;
    }

    internal bool Matches(nint foreground, MonitorUtil.MonitorInfo screen) => _foreground == foreground &&
        _screen.monitorArea == screen.monitorArea && _screen.dpiX == screen.dpiX && _screen.dpiY == screen.dpiY;

    internal void Present(MediaSnapshot snapshot, double width, TaskBarMediaControl? dock = null)
    {
        _bar.ApplyFloatingLayout(Automatic ? null : dock);
        _bar.ApplyAppearanceSettings();
        _bar.SetFullscreenGameSuspension(Automatic, Automatic);
        Update(snapshot);
        var area = _screen.monitorArea;
        if (Automatic)
        {
            double cap = Math.Min(560,area.Width/_dpi-20);
            if (SettingsManager.Current.TaskbarExperience.FullscreenCapsuleClickable)
                width = Math.Max(288, width);
            _bar.ApplyPrimaryLength(Math.Min(Math.Max(1,cap),Math.Max(_bar.MinimumPrimaryLength,
                width is >= 160 and <= 560 ? width : 328)));
        }
        else
        {
            var settings = SettingsManager.Current.TaskbarExperience.Normalize();
            _preferredWidth = settings.FloatingCapsuleWidth;
            _back.Opacity = settings.FloatingCapsuleOpacityPercent / 100d;
            ApplyWidth(_preferredWidth);
        }
        TrayTrackPreview.PreparePassiveWindow(this);
        _handle = new WindowInteropHelper(this).Handle;
        if (HwndSource.FromHwnd(_handle) is { } source)
        {
            source.AddHook(CapsuleWindowProc);
            source.DpiChanged += WindowHelper.OnPassiveWindowDpiChanged;
        }
        Opacity = 0;
        Show();
        UpdateLayout();
        // A manual capsule stays transparent until LiftFrom positions it at the grip.
        if (Automatic)
        {
            var target = new Pixel((int)(area.Left+(area.Width-ActualWidth*_dpi)/2),(int)(area.Bottom-(ActualHeight+44)*_dpi));
            Place(target);
            Opacity = 1;
            AcceptDrag(false, SettingsManager.Current.TaskbarExperience.FullscreenCapsuleClickable);
            if (Animate) _back.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(175))
                { FillBehavior = FillBehavior.Stop });
            _watch.Start();
        }
        else
        {
            if (NativeMethods.GetWindowRect(_handle, out var bounds)) _position = new(bounds.Left, bounds.Top);
            FocusLyricsWindow.PresentationChanged += SyncFocus;
        }
    }

    private IntPtr CapsuleWindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Resizing a layered HWND inside its SetWindowPos can synchronously
        // wait on WPF's render thread (SyncFlush or CompleteRender). Keep
        // a fixed physical grip through the crossing. A desktop drop applies
        // the destination DPI after the move, outside the native callback.
        if (message == NativeMethods.WM_DPICHANGED && !Automatic && hwnd == _handle &&
            (_dragGrip.HasValue || _inFlight || _returning || _animating))
        {
            handled = true;
            return IntPtr.Zero;
        }
        if (!_playbackOnly || message != 0x0021) return IntPtr.Zero; // WM_MOUSEACTIVATE
        handled = true;
        return new IntPtr(3); // MA_NOACTIVATE, deliver the click without switching focus.
    }

    internal void Update(MediaSnapshot snapshot, bool refreshPresentation = false)
    {
        _snapshot = snapshot;
        if (refreshPresentation || !_bar.TryApplyTimelineSnapshot(snapshot)) _bar.UpdateSongInfo(snapshot);
        UpdateBackdrop();
    }

    internal void RefreshPlayerAppearance()
    {
        _bar.ApplyAppearanceSettings();
        UpdateBackdrop();
    }

    private void UpdateBackdrop()
    {
        _back.Background = _bar.SongTitle.Foreground is SolidColorBrush ink &&
            ink.Color.R*.2126+ink.Color.G*.7152+ink.Color.B*.0722 < 128 ? Pale : Dark;
    }

    private void Place(Pixel point, Rect? screen = null)
    {
        MoveTo(GameCapsuleGesture.Constrain(point,screen ?? _screen.monitorArea,
            (int)Math.Ceiling(ActualWidth*_dpi),(int)Math.Ceiling(ActualHeight*_dpi),_dpi));
    }

    // Avoid waiting for the render thread in WM_WINDOWPOSCHANGING on every drag sample.
    // Retain position reports and the existing topmost order.
    private void MoveTo(Pixel point) => PositionWindow(point, NativeMethods.SWP_NOSENDCHANGING);

    private bool _positioning;
    private Pixel? _nextPosition;
    private (Pixel Cursor, double X, double Y)? _dragGrip;

    private void PositionWindow(Pixel point, uint extraFlags)
    {
        if (_positioning)
        {
            _nextPosition = point;
            return;
        }
        using var operation = new UiFreezeWatchdog.Operation("Capsule.Move");
        _positioning = true;
        try
        {
            if (NativeMethods.SetWindowPos(_handle, 0, point.X, point.Y, 0, 0,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOSIZE |
                NativeMethods.SWP_NOZORDER | extraFlags))
                _position = point;
        }
        finally { _positioning = false; }
        var pending = _nextPosition;
        _nextPosition = null;
        if (_closed || _returning || _inFlight) return;
        if (pending is { } latest && latest != _position)
        {
            // Drain one newer sample after the native callback, never recursively.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!_closed && !_returning && !_inFlight && _position == point && _goal == latest)
                    MoveTo(latest);
            }));
        }
    }

    private static bool Held(int key) => (NativeMethods.GetAsyncKeyState(key)&0x8000)!=0;

    private void AcceptDrag(bool enable, bool playbackOnly = false)
    {
        if (_unlocked == enable && _playbackOnly == playbackOnly) return;
        // Only change hit testing. Keep WS_EX_NOACTIVATE so a click never activates the overlay.
        if (_playbackOnly) _atPress = null;
        _fullscreenPress = null;
        _playbackOnly = playbackOnly;
        _bar.SetFullscreenTransport(playbackOnly);
        int style = NativeMethods.GetWindowLong(_handle,NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(_handle,NativeMethods.GWL_EXSTYLE,enable || playbackOnly ?
            style & ~NativeMethods.WS_EX_TRANSPARENT : style | NativeMethods.WS_EX_TRANSPARENT);
        _unlocked = enable;
        if (!enable)
        {
            _bar.CancelProgressScrub(immediate: true);
            _preferences?.Close();
            _back.ToolTip = null;
        }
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
            else AcceptDrag(false, SettingsManager.Current.TaskbarExperience.FullscreenCapsuleClickable);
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

    // The bar itself stays passive so its taskbar hover panel never opens here.
    // Only the live rail participates in WPF input. Capture follows the pointer
    // outside the capsule without starting a second drag or changing focus.
    private sealed class ProgressSurface(GameCapsuleWindow owner) : Border
    {
        protected override HitTestResult? HitTestCore(PointHitTestParameters hit)
        {
            var rail = owner._bar.TaskbarRestProgressHitRail;
            if (!owner._unlocked || !owner._landed || owner._playbackOnly || owner._inFlight ||
                owner._returning || owner._closed || owner._route != null || owner._resizeEdge != 0 ||
                !rail.IsVisible || !new Rect(rail.RenderSize).Contains(TranslatePoint(hit.HitPoint, rail)))
                return null;
            var point = TranslatePoint(hit.HitPoint, owner);
            return owner.ResizeEdge(point) == 0 && owner.ButtonAt(point) == null
                ? new PointHitTestResult(this, hit.HitPoint) : null;
        }
    }

    // Avoid display enumeration for motion within the current monitor.
    private void ScreenFor(Pixel cursor)
    {
        var area = _current.monitorArea;
        if (cursor.X < area.Left || cursor.X >= area.Right || cursor.Y < area.Top || cursor.Y >= area.Bottom)
            _current = MonitorUtil.GetMonitorAt(new() { X=cursor.X,Y=cursor.Y });
        // The cursor can be on the next monitor while the HWND still uses
        // the original DPI. Use the actual window scale for the grip.
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
    }

    private Pixel GripOrigin(Pixel cursor, double x, double y)
    {
        var bounds = GameCapsuleGesture.DragBounds(_current.monitorArea,_screens,cursor.Y-y*_dpi,ActualHeight*_dpi);
        return GameCapsuleGesture.Constrain(new(cursor.X-(int)(x*_dpi), cursor.Y-(int)(y*_dpi)),
            bounds,(int)Math.Ceiling(ActualWidth*_dpi),(int)Math.Ceiling(ActualHeight*_dpi),_dpi);
    }

    internal void Follow(Pixel cursor, double anchor, string? hint)
    {
        if (_closed) return;
        ScreenFor(cursor);
        _dragGrip = (cursor, ActualWidth * anchor, ActualHeight * .5);
        _goal = GripOrigin(cursor, ActualWidth * anchor, ActualHeight * .5);
        Cue(hint);
        FollowGrip();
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
        _dragGrip = null;
        _inFlight = true;
        AcceptDrag(false);
        // Land may be called from mouse capture or CompositionTarget.Rendering.
        // Finish that callback before snapshotting, moving windows or activating Focus.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => StartFocusFlight(connected)));
    }

    private void StartFocusFlight(MonitorUtil.MonitorInfo connected)
    {
        if (_closed || !_inFlight || _returning) return;
        using var operation = new UiFreezeWatchdog.Operation("Capsule.StartFocus");
        if (FocusLyricsWindow.TryActivateExisting(connected,enterFullscreen:true))
        {
            Close();
            return;
        }
        var palette = PanelArtworkPalettePolicy.Resolve(_snapshot?.Artwork);
        var field = PanelColorFieldPolicy.ResolveCardStage(_snapshot?.Artwork,palette.Accent,palette.Highlight,
            SettingsManager.Current.FullPanelPresentation.VisualTheme,SystemParameters.HighContrast);
        var source = _tile ?? _back;
        if (_tile != null) _tile.UpdateLayout();
        FocusFlightTransitionWindow.FlyFromElement(this,source,_media,field,startCornerRadius:source.CornerRadius.TopLeft,
            explicitTargetMonitor:connected,onFlightStarted:HideForFlight,onFlightCompleted:EndFlight);
        if (_inFlight && !FocusFlightTransitionWindow.IsFlightActive) EndFlight();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_playbackOnly && !_closed)
        {
            _fullscreenPress = ButtonAt(e.GetPosition(this));
            _atPress = _fullscreenPress == null ? null : _snapshot;
            e.Handled = true;
            return;
        }
        if (!_unlocked || _closed || _resizeEdge != 0 || _route != null) return;
        _preferences?.Close();
        var point = e.GetPosition(this);
        var button = ButtonAt(point);
        int edge = ResizeEdge(point);
        // Dock before taking capture. Interactive targets keep their own gestures.
        if (GameCapsuleGesture.ShouldDock(e.ClickCount, edge, button != null))
        {
            e.Handled = true;
            ReturnToDock();
            return;
        }

        if (!NativeMethods.GetCursorPos(out var p) || !CaptureMouse()) return;
        e.Handled = true;
        StopMotion();
        _origin = _position;
        _button = button;
        _atPress = _snapshot;
        _start = _last = new(p.X,p.Y);
        _anchorX = (_start.X-_origin.X)/_dpi;
        _anchorY = (_start.Y-_origin.Y)/_dpi;
        _moving = false;
        if (edge != 0)
        {
            BeginResize(edge, e.ClickCount == 2);
            return;
        }
        _screens = MonitorUtil.GetMonitors();
        _route = new(_start,_screens) { FromCapsule = true };
        _route.Sample(_start,Environment.TickCount64);
        _watch.Interval = TimeSpan.FromMilliseconds(28);
        _watch.Start();
        if (_button == null) Press();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_playbackOnly)
        {
            var over = ButtonAt(e.GetPosition(this));
            if (over != _fullscreenPress) _fullscreenPress = null;
            Cursor = over == null ? Cursors.Arrow : Cursors.Hand;
            return;
        }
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
            ScreenFor(cursor);
            _dragGrip = (cursor,_anchorX,_anchorY);
            _goal = GripOrigin(cursor,_anchorX,_anchorY);
            MoveTo(_goal);
            _last = cursor;
        }
        Cue(TaskbarWindow.IsCardReturnTarget(cursor) ? "FloatingCapsule.Return" :
            _route.Target != null ? _route.Hint : null);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _fullscreenPress = null;
        if (_playbackOnly) _atPress = null;
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_playbackOnly)
        {
            e.Handled = true;
            var pressed = _fullscreenPress;
            _fullscreenPress = null;
            bool sameTrack = _atPress?.SourceId == _snapshot?.SourceId && _atPress?.Title == _snapshot?.Title;
            _atPress = null;
            if (!_closed && sameTrack && pressed != null && pressed == ButtonAt(e.GetPosition(this)) &&
                SettingsManager.Current.TaskbarExperience.FullscreenCapsuleClickable &&
                (!Automatic || _foreground == NativeMethods.GetForegroundWindow()))
                pressed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }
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
        if (!_unlocked || _closed) return;
        e.Handled = true;
        if (_route != null || _resizeEdge != 0) Finish(false);
        else if (_preferences != null) _preferences.Close();
        else ShowCapsuleSettings();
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
            _dragGrip = null;
            Settle();
            if (_moving) GlideBack(_origin,false);
        }
        else if (TaskbarWindow.IsCardReturnTarget(_last)) ReturnToDock();
        else Land(target);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        // CreateCapsule also closes a window whose presentation failed before the hook was attached.
        if (_handle != IntPtr.Zero && HwndSource.FromHwnd(_handle) is { } source)
        {
            source.RemoveHook(CapsuleWindowProc);
            source.DpiChanged -= WindowHelper.OnPassiveWindowDpiChanged;
        }
        StopMotion();
        EndCarry();
        FocusLyricsWindow.PresentationChanged -= SyncFocus;
        _bar.CancelProgressScrub(immediate: true);
        _bar.EndLift(false);
        _bar.RequestPlaybackAsync = null;
        _watch.Stop();
        _watch.Tick -= Poll;
        Finish(false);
        base.OnClosed(e);
    }
}
