using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Utils;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PixelPoint = System.Drawing.Point;

namespace AFMediaBar.Views.Windows;

public partial class DesktopMusicCardWindow
{
    private sealed record PullState(PixelPoint? Previous, MonitorUtil.MonitorInfo[] Screens, bool Animate);
    private PullState? _pull;
    private PixelPoint _pullCursor;
    private DesktopCardWorkArea _pullWork;
    private bool _returningToBar;
    private PixelPoint? _lastDeckPosition;
    private Vector _liftDelta;
    private double _liftTime;
    private Vector RemainingLift => _liftDelta * (1 - CapsuleCardGesture.Ease(_liftTime, 0, .112));
    internal bool IsCardPullActive => _pull != null || _returningToBar;

    // Initializing the window and its visual tree is expensive on the first
    // pull. A held capsule can prepare a hidden card without ever showing it.
    internal void PrepareCardPull()
    {
        if (_pull != null || _isClosing) return;
        var interop = new WindowInteropHelper(this);
        CloseTurntableZoom();
        PixelPoint? previous = IsVisible && NativeMethods.GetWindowRect(interop.Handle, out var rect)
            ? new PixelPoint(rect.Left, rect.Top) : null;
        _pull = new(previous, MonitorUtil.GetMonitors().ToArray(), DesktopMotion.UseDecorativeEffects);
        if (previous is null && _activeStyle != DesktopCardStyle.Turntable)
            ApplyStyleAndScaleGeometry(DesktopCardStyle.Turntable, _activeScale, _lyricsVisible, _hideArtwork, false);
        Topmost = true;
        ShowActivated = false;
        IsHitTestVisible = false;
        TrayTrackPreview.PreparePassiveWindow(this);
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        StopAlbumLift();
        CardRoot.BeginAnimation(OpacityProperty, null);
        CardTranslate.X = CardTranslate.Y = 0;
        _lastDeckPosition = null;
    }

    internal void FollowCardPull(PixelPoint cursor, double reveal, double distance, string? hint,
        LiftedAlbum? handoff = null)
    {
        if (_isClosing) return;
        PrepareCardPull();
        if (_pull == null) return;
        var interop = new WindowInteropHelper(this);
        // A parked or already open card reuses its HWND, never its old reveal.
        // Previous is only the destination for cancellation.
        bool pickingUp = _lastDeckPosition is null || CardRoot.Opacity == 0;
        if (pickingUp) _deck?.StartLift(handoff);

        CardRoot.Opacity = _pull.Animate ? .97 : 1;
        var screen = default(MonitorUtil.MonitorInfo);
        foreach (var target in _pull.Screens)
        {
            if (!target.monitorArea.Contains(cursor.X, cursor.Y)) continue;
            screen = target;
            break;
        }
        if (screen.workArea.IsEmpty || screen.workArea.Width <= 0)
            screen = MonitorUtil.GetMonitorAt(new() { X = cursor.X, Y = cursor.Y });
        var work = ToWorkArea(screen);
        PixelPoint position;
        if (_deck is { } deck)
        {
            double phase = !_pull.Animate || hint == "Turntable.Here" ? 1 : CapsuleCardGesture.PullPhase(distance, _activeSpec.ScaleFactor);
            var aperture = deck.TrackPull(phase, hint, _pull.Animate);
            phase = deck.RevealPhase;
            position = CapsuleCardGesture.PlaceDeck(cursor, work, _activeSpec, aperture, phase);
            if (pickingUp && _pull.Animate && handoff is { } album)
            {
                // Move the HWND from the live disc. Animating a translation
                // inside it would crop long lifts against the window boundary.
                var origin = CapsuleCardGesture.SpindleOrigin(album.CenterOnScreen, work, _activeSpec);
                _liftDelta = new Vector(origin.X - position.X, origin.Y - position.Y);
                _liftTime = 0;
            }
            position = WithLift(position);
            _pullCursor = cursor;
            _pullWork = work;
            CardScale.ScaleX = CardScale.ScaleY = 1;
        }
        else
        {
            position = CapsuleCardGesture.Place(cursor, work, new Size(_activeSpec.WindowWidth, _activeSpec.WindowHeight));
            CardScale.ScaleX = CardScale.ScaleY = _pull.Animate ? reveal : 1;
        }
        if (!IsVisible)
        {
            var origin = DesktopCardPlacementPolicy.Capture(position, NativeMethods.GetDpiForSystem());
            Left = origin.Left;
            Top = origin.Top;
            Show();
        }
        if (_deck == null || pickingUp || _lastDeckPosition != position)
            MovePulledCard(interop.Handle, position);
        _lastDeckPosition = position;
    }

    private PixelPoint WithLift(PixelPoint point)
    {
        var offset = RemainingLift;
        return new(point.X + (int)Math.Round(offset.X), point.Y + (int)Math.Round(offset.Y));
    }

    private void PlacePullFrame(Rect aperture, double phase, double seconds)
    {
        // Only the initial offset decays. New cursor motion is always passed
        // through, including a change of direction on the next frame.
        _liftTime += Math.Min(seconds, .025);
        var point = WithLift(CapsuleCardGesture.PlaceDeck(_pullCursor, _pullWork, _activeSpec, aperture, phase));
        if (point == _lastDeckPosition) return;
        _lastDeckPosition = point;
        MovePulledCard(new WindowInteropHelper(this).Handle, point);
    }

    private void StopAlbumLift()
    {
        _liftDelta = default;
        CardTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
    }

    // Keep the existing passive window for a reversal. Re-entering the work
    // area must not construct a second window or commit an intermediate drop.
    internal void ParkPullAtCapsule()
    {
        if (_pull == null || _isClosing || CardRoot.Opacity == 0) return;
        _deck?.StopPullMotion();
        StopAlbumLift();
        CardRoot.Opacity = 0;
    }

    private static void MovePulledCard(nint hwnd, PixelPoint point) =>
        NativeMethods.SetWindowPos(hwnd, 0, point.X, point.Y, 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

    internal void EndCardPull(bool commit)
    {
        if (_pull is not { } pull || _isClosing) return;
        _pull = null;
        _lastDeckPosition = null;
        var lift = RemainingLift;
        var remainingLift = new Vector(CardTranslate.X + lift.X * 96 / Math.Max(1u, _pullWork.DpiX),
                                       CardTranslate.Y + lift.Y * 96 / Math.Max(1u, _pullWork.DpiY));
        StopAlbumLift();
        if (!commit) _deck?.FinishPull(false);
        if (!commit && pull.Previous is null)
        {
            Close();
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (!commit && pull.Previous is { } previous)
            MovePulledCard(hwnd, previous);
        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
            style & ~(NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT));
        IsHitTestVisible = true;
        ShowActivated = true;
        Topmost = SettingsManager.Current.DesktopCard.Topmost;

        var from = CardScale.ScaleX;
        var opacity = CardRoot.Opacity;
        CardRoot.Opacity = CardScale.ScaleX = CardScale.ScaleY = 1;
        if (commit && pull.Animate && opacity < 1)
            CardRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, 1, TimeSpan.FromMilliseconds(145))
                { FillBehavior = FillBehavior.Stop });
        if (commit && pull.Animate && _deck is null)
        {
            var settle = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(210))
            {
                EasingFunction = EaseOutCubic, FillBehavior = FillBehavior.Stop
            };
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
        }
        if (commit)
        {
            if (_deck is { } deck)
            {
                // Place the native window once. The visible portion and the
                // remaining travel now share one clock and the same bounds.
                var spec = _activeSpec;
                var work = _pullWork;
                var cursor = _pullCursor;
                var target = CapsuleCardGesture.PlaceDeck(cursor, work, spec, CapsuleCardGesture.Pose(1).Aperture, 1);
                var dpi = VisualTreeHelper.GetDpi(this);
                double startPhase = deck.RevealPhase;
                deck.FinishPull(pull.Animate, (visible, phase) =>
                {
                    var pos = CapsuleCardGesture.PlaceDeck(cursor, work, spec, visible, phase);
                    double remaining = 1 - CapsuleCardGesture.Ease(phase, startPhase, 1);
                    var delta = new Vector((pos.X - target.X) / dpi.DpiScaleX, (pos.Y - target.Y) / dpi.DpiScaleY);
                    var offset = CapsuleCardGesture.ConstrainLanding(spec, visible, delta + remainingLift * remaining);
                    CardTranslate.X = offset.X;
                    CardTranslate.Y = offset.Y;
                });
                MovePulledCard(hwnd, target);
            }
            EnsurePlacementOnVisibleWorkArea();
            PersistLayout(SettingsManager.Current.DesktopCard with { IsOpen = true, Style = _activeStyle }, userMoved: true);
        }
    }

    // DragMove returns for a plain click and for Esc as well. Only a real move
    // ending over a taskbar with an available capsule can dismiss the card.
    private bool TryReturnToTaskbar(nint hwnd, NativeMethods.RECT before)
    {
        if (_isClosing || _isAutoSecondarySession || IsCardPullActive ||
            !NativeMethods.GetWindowRect(hwnd, out var after) ||
            CapsuleCardGesture.WithinSlop(new(before.Left, before.Top), new(after.Left, after.Top),
                VisualTreeHelper.GetDpi(this).DpiScaleX) ||
            !NativeMethods.GetCursorPos(out var cursor) ||
            !TaskbarWindow.IsCardReturnTarget(new(cursor.X, cursor.Y))) return false;

        ReturnToTaskbar(new Point(cursor.X, cursor.Y));
        return true;
    }

    internal void ReturnToTaskbar(Point cursor)
    {
        _returningToBar = true;
        IsHitTestVisible = false;
        void Dismiss()
        {
            if (_isClosing) return;
            // Keep the last usable desktop position for the next menu open.
            SettingsManager.SetDesktopCardSettings(SettingsManager.Current.DesktopCard with { IsOpen = false });
            Close();
        }
        if (!DesktopMotion.UseDecorativeEffects)
        {
            Dismiss();
            return;
        }
        var local = CardRoot.PointFromScreen(cursor);
        CardRoot.RenderTransformOrigin = new Point(
            Math.Clamp(local.X / Math.Max(1, CardRoot.ActualWidth), 0, 1),
            Math.Clamp(local.Y / Math.Max(1, CardRoot.ActualHeight), 0, 1));
        var shrink = new DoubleAnimation(.16, TimeSpan.FromMilliseconds(195)) { EasingFunction = EaseOutCubic };
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(195));
        fade.Completed += (_, _) => Dismiss();
        CardRoot.BeginAnimation(OpacityProperty, fade);
    }
}
