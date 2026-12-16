using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using static AFMediaBar.Classes.Interop.NativeMethods;
using PixelPoint = System.Drawing.Point;
using PixelRect = System.Drawing.Rectangle;

namespace AFMediaBar.Views.Windows;

public partial class TaskbarWindow
{
    private enum CardPhase { Idle, HoverDelay, Peeking, Pressed, Held }
    private CardPhase _cardPhase;
    private DispatcherTimer? _cardPulse;
    private Window? _peekWindow;
    private DesktopMusicCardWindow? _pulledCard;
    private PixelPoint _cardDown;
    private PixelPoint? _lastPullPoint;
    private bool _suppressCardRelease;
    internal Func<DesktopMusicCardWindow?>? CardForPull { get; set; }
    internal Func<bool>? HasOpenPanel { get; set; }

    private bool CanShowCardPeek => CanAnchorPanel && !_fullscreenGameFocused && !_isDragging &&
        !PlayerMenu.IsOpen && !MediaControl.IsUpdateOverlayActive &&
        _lastSnapshot.IsConnected && !string.IsNullOrWhiteSpace(_lastSnapshot.Title);

    private bool OverTrackText => MediaControl.IsCardPullTarget(Mouse.DirectlyOver as DependencyObject, false);

    private void ScheduleCardPhase(CardPhase phase, int delay)
    {
        _cardPhase = phase;
        if (_cardPulse is null)
        {
            _cardPulse = new DispatcherTimer(DispatcherPriority.Input, Dispatcher);
            _cardPulse.Tick += CardPulse;
        }
        _cardPulse.Stop();
        _cardPulse.Interval = TimeSpan.FromMilliseconds(delay);
        _cardPulse.Start();
    }

    private void Capsule_Enter(object sender, MouseEventArgs e) => TrackCardGesture(e);

    private void Capsule_Leave(object sender, MouseEventArgs e)
    {
        if (_cardPhase != CardPhase.Held) CancelCardGesture();
    }

    private void Capsule_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (_cardPhase is CardPhase.Pressed or CardPhase.Held) CancelCardGesture();
    }

    private bool TrackCardGesture(MouseEventArgs e)
    {
        if (_cardPhase == CardPhase.Held)
        {
            // Coalesce pointer movement in the pull timer. Never move a top-level
            // window inside the Explorer child window's mouse callback.
            e.Handled = true;
            return true;
        }
        if (_cardPhase == CardPhase.Pressed)
        {
            if (e.LeftButton != MouseButtonState.Pressed || !StillOnCardPress())
                CancelCardGesture();
            return false;
        }
        if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released &&
            MediaControl.IsMouseOver && OverTrackText && CanShowCardPeek)
        {
            if (_cardPhase == CardPhase.Idle)
                ScheduleCardPhase(CardPhase.HoverDelay, CapsuleCardGesture.HoverMs);
        }
        else if (_cardPhase != CardPhase.Idle) CancelCardGesture();
        return false;
    }

    private void BeginCardHold(DependencyObject? source)
    {
        _suppressCardRelease = false;
        if (!CanShowCardPeek || !MediaControl.IsCardPullTarget(source, true) ||
            Mouse.RightButton == MouseButtonState.Pressed || !GetCursorPos(out var cursor))
        {
            CancelCardGesture();
            return;
        }
        _cardDown = new(cursor.X, cursor.Y);
        ScheduleCardPhase(CardPhase.Pressed, CapsuleCardGesture.HoldMs);
    }

    private bool StillOnCardPress() =>
        GetCursorPos(out var cursor) && TryGetConfirmedTaskbarViewport(out var viewport) &&
        CapsuleCardGesture.WithinSlop(_cardDown, new(cursor.X, cursor.Y), viewport.DpiScale);

    // The taskbar child does not activate or receive keyboard focus.
    private static bool EscapeHeld => (GetAsyncKeyState(0x1B) & 0x8000) != 0;

    private void CardPulse(object? sender, EventArgs e)
    {
        if (_cardPhase == CardPhase.Idle) return;
        if (!CanShowCardPeek || EscapeHeld || Mouse.RightButton == MouseButtonState.Pressed)
        {
            CancelCardGesture();
            return;
        }

        switch (_cardPhase)
        {
            case CardPhase.HoverDelay:
            case CardPhase.Peeking:
                if (!OverTrackText || Mouse.LeftButton == MouseButtonState.Pressed || HasOpenPanel?.Invoke() == true)
                {
                    CancelCardGesture();
                    return;
                }
                if (_cardPhase == CardPhase.HoverDelay)
                {
                    ScheduleCardPhase(CardPhase.Peeking, 120);
                    ShowCardPeek();
                }
                else if (_peekWindow?.Content is TrayPreviewContent content)
                    content.UpdateHint(CardPeekHint, CardPeekVolume);
                break;
            case CardPhase.Pressed:
                if (Mouse.LeftButton != MouseButtonState.Pressed || !StillOnCardPress() ||
                    Mouse.Captured is not null || !MediaControl.IsMouseOver ||
                    (_mediaBarLeftPressId != 0 && _leftWheelPress == _mediaBarLeftPressId) ||
                    !Mouse.Capture(MediaControl, CaptureMode.Element))
                {
                    CancelCardGesture();
                    return;
                }
                _isDragPending = false;
                _suppressCardRelease = true;
                ScheduleCardPhase(CardPhase.Held, 16);
                SetCapsuleLift(true);
                ShowCardPeek();
                break;
            case CardPhase.Held:
                if (!MediaControl.IsMouseCaptured || !GetCursorPos(out var cursor))
                {
                    CancelCardGesture();
                    return;
                }
                var point = new PixelPoint(cursor.X, cursor.Y);
                // A non-activating taskbar host might never receive the final WM_LBUTTONUP
                // when the pointer ends over another process. Always release capture.
                if ((GetAsyncKeyState(SystemParameters.SwapButtons ? 2 : 1) & 0x8000) == 0)
                {
                    FinishCardGesture(point);
                    return;
                }
                if (point == _lastPullPoint) break;
                _lastPullPoint = point;
                FollowCardPull(point);
                break;
        }
    }

    private string? CardPeekHint => _cardPhase == CardPhase.Held
        ? Translations.Get("DesktopCard.Pull.Ready")
        : MediaControl.CardPeekWheelHint ?? Translations.Get("DesktopCard.Pull.Hint");

    private PreviewVolume? CardPeekVolume => _cardPhase == CardPhase.Held ? null : MediaControl.CardPeekVolume;

    private void RefreshCardPeek()
    {
        if (!_lastSnapshot.IsConnected || string.IsNullOrWhiteSpace(_lastSnapshot.Title))
            CancelCardGesture();
        else if (_peekWindow?.Content is TrayPreviewContent content)
            content.Update(_lastSnapshot, CardPeekHint, CardPeekVolume);
    }

    private void ShowCardPeek()
    {
        if (_peekWindow != null) { RefreshCardPeek(); return; }
        var content = new TrayPreviewContent { Opacity = 0 };
        var window = _peekWindow = TrayTrackPreview.CreateWindow(content);
        RefreshCardPeek();
        MediaControl.SetCardPeekVisible(true);
        TrayTrackPreview.PreparePassiveWindow(window);
        window.Show();
        if (_peekWindow != window) return;
        TaskbarPopupPlacement.PositionFlyout(window, content, GetMediaBarScreenPhysicalBounds(),
            content.Width, content.Height, false, CurrentTaskbarEdge);
        content.Opacity = 1;
        if (!MotionPolicy.ResolveCurrent().UseDecorativeEffects) return;
        var scale = new ScaleTransform();
        content.RenderTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(175);
        content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        var rise = new DoubleAnimation(.91, 1, duration) { EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, rise);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, rise);
    }

    private void HideCardPeek()
    {
        if (_peekWindow is not { } window) return;
        _peekWindow = null;
        MediaControl.SetCardPeekVisible(false);
        window.Close();
    }

    private void SetCapsuleLift(bool lifted)
    {
        var host = MediaControl.InteractionSurface;
        if (!lifted && host.RenderTransform is not ScaleTransform) return;
        if (lifted && !MotionPolicy.ResolveCurrent().UseDecorativeEffects) return;
        host.RenderTransformOrigin = new Point(.5, .5);
        var scale = host.RenderTransform as ScaleTransform ?? new ScaleTransform();
        host.RenderTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(150);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(lifted ? 1.012 : 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(lifted ? 1.055 : 1, duration) { EasingFunction = ease });
    }

    private bool FollowCardPull(PixelPoint point)
    {
        if (!TryGetConfirmedTaskbarViewport(out var viewport)) return false;
        var bar = viewport.ClientOnScreen;
        var bounds = PixelRect.FromLTRB(bar.Left, bar.Top, bar.Right, bar.Bottom);
        var inward = CapsuleCardGesture.InwardDistance(bounds, CurrentTaskbarEdge, point, viewport.DpiScale);
        if (!CapsuleCardGesture.CanDrop(inward, _pulledCard != null,
            bounds.Contains(point) || (_pulledCard != null && IsCardReturnTarget(point))))
        {
            if (_pulledCard is not null)
            {
                _pulledCard.EndCardPull(commit: false);
                _pulledCard = null;
                if (_cardPhase == CardPhase.Held) ShowCardPeek();
            }
            return false;
        }
        _pulledCard ??= CardForPull?.Invoke();
        if (_pulledCard is null) return false;
        _pulledCard.FollowCardPull(point, CapsuleCardGesture.Reveal(inward));
        HideCardPeek();
        return true;
    }

    internal static bool IsCardReturnTarget(PixelPoint cursor)
    {
        if (Application.Current is not { } app) return false;
        foreach (var window in app.Windows.OfType<TaskbarWindow>())
        {
            if (!window.CanAnchorPanel || !window.TryGetConfirmedTaskbarViewport(out var viewport)) continue;
            var bar = viewport.ClientOnScreen;
            if (PixelRect.FromLTRB(bar.Left, bar.Top, bar.Right, bar.Bottom).Contains(cursor)) return true;
        }
        return false;
    }

    private bool ReleaseCardHold()
    {
        bool consume = _suppressCardRelease;
        _suppressCardRelease = false;
        if (_cardPhase != CardPhase.Held)
        {
            CancelCardGesture();
            return consume;
        }
        var release = CanShowCardPeek && !EscapeHeld && GetCursorPos(out var cursor)
            ? new PixelPoint(cursor.X, cursor.Y) : (PixelPoint?)null;
        FinishCardGesture(release);
        return true;
    }

    private void CancelCardGesture() => FinishCardGesture(null);

    private void FinishCardGesture(PixelPoint? release)
    {
        if (_cardPhase == CardPhase.Idle) return;
        bool held = _cardPhase == CardPhase.Held;
        _cardPhase = CardPhase.Idle;
        _cardPulse?.Stop();
        _lastPullPoint = null;
        var card = _pulledCard;
        _pulledCard = null;
        if (held)
        {
            SetCapsuleLift(false);
            if (MediaControl.IsMouseCaptured) MediaControl.ReleaseMouseCapture();
        }
        // Keep native Show/Close and settings writes outside child HWND input callbacks.
        var peek = _peekWindow;
        _peekWindow = null;
        if (peek != null) MediaControl.SetCardPeekVisible(false);
        if (peek == null && card == null && release == null) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
        {
            peek?.Close();
            if (release is { } point && CanShowCardPeek)
            {
                _pulledCard = card;
                bool commit = FollowCardPull(point);
                _pulledCard?.EndCardPull(commit);
                _pulledCard = null;
                HideCardPeek();
            }
            else card?.EndCardPull(commit: false);
        }));
    }
}
