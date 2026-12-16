using AFMediaBar.Classes.Interop;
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
    private bool _returningToBar;
    internal bool IsCardPullActive => _pull != null || _returningToBar;

    // One real, non-interactive card throughout the gesture. Only its contents
    // scale; the layered window keeps its normal geometry and follows the pointer.
    internal void FollowCardPull(PixelPoint cursor, double reveal)
    {
        if (_isClosing) return;
        var interop = new WindowInteropHelper(this);
        if (_pull == null)
        {
            PixelPoint? previous = IsVisible && NativeMethods.GetWindowRect(interop.Handle, out var rect)
                ? new PixelPoint(rect.Left, rect.Top) : null;
            _pull = new(previous, MonitorUtil.GetMonitors().ToArray(), DesktopMotion.UseDecorativeEffects);
            Topmost = true;
            ShowActivated = false;
            IsHitTestVisible = false;
            TrayTrackPreview.PreparePassiveWindow(this);
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            CardTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            CardRoot.BeginAnimation(OpacityProperty, null);
            CardTranslate.Y = 0;
            CardRoot.Opacity = _pull.Animate ? .91 : 1;
        }

        var screen = default(MonitorUtil.MonitorInfo);
        foreach (var target in _pull.Screens)
        {
            if (!target.monitorArea.Contains(cursor.X, cursor.Y)) continue;
            screen = target;
            break;
        }
        if (screen.workArea.IsEmpty || screen.workArea.Width <= 0)
            screen = MonitorUtil.GetMonitorAt(new() { X = cursor.X, Y = cursor.Y });
        var position = CapsuleCardGesture.Place(cursor, ToWorkArea(screen),
            new Size(_activeSpec.WindowWidth, _activeSpec.WindowHeight));
        CardScale.ScaleX = CardScale.ScaleY = _pull.Animate ? reveal : 1;
        if (!IsVisible)
        {
            var origin = DesktopCardPlacementPolicy.Capture(position, NativeMethods.GetDpiForSystem());
            Left = origin.Left;
            Top = origin.Top;
            Show();
        }
        MovePulledCard(interop.Handle, position);
    }

    private static void MovePulledCard(nint hwnd, PixelPoint point) =>
        NativeMethods.SetWindowPos(hwnd, 0, point.X, point.Y, 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

    internal void EndCardPull(bool commit)
    {
        if (_pull is not { } pull || _isClosing) return;
        _pull = null;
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
        CardRoot.Opacity = CardScale.ScaleX = CardScale.ScaleY = 1;
        if (commit && pull.Animate)
        {
            var settle = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(210))
            {
                EasingFunction = EaseOutCubic, FillBehavior = FillBehavior.Stop
            };
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
            CardRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(.91, 1, TimeSpan.FromMilliseconds(145))
                { FillBehavior = FillBehavior.Stop });
        }
        if (commit) PersistLayout(SettingsManager.Current.DesktopCard with { IsOpen = true });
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
