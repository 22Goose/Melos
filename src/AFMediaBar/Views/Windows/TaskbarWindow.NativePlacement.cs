using System.Diagnostics;
using System.Runtime.InteropServices;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Services;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Views.Windows;

public partial class TaskbarWindow
{
    // Keep the old 220 ms reveal verifier and the ordinary 1.5 s cadence; never add a high-rate shell poll.
    private const int PromptHostRechecks = 2;
    private static readonly long HostSettleSpacing = Math.Max(1, Stopwatch.Frequency * 120 / 1000);
    private TaskbarClientViewport? _confirmedTaskbarViewport;
    private readonly NativePlacement _nativePlacement = new();
    private int _promptHostRechecksRemaining = PromptHostRechecks;

    private void InvalidateNativeTaskbarPlacement()
    {
        _coldProbeCheck.Cancel();
        _confirmedTaskbarViewport = null;
        _nativePlacement.Invalidate();
        _promptHostRechecksRemaining = PromptHostRechecks;
    }

    private bool TryGetConfirmedTaskbarViewport(out TaskbarClientViewport viewport)
    {
        viewport = default;
        if (_confirmedTaskbarViewport is not { } proof || proof.Child != _windowHandle ||
            proof.Parent != _lastTaskbarHandle)
        {
            return false;
        }

        viewport = proof;
        return true;
    }

    private bool ConfirmNativeTaskbarPlacement(IntPtr parent, IntPtr child, RECT outerBefore, double dpiScale)
    {
        _confirmedTaskbarViewport = null;
        if (!_nativePlacement.TryMeasure(_taskBarService, parent, child, outerBefore, dpiScale, out var viewport, _independentDock) ||
            HostUnavailable || IsTaskbarPresentationSuspended || parent != _lastTaskbarHandle || child != _windowHandle)
            return false;

        _confirmedTaskbarViewport = new TaskbarClientViewport(child, parent, viewport, dpiScale);
        _promptHostRechecksRemaining = PromptHostRechecks;
        return true;
    }

    // SetWindowPos can synchronously re-enter the window procedure. A notification invalidating
    // placement during that call wins, even if the two outer rectangles happen to be identical.
    internal sealed class NativePlacement
    {
        private long _nextRequest;
        internal int Revision { get; private set; }

        internal void Invalidate()
        {
            Revision++;
            _nextRequest = 0;
        }

        internal bool TryMeasure(ITaskbarDockService service, IntPtr parent, IntPtr child, RECT outerBefore,
            double dpiScale, out RECT viewport, TaskbarDockService.ParkingTarget? independent = null)
        {
            viewport = default;
            var revision = Revision;
            if (!TryReadTaskbarPlacement(service, parent, child, outerBefore, independent, out var area, out var childBounds) ||
                revision != Revision)
                return false;

            bool move = !IsChildRectAlignedWithTaskbar(childBounds, area);
            if (!move && independent is { } aligned && !TaskbarDockService.AlignIndependent(aligned, area, false))
                return false;
            if (move)
            {
                long now = Stopwatch.GetTimestamp();
                if (now < _nextRequest)
                    return false;

                _nextRequest = now + HostSettleSpacing;
                if (independent is { } popup)
                {
                    if (!TaskbarDockService.AlignIndependent(popup, area, true))
                        return false;
                }
                else
                {
                    service.SetWindowPosition(child, parent, outerBefore,
                        area.Right - area.Left, area.Bottom - area.Top);
                }

                if (revision != Revision ||
                    !TryReadTaskbarPlacement(service, parent, child, outerBefore, independent, out area, out childBounds) ||
                    !IsChildRectAlignedWithTaskbar(childBounds, area))
                    return false;
            }

            if (service.GetTaskbarDpiScale(parent) != dpiScale || revision != Revision)
                return false;

            _nextRequest = 0;
            viewport = area;
            return true;
        }
    }

    private static bool TryReadTaskbarPlacement(ITaskbarDockService service, IntPtr parent, IntPtr child, RECT outerBefore,
        TaskbarDockService.ParkingTarget? independent, out RECT viewport, out RECT childBounds)
    {
        viewport = default;
        childBounds = default;
        bool Attached() => independent is { } popup
            ? popup.Independent && popup.Child == child && popup.Tray == parent && popup.IsCurrent
            : GetParent(child) == parent;
        if (!Attached() || !ReadTaskbarClientRect(parent, out var area) ||
            area.Right <= area.Left || area.Bottom <= area.Top)
        {
            return false;
        }

        // Two points as a RECT also lets Windows account for a mirrored client area.
        // MapWindowPoints can legitimately return zero when no translation was required.
        int delta = MapDockedTaskbarClientRect(parent, IntPtr.Zero, ref area, 2);
        if ((delta == 0 && Marshal.GetLastPInvokeError() != 0) ||
            !GetWindowRect(child, out childBounds) ||
            !service.TryGetTaskbarRect(parent, out var outerAfter) ||
            !outerBefore.Equals(outerAfter) || !Attached())
        {
            return false;
        }

        viewport = area;
        return viewport.Right > viewport.Left && viewport.Bottom > viewport.Top;
    }

    private void RetryUnconfirmedTaskbarPlacement()
    {
        _confirmedTaskbarViewport = null;
        if (HostUnavailable)
            return;
        SetSafePlacement(false);
        ApplyMediaBarVisibility();
        if (IsTaskbarPresentationSuspended || _taskbarPostRevealVerifyTimer.IsEnabled ||
            _promptHostRechecksRemaining == 0)
        {
            return;
        }

        _promptHostRechecksRemaining--;
        _taskbarPostRevealVerifyTimer.Start();
    }

    // A single measured coordinate space for placement, animation, occupancy queries and dragging.
    private readonly record struct TaskbarClientViewport(IntPtr Child, IntPtr Parent, RECT ClientOnScreen, double DpiScale);

    [DllImport("user32.dll", EntryPoint = "GetClientRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadTaskbarClientRect(IntPtr hwnd, out RECT area);

    [DllImport("user32.dll", EntryPoint = "MapWindowPoints", SetLastError = true)]
    private static extern int MapDockedTaskbarClientRect(IntPtr from, IntPtr to, ref RECT area, uint points);
}
