using System.Diagnostics;
using AFMediaBar.Classes.Interop;
using static AFMediaBar.Classes.Services.BackgroundPlayerWindow;
using static AFMediaBar.Classes.Services.NetEaseClientFavorite;

namespace AFMediaBar.Classes.Services;

internal static partial class NetEaseProgress
{
    // A minimized CEF host loses its layout. Its renderer can still expose the old
    // progress bar while parked under an unrelated, hidden Chromium widget.
    private const uint ChildLayoutFlags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOZORDER |
        NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_ASYNCWINDOWPOS;

    private static nint CollapsedBrowser(nint host, int pid)
    {
        if (!NativeMethods.IsIconic(host)) return 0;
        var browser = NativeMethods.FindWindowEx(host, 0, "CefBrowserWindow", null);
        return Owns(browser, pid) && GetClientRect(browser, out var bounds) &&
            bounds.Right == 0 && bounds.Bottom == 0 ? browser : 0;
    }

    internal static (int Width, int Height)? MinimizedLayout(int width, int height, uint dpi)
    {
        if (dpi is < 96 or > 768 || width <= 0 || height <= 0) return null;
        int Logical(int value) => (int)Math.Round(value * (96d / dpi));
        var w = Logical(width);
        var h = Logical(height);
        return w is >= 600 and <= 8192 && h is >= 320 and <= 8192 ? (w, h) : null;
    }

    private static (int Width, int Height)? ClientSize(nint window)
    {
        var previous = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(window));
        try
        {
            return GetClientRect(window, out var bounds) ? (bounds.Right, bounds.Bottom) : null;
        }
        finally
        {
            if (previous != 0) SetThreadDpiAwarenessContext(previous);
        }
    }

    private static bool ResizeBrowser(nint browser, int width, int height)
    {
        // Configure the worker making this exact Win32 call. Thread pool continuations
        // may otherwise apply desktop scaling a second time after an await.
        var previous = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(browser));
        if (previous == 0) return false;
        try
        {
            return NativeMethods.SetWindowPos(browser, 0, 0, 0, width, height, ChildLayoutFlags);
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    private static async Task<NetEaseSeekResult> SeekMinimizedAsync(
        nint host, nint browser, int pid, double target, double duration,
        Func<bool> stillSelected, NetEaseLiveClockReader readClock)
    {
        var visible = NativeMethods.IsWindowVisible(host);
        bool SameWindow() => Owns(host, pid) && Owns(browser, pid) &&
            NativeMethods.IsIconic(host) && NativeMethods.IsWindowVisible(host) == visible &&
            NativeMethods.FindWindowEx(host, 0, "CefBrowserWindow", null) == browser;
        if (Renderers(host, pid).Take(2).ToArray() is not [var renderer] ||
            !Owns(renderer, pid) || ClientSize(renderer) is not { } size ||
            MinimizedLayout(size.Width, size.Height, NativeMethods.GetDpiForWindow(renderer)) is not { } layout ||
            !stillSelected() || !SameWindow() || CollapsedBrowser(host, pid) != browser)
            return NetEaseSeekResult.Skipped;

        // Only size the existing child. Never show or change the state of the player.
        ClearBarCache();
        if (!ResizeBrowser(browser, layout.Width, layout.Height))
            return NetEaseSeekResult.Skipped;

        try
        {
            var started = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 600)
            {
                await Task.Delay(20).ConfigureAwait(false);
                if (!SameWindow() || !stillSelected()) return NetEaseSeekResult.Skipped;
                var widget = NativeMethods.FindWindowEx(browser, 0, "Chrome_WidgetWin_0", null);
                if (!Owns(widget, pid) || ClientSize(widget) != layout) continue;
                var attached = NativeMethods.FindWindowEx(widget, 0, "Chrome_RenderWidgetHostHWND", null);
                if (!Owns(attached, pid)) continue;

                bool Ready() => stillSelected() && SameWindow() && Owns(widget, pid) && Owns(attached, pid) &&
                    NativeMethods.GetParent(widget) == browser && NativeMethods.GetParent(attached) == widget &&
                    ClientSize(widget) == layout;
                // Chromium forwards the mouse message to the widget. Its client area
                // can be smaller than the renderer on a mixed-DPI desktop.
                await Task.Delay(60).ConfigureAwait(false);
                if (!Ready()) return NetEaseSeekResult.Skipped;
                if (!TryFindWidestBarInRenderer(attached, pid, out var bar, out var cold, widget))
                {
                    if (!cold) return NetEaseSeekResult.Skipped;
                    await Task.Delay(ColdStartRetryDelayMs).ConfigureAwait(false);
                    if (!Ready() || !TryFindWidestBarInRenderer(attached, pid, out bar, out _, widget))
                        return NetEaseSeekResult.Skipped;
                }
                if (!readClock(out var from, out _, out _) || !Ready())
                    return NetEaseSeekResult.Skipped;
                var timestamp = Stopwatch.GetTimestamp();
                var sent = await DispatchBarClickAsync(bar, pid, target, duration, Ready).ConfigureAwait(false);
                if (!sent.HasValue) return NetEaseSeekResult.Skipped;
                if (!sent.Value) return NetEaseSeekResult.Unconfirmed;
                return await PollSeekConfirmationAsync(from, target, stillSelected, readClock, bar.Width,
                    ReadbackPollAttempts, timestamp).ConfigureAwait(false);
            }
            return NetEaseSeekResult.Skipped;
        }
        finally
        {
            // The user can restore the player or replace its page during any await.
            if (SameWindow() && ClientSize(browser) is { } current && (current == layout || current == (0, 0)) &&
                ResizeBrowser(browser, 0, 0))
            {
                // Keep the seek gate until the asynchronous resize has reached CEF.
                // A second click must not treat the temporary layout as a normal window.
                for (var i = 0; i < 12 && SameWindow() && ClientSize(browser) == layout; i++)
                    await Task.Delay(10).ConfigureAwait(false);
            }
        }
    }
}
