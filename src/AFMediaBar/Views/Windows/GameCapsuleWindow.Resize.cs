using System.Windows.Input;
using System.Windows.Media;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;

namespace AFMediaBar.Views.Windows;

internal sealed partial class GameCapsuleWindow
{
    private double _baseWidth;
    private int _preferredWidth, _shownWidth, _resizeEdge;
    private Size _beforeResize;

    private Rect DesktopBounds => _current.workArea.Width > 0 && _current.workArea.Height > 0
        ? _current.workArea : _current.monitorArea;

    private void ApplyWidth(int requested)
    {
        int width = GameCapsuleGesture.FitWidth(requested, DesktopBounds, _dpi);
        if (_shownWidth == width) return;
        _shownWidth = width;
        // Scale the same layout as a unit, including the hit targets and cover.
        double scale = width / _baseWidth;
        _face.LayoutTransform = new ScaleTransform(scale, scale);
        if (IsLoaded) UpdateLayout();
    }

    private int ResizeEdge(Point point)
    {
        if (!_landed || !_unlocked || _inFlight || _returning || ButtonAt(point) != null) return 0;
        if (point.X <= 12) return -1;
        return point.X >= ActualWidth - 12 ? 1 : 0;
    }

    private void ShowResizeCursor(bool resize)
    {
        var cursor = resize ? Cursors.SizeWE : Cursors.SizeAll;
        if (Cursor == cursor && (!resize || _back.ToolTip != null)) return;
        Cursor = cursor;
        _back.ToolTip = resize ? Translations.Get("FloatingCapsule.Resize") : null;
    }

    private void BeginResize(int edge, bool reset)
    {
        _resizeEdge = edge;
        _beforeResize = RenderSize;
        _back.ToolTip = null;
        _atPress = null;
        if (reset)
        {
            ResizeTo(TaskbarExperienceSettings.DefaultFloatingCapsuleWidth);
            FinishResize(true, reset: true);
            return;
        }
        _watch.Interval = TimeSpan.FromMilliseconds(16);
        _watch.Start();
    }

    private void TrackResize()
    {
        if (!NativeMethods.GetCursorPos(out var point)) { FinishResize(false); return; }
        int dx = point.X - _start.X;
        if (!_moving && Math.Abs(dx) < 3 * _dpi) return;
        _moving = true;
        ResizeTo((int)Math.Round(_beforeResize.Width + _resizeEdge * dx / _dpi));
    }

    private void ResizeTo(int width)
    {
        ApplyWidth(width);
        var next = GameCapsuleGesture.ResizeOrigin(_origin, _beforeResize, RenderSize, _resizeEdge, DesktopBounds, _dpi);
        if (next != _position) MoveTo(next);
    }

    private void FinishResize(bool commit, bool reset = false)
    {
        _resizeEdge = 0;
        _watch.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_closed) return;
        ShowResizeCursor(false);
        if (!commit)
        {
            ApplyWidth(_preferredWidth);
            MoveTo(_origin);
            return;
        }
        if (!reset && !_moving) return;
        int width = reset ? TaskbarExperienceSettings.DefaultFloatingCapsuleWidth : _shownWidth;
        if (_preferredWidth == width) return;
        _preferredWidth = width;
        var current = SettingsManager.Current.TaskbarExperience;
        SettingsManager.SetTaskbarExperienceSettings(current with { FloatingCapsuleWidth = width });
    }
}
