// Taskbar docking engine, ported from FluentFlyout
// (https://github.com/ManualDinosaur/FluentFlyout, GPL-3.0-or-later).
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using AFMediaBar.Classes.Utils;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 任务栏停靠服务：将媒体栏窗口嵌入到 Windows Explorer 任务栏中。
/// Taskbar docking service: embeds the media bar window into the Windows Explorer taskbar.
///
/// 职责 Responsibilities:
/// 1. 定位指定监视器的任务栏窗口（主任务栏或副任务栏）
///    Locate taskbar window on specified monitor (main or secondary)
/// 2. 将媒体栏窗口设置为任务栏的子窗口（停靠）
///    Set media bar window as child of taskbar (docking)
/// 3. 计算并应用媒体栏在任务栏中的位置和大小
///    Calculate and apply media bar position and size within taskbar
/// 4. 应用输入区域（点击穿透），使任务栏其他部分仍可交互
///    Apply input region (click-through) so rest of taskbar remains interactive
///
/// 算法 Algorithm:
/// 1. GetSelectedTaskbarHandle: 根据显示器设备标识查找对应的任务栏 HWND
///    Find taskbar HWND for the specified monitor device identifier
/// 2. DockWindowAsync: Win10 使用独立窗口，Win11 可选独立窗口
///    Keep an independent popup on Win10 and optionally on Win11
/// 3. SetWindowPosition: 计算物理像素位置并调用 SetWindowPos
///    Calculate physical pixel position and call SetWindowPos
/// 4. ApplyInputRegion: 创建 GDI 区域并通过 SetWindowRgn 限制输入区域
///    Create GDI region and restrict input area via SetWindowRgn
///
/// ⚠️ 注意 Note:
/// 此服务移植自 FluentFlyout (GPL-3.0-or-later)，包含复杂的 Win32 API 调用和多监视器处理。
/// This service is ported from FluentFlyout (GPL-3.0-or-later), contains complex Win32 API calls and multi-monitor handling.
/// </summary>
public class TaskbarDockService : ITaskbarDockService
{
    // All displays must agree for the process lifetime. Even one attached child
    // can couple the WPF dispatcher's input to Explorer after a display change.
    internal static bool NeedsIndependentDock(int build, bool requested = false) =>
        build is >= 10240 and < 22000 || (build >= 22000 && requested);
    internal static bool IndependentHost { get; private set; } = NeedsIndependentDock(Environment.OSVersion.Version.Build);
    internal static void InitializeHosting(bool requested) =>
        IndependentHost = NeedsIndependentDock(Environment.OSVersion.Version.Build, requested);

    private const uint WM_NULL = 0x0000;
    private const uint SMTO_BLOCK = 0x0001;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const int WS_EX_NOPARENTNOTIFY = 0x00000004;
    private const uint GW_OWNER = 4;
    private const int ToolWindow = 0x80; // WS_EX_TOOLWINDOW
    private const int Topmost = 0x08; // WS_EX_TOPMOST

    [DllImport("user32.dll", EntryPoint = "SetWindowPos", ExactSpelling = true)]
    private static extern bool PositionPopup(nint window, nint after, int x, int y, int width, int height, uint flags);

    // Follow the tray's actual Z order, including when Explorer yields to a fullscreen
    // application. Do not pin the capsule above Start, flyouts or other topmost windows.
    internal static bool AlignIndependent(ParkingTarget binding, RECT area, bool move)
    {
        const uint previous = 3; // GW_HWNDPREV
        const uint noOwnerZOrder = 0x0200;
        if (!binding.Independent || !binding.IsCurrent || !IsWindowVisible(binding.Tray))
            return false;
        var after = GetWindow(binding.Tray, previous);
        bool top = (GetWindowLong(binding.Tray, GWL_EXSTYLE) & Topmost) != 0;
        bool wasTop = (GetWindowLong(binding.Child, GWL_EXSTYLE) & Topmost) != 0;
        bool aligned = after == binding.Child && top == wasTop;
        if (aligned && !move)
            return true;
        if (after == 0 || after == binding.Child || (!top && (GetWindowLong(after, GWL_EXSTYLE) & Topmost) != 0))
            after = top ? -1 : wasTop ? -2 : 0; // HWND_TOPMOST / HWND_NOTOPMOST / HWND_TOP
        return PositionPopup(binding.Child, after, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top,
            SWP_NOACTIVATE | noOwnerZOrder | (aligned ? SWP_NOZORDER : 0) | (move ? 0 : SWP_NOMOVE | SWP_NOSIZE));
    }
    private const uint GA_PARENT = 1;

    private readonly IDisplayMonitorService _displayMonitorService;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out UIntPtr result);

    internal static bool IsTargetWindowResponsive(IntPtr handle) =>
        handle != IntPtr.Zero &&
        IsWindow(handle) &&
        SendMessageTimeout(
            handle,
            WM_NULL,
            UIntPtr.Zero,
            IntPtr.Zero,
            SMTO_ABORTIFHUNG | SMTO_BLOCK,
            TaskbarRecoveryPolicy.ExplorerResponsiveTimeoutMs,
            out _) != IntPtr.Zero;

    /// <summary>创建使用共享显示器目录的任务栏停靠服务。 / Creates a taskbar docking service using the shared display catalog.</summary>
    public TaskbarDockService(IDisplayMonitorService displayMonitorService)
    {
        _displayMonitorService = displayMonitorService;
    }

    /// <summary>
    /// 获取选定监视器上的任务栏句柄（主任务栏或副任务栏）。
    /// Get taskbar handle on selected monitor (main or secondary taskbar).
    ///
    /// 算法 Algorithm:
    /// 1. 获取监视器列表，按设备标识匹配并应用回退
    ///    Get the monitor list, match by device identifier, and apply fallback
    /// 2. 检查主任务栏是否在目标监视器上
    ///    Check if main taskbar is on target monitor
    /// 3. 单监视器：直接返回主任务栏
    ///    Single monitor: return main taskbar directly
    /// 4. 双监视器：查找 Shell_SecondaryTrayWnd
    ///    Dual monitor: find Shell_SecondaryTrayWnd
    /// 5. 多监视器：枚举所有窗口查找匹配的副任务栏
    ///    Multi-monitor: enumerate all windows to find matching secondary taskbar
    /// </summary>
    public IntPtr GetSelectedTaskbarHandle(string? selectedMonitorDeviceId, out bool isMainTaskbarSelected)
    {
        var monitors = _displayMonitorService.GetMonitors();
        var selectedMonitor = DisplayTargetPolicy.ResolveFixed(monitors, selectedMonitorDeviceId);
        isMainTaskbarSelected = true;

        // 获取主任务栏并检查是否在选定的监视器上
        // Get the main taskbar and check if it is on the selected monitor.
        var mainHwnd = FindWindow("Shell_TrayWnd", null);
        if (selectedMonitor is null)
            return mainHwnd;

        bool Matches(IntPtr hwnd, bool main)
        {
            var owner = TryGetTaskbarRect(hwnd, out var rect)
                ? TaskbarMonitorPolicy.ResolveOwner(monitors, rect, main)
                : null;
            return string.Equals(owner?.DeviceId ?? MonitorUtil.GetMonitor(hwnd).deviceId,
                selectedMonitor.DeviceId, StringComparison.OrdinalIgnoreCase);
        }

        if (monitors.Count == 1 || mainHwnd != IntPtr.Zero && Matches(mainHwnd, true))
            return mainHwnd;

        isMainTaskbarSelected = false;
        if (monitors.Count == 2)
        {
            var hwnd = FindWindow("Shell_SecondaryTrayWnd", null);
            if (hwnd != IntPtr.Zero && Matches(hwnd, false))
                return hwnd;

            isMainTaskbarSelected = true;
            return mainHwnd;
        }

        // 多于两个监视器：枚举所有窗口以查找属于选定监视器的 Shell_SecondaryTrayWnd
        // More than two monitors: enumerate all windows to find the Shell_SecondaryTrayWnd
        // that belongs to the selected monitor.

        IntPtr secondHwnd = IntPtr.Zero;
        StringBuilder className = new(256); // 256 是最大类名长度 256 is the maximum class name length
        IntPtr CheckWindowClass(IntPtr wnd)
        {
            GetClassName(wnd, className, className.Capacity);
            if (className.ToString() == "Shell_SecondaryTrayWnd" && Matches(wnd, false))
            {
                return wnd;
            }
            return IntPtr.Zero;
        }

        // 在主任务栏线程中创建的窗口是常见情况且查找速度很快
        // Windows created in the main taskbar's thread are the common case and very fast to find.
        // 在罕见情况下 Shell_TrayWnd 和 Shell_SecondaryTrayWnd 位于不同线程
        // In rare cases Shell_TrayWnd and Shell_SecondaryTrayWnd live on different threads.
        if (mainHwnd != IntPtr.Zero)
        {
            uint threadId = GetWindowThreadProcessId(mainHwnd, IntPtr.Zero);
            EnumThreadWindows(threadId, (wnd, param) =>
            {
                secondHwnd = CheckWindowClass(wnd);
                return secondHwnd == IntPtr.Zero; // false 停止枚举 false stops the enumeration
            }, IntPtr.Zero);

            if (secondHwnd != IntPtr.Zero)
                return secondHwnd;
        }

        // 回退：搜索所有窗口 Fallback: search all windows.
        EnumWindows((wnd, param) =>
        {
            secondHwnd = CheckWindowClass(wnd);
            return secondHwnd == IntPtr.Zero;
        }, IntPtr.Zero);

        if (secondHwnd != IntPtr.Zero)
            return secondHwnd;

        // 在选定的监视器上未找到任务栏；回退到主任务栏
        // No taskbar found on the selected monitor; fall back to the main taskbar.
        isMainTaskbarSelected = true;
        return mainHwnd;
    }

    /// <summary>
    /// 获取任务栏的 DPI 缩放比例。
    /// Get taskbar DPI scaling factor.
    /// </summary>
    public double GetTaskbarDpiScale(IntPtr taskbarHandle)
    {
        if (taskbarHandle == IntPtr.Zero)
            return 0;
        return GetDpiForWindow(taskbarHandle) / 96.0;
    }

    /// <summary>
    /// 读取任务栏的物理像素矩形；句柄无效或 Win32 查询失败时返回 <see langword="false"/>。
    /// Reads the taskbar rectangle in physical pixels; returns <see langword="false"/> for an invalid handle or failed Win32 query.
    /// </summary>
    public bool TryGetTaskbarRect(IntPtr taskbarHandle, out RECT rect)
    {
        rect = default;
        return taskbarHandle != IntPtr.Zero && GetWindowRect(taskbarHandle, out rect);
    }

    /// <inheritdoc />
    public Rect GetTaskbarMonitorBounds(IntPtr taskbarHandle, RECT rect)
    {
        var monitors = _displayMonitorService.GetMonitors();
        if (monitors.Count == 1)
            return monitors[0].MonitorArea;
        var name = new StringBuilder(64);
        GetClassName(taskbarHandle, name, name.Capacity);
        bool? main = name.ToString() switch
        {
            "Shell_TrayWnd" => true,
            "Shell_SecondaryTrayWnd" => false,
            _ => null
        };
        return TaskbarMonitorPolicy.ResolveOwner(monitors, rect, main)?.MonitorArea ??
               MonitorUtil.GetMonitor(taskbarHandle).monitorArea;
    }

    /// <summary>
    /// 只读本屏几何，Explorer 重建期间不在界面线程等待主任务栏。
    /// Use local geometry only. Never wait on the primary shell while Explorer rebuilds a tray.
    /// </summary>
    public TaskbarEdge GetTaskbarEdge(IntPtr taskbarHandle) =>
        TryGetTaskbarRect(taskbarHandle, out var rect)
            ? ResolveEdge(rect, GetTaskbarMonitorBounds(taskbarHandle, rect))
            : TaskbarEdge.Bottom;

    /// <summary>
    /// 根据任务栏物理像素矩形与显示器物理边界解析停靠边缘，同时兼容自动隐藏与第三方竖向/顶部任务栏工具。
    /// Resolves the docked edge from the taskbar's physical rectangle and its monitor bounds, handling auto-hide and third-party side/top taskbar tools.
    /// </summary>
    public static TaskbarEdge ResolveEdge(RECT taskbarRect, Rect monitorBounds, TaskbarEdge? appBarFallback = null)
    {
        var width = taskbarRect.Right - taskbarRect.Left;
        var height = taskbarRect.Bottom - taskbarRect.Top;
        if (width <= 0 || height <= 0)
            return appBarFallback ?? TaskbarEdge.Bottom;

        var hasMonitorBounds = !monitorBounds.IsEmpty && monitorBounds.Width > 0 && monitorBounds.Height > 0;
        if (height > width)
        {
            if (hasMonitorBounds)
            {
                var centerX = (taskbarRect.Left + taskbarRect.Right) / 2.0;
                var distanceToLeft = centerX - monitorBounds.Left;
                var distanceToRight = monitorBounds.Right - centerX;
                return distanceToLeft <= distanceToRight ? TaskbarEdge.Left : TaskbarEdge.Right;
            }

            return appBarFallback is TaskbarEdge.Left or TaskbarEdge.Right
                ? appBarFallback.Value
                : TaskbarEdge.Left;
        }

        if (hasMonitorBounds)
        {
            var centerY = (taskbarRect.Top + taskbarRect.Bottom) / 2.0;
            var distanceToTop = centerY - monitorBounds.Top;
            var distanceToBottom = monitorBounds.Bottom - centerY;
            return distanceToTop < distanceToBottom ? TaskbarEdge.Top : TaskbarEdge.Bottom;
        }

        return appBarFallback is TaskbarEdge.Top or TaskbarEdge.Bottom
            ? appBarFallback.Value
            : TaskbarEdge.Bottom;
    }

    /// <summary>
    /// 根据任务栏停靠边缘判断其是否为左右侧竖向任务栏。
    /// Determines whether the taskbar is docked vertically from its resolved screen edge.
    /// </summary>
    public bool IsTaskbarVertical(IntPtr taskbarHandle) =>
        GetTaskbarEdge(taskbarHandle) is TaskbarEdge.Left or TaskbarEdge.Right;

    /// <inheritdoc />
    public async Task<bool> DockWindowAsync(IntPtr windowHandle, IntPtr taskbarHandle, Func<bool> canAttach, bool independent = false)
    {
        uint thread = GetCurrentThreadId();
        if (windowHandle == IntPtr.Zero || windowHandle == taskbarHandle || taskbarHandle == IntPtr.Zero ||
            GetWindowThreadProcessId(windowHandle, out int process) != thread || process != Environment.ProcessId ||
            !canAttach())
            return false;

        var target = ParkingTarget.Capture(windowHandle, taskbarHandle);
        if (target.ThreadId == 0)
            return false;

        // Only the owner may mutate the WPF HWND. A shared input queue can ignore a
        // SendMessageTimeout timeout, so do not send even WM_NULL from this thread.
        // GetParent reports a popup's owner, then the actual parent once WS_CHILD is set.
        // GA_PARENT stays stable across the style change. Capture GW_OWNER separately.
        IntPtr originalParent = GetAncestor(windowHandle, GA_PARENT);
        bool Current() => canAttach() && GetAncestor(windowHandle, GA_PARENT) == originalParent &&
            GetWindowThreadProcessId(windowHandle, out int pid) == thread && pid == process &&
            target == ParkingTarget.Capture(windowHandle, taskbarHandle);

        return await WithResponsiveTrayAsync(target, Current,
            valid => CommitDock(windowHandle, taskbarHandle, valid, independent)).ConfigureAwait(false);
    }

    // Probing a foreign parent from the child's own input queue can block both sides.
    // Only the probe runs in the pool. Native mutations stay on the original dispatcher.
    private static async Task<bool> WithResponsiveTrayAsync(ParkingTarget target, Func<bool> current,
        Func<Func<bool>, bool> commit)
    {
        if (target.ThreadId == GetCurrentThreadId())
            return current() && commit(current);

        var dispatcher = Dispatcher.CurrentDispatcher;
        long? reply = await Task.Run<long?>(() => IsTargetWindowResponsive(target.Tray)
            ? Environment.TickCount64 : null).ConfigureAwait(false);
        if (!reply.HasValue || dispatcher.HasShutdownStarted)
            return false;

        bool Fresh() => current() && TaskbarRecoveryPolicy.FreshReply(reply, Environment.TickCount64);
        bool changed = false;
        var operation = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (Fresh())
                changed = commit(Fresh);
        }));
        try
        {
            await operation.Task.ConfigureAwait(false);
            return changed;
        }
        catch (TaskCanceledException) when (operation.Status == DispatcherOperationStatus.Aborted)
        {
            return false;
        }
    }

    private bool CommitDock(IntPtr windowHandle, IntPtr taskbarHandle, Func<bool> stillCurrent, bool independent)
    {
        // The host spans the whole taskbar; never attach an unconfirmed input region.
        // If the initial empty region cannot be installed, leave Explorer untouched and retry later.
        if (!ApplyInputRegion(windowHandle, []))
            return false;

        int style = GetWindowLong(windowHandle, GWL_STYLE);
        int exStyle = GetWindowLong(windowHandle, GWL_EXSTYLE);
        const int guards = WS_EX_NOPARENTNOTIFY | WS_EX_NOACTIVATE;
        if (independent)
        {
            // Win10: retain WPF's own top-level window. Even one shell child on the same
            // dispatcher would join Explorer's input queue for every card on every monitor.
            var binding = ParkingTarget.Capture(windowHandle, taskbarHandle, independent: true);
            if ((style & WS_CHILD) != 0 || !binding.HasLocalOwner || !stillCurrent())
                return false;
            SetWindowLong(windowHandle, GWL_EXSTYLE, exStyle | guards | ToolWindow);
            SetWindowLong(windowHandle, GWL_STYLE, style | WS_POPUP);
            if (stillCurrent() && binding.IsCurrent)
                return true;

            SetWindowLong(windowHandle, GWL_EXSTYLE, exStyle);
            SetWindowLong(windowHandle, GWL_STYLE, style);
            return false;
        }
        SetWindowLong(windowHandle, GWL_EXSTYLE, exStyle | guards);
        SetWindowLong(windowHandle, GWL_STYLE, (style & ~WS_POPUP) | WS_CHILD);
        // Style changes can synchronously re-enter WPF. Never attach on a stale
        // reply or after a failed style write, even if the probe itself succeeded.
        if ((GetWindowLong(windowHandle, GWL_EXSTYLE) & guards) == guards &&
            (GetWindowLong(windowHandle, GWL_STYLE) & (WS_CHILD | WS_POPUP)) == WS_CHILD &&
            stillCurrent())
        {
            SetParent(windowHandle, taskbarHandle);
            // SetParent can return NULL on success when the previous parent was the desktop.
            if (GetParent(windowHandle) == taskbarHandle)
                return true;
        }

        SetWindowLong(windowHandle, GWL_EXSTYLE, exStyle);
        SetWindowLong(windowHandle, GWL_STYLE, style);
        return false;
    }

    /// <inheritdoc />
    public Task<bool> UndockWindowAsync(IntPtr windowHandle, Func<bool> canDetach)
    {
        // A failed or cancelled first dock may still have a WPF owner, not a tray.
        uint thread = GetCurrentThreadId();
        if (windowHandle == IntPtr.Zero || GetWindowThreadProcessId(windowHandle, out int process) != thread ||
            process != Environment.ProcessId || (GetWindowLong(windowHandle, GWL_STYLE) & WS_CHILD) == 0 ||
            !canDetach())
            return Task.FromResult(false);

        var target = ParkingTarget.Capture(windowHandle, GetParent(windowHandle));
        if (target.ThreadId == 0)
            return Task.FromResult(false);

        bool Current() => canDetach() && target.IsCurrent &&
            GetWindowThreadProcessId(windowHandle, out int pid) == thread && pid == process &&
            (GetWindowLong(windowHandle, GWL_STYLE) & WS_CHILD) != 0;

        return WithResponsiveTrayAsync(target, Current, valid => CommitUndock(target, valid));
    }

    private static bool CommitUndock(ParkingTarget target, Func<bool> stillCurrent)
    {
        var windowHandle = target.Child;
        // Hiding can re-enter WPF. Check the attachment and freshness again before SetParent.
        if (!SetWindowPos(windowHandle, 0, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW | SWP_ASYNCWINDOWPOS) ||
            !stillCurrent())
            return false;

        // Move through the local WPF owner when possible to release the shared input queue.
        var local = TryMoveToLocalOwner(windowHandle, target.Tray);
        if (local == IntPtr.Zero && !stillCurrent())
            return false;
        if (SetParent(windowHandle, IntPtr.Zero) == IntPtr.Zero)
            return false;

        var style = GetWindowLong(windowHandle, GWL_STYLE);
        style = (style & ~WS_CHILD) | WS_POPUP;
        SetWindowLong(windowHandle, GWL_STYLE, style);

        var exStyle = GetWindowLong(windowHandle, GWL_EXSTYLE);
        const int dockedExFlags = WS_EX_NOPARENTNOTIFY | WS_EX_NOACTIVATE;
        if ((exStyle & dockedExFlags) != 0)
            SetWindowLong(windowHandle, GWL_EXSTYLE, exStyle & ~dockedExFlags);
        return (GetWindowLong(windowHandle, GWL_STYLE) & (WS_CHILD | WS_POPUP)) == WS_POPUP;
    }

    // 只对发起停用时的窗口关系重试。等待期间，Explorer 可能重建，WPF 也可能更换 owner。
    // A deferred park belongs to one attachment. Explorer or the WPF owner can change while waiting.
    internal readonly record struct ParkingTarget(IntPtr Child, IntPtr Tray, IntPtr Owner, uint ThreadId, int ProcessId, bool Independent = false)
    {
        private delegate void TrayReply(IntPtr window, uint message, nuint key, IntPtr result);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SendMessageCallbackW(IntPtr window, uint message, nuint wParam,
            IntPtr lParam, TrayReply callback, nuint key);

        // Never pass a managed pointer. A cancelled request can still receive a late native reply.
        private static readonly ConcurrentDictionary<nuint, TaskCompletionSource<IntPtr>> Replies = new();
        private static long _sequence;
        private static readonly TrayReply Receive = (window, _, key, _) =>
        {
            if (Replies.TryGetValue(key, out var pending))
                pending.TrySetResult(window);
        };

        // A disabled host may outlast the normal retry window. Send one wake-up from its pumping thread.
        internal async Task<bool> WaitForTrayReplyAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!IsCurrent || ThreadId == GetCurrentThreadId()) return false;

            var pending = new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
            var key = unchecked((nuint)Interlocked.Increment(ref _sequence));
            if (!Replies.TryAdd(key, pending)) return false;
            try
            {
                if (!SendMessageCallbackW(Tray, WM_NULL, 0, IntPtr.Zero, Receive, key)) return false;
                return await pending.Task.WaitAsync(token).ConfigureAwait(false) == Tray;
            }
            finally
            {
                Replies.TryRemove(key, out _);
            }
        }

        internal static ParkingTarget Capture(IntPtr child, IntPtr tray, bool independent = false) =>
            new(child, tray, GetWindow(child, GW_OWNER), GetWindowThreadProcessId(tray, out int process), process, independent);

        internal bool HasLocalOwner
        {
            get
            {
                uint thread = GetWindowThreadProcessId(Child, out int pid);
                return thread != 0 && pid == Environment.ProcessId &&
                    (Owner == 0 || (Owner != Tray && GetWindowThreadProcessId(Owner, out int other) == thread && pid == other));
            }
        }

        internal bool IsCurrent => Child != IntPtr.Zero && Child != Tray && ThreadId != 0 &&
            this == Capture(Child, Tray, Independent) && (Independent
                ? HasLocalOwner && (GetWindowLong(Child, GWL_STYLE) & (WS_POPUP | WS_CHILD)) == WS_POPUP &&
                  (GetWindowLong(Child, GWL_EXSTYLE) & (WS_EX_NOACTIVATE | ToolWindow)) == (WS_EX_NOACTIVATE | ToolWindow)
                : GetParent(Child) == Tray);

        internal Task<long?> GetResponseTickAsync(CancellationToken token)
        {
            var target = this;
            return Task.Run<long?>(() => target.IsCurrent && IsTargetWindowResponsive(target.Tray)
                ? Environment.TickCount64 : null, token);
        }
    }

    internal static IntPtr TryMoveToLocalOwner(IntPtr child, IntPtr parent)
    {
        // ShowInTaskbar=false 的 WPF 宿主可在停靠后保留同线程的隐藏 owner。
        // A WPF host with ShowInTaskbar=false can retain its hidden owner while docked.
        IntPtr owner = GetWindow(child, GW_OWNER);
        uint thread = GetCurrentThreadId();
        if (owner == IntPtr.Zero || owner == child || owner == parent ||
            GetWindowThreadProcessId(child, out int process) != thread || process != Environment.ProcessId ||
            GetWindowThreadProcessId(owner, out int ownerProcess) != thread || ownerProcess != process ||
            (GetWindowLong(child, GWL_STYLE) & WS_CHILD) == 0 || IsWindowVisible(child) ||
            (GetWindowLong(owner, GWL_STYLE) & WS_CHILD) != 0 || IsWindowVisible(owner) ||
            GetParent(child) != parent)
            return IntPtr.Zero;

        SetParent(child, owner);
        return GetParent(child) == owner ? owner : IntPtr.Zero;
    }

    /// <summary>
    /// 将停靠子窗口直接锚定在任务栏客户区原点 (0, 0) 并以 <c>SWP_ASYNCWINDOWPOS</c> 应用尺寸，
    /// 避免在自动隐藏动画期间通过 <c>ScreenToClient</c> 换算过期 <c>GetWindowRect</c> 造成负 Y 上移，
    /// 同时避免跨进程同步等待卡死的 Explorer 线程，并保持“先落地稳定几何，再恢复显示”的顺序。
    /// Anchors the docked child directly at taskbar client origin (0, 0) and applies its size with <c>SWP_ASYNCWINDOWPOS</c>,
    /// preventing negative-Y upward drift caused by racing <c>ScreenToClient</c> against a stale <c>GetWindowRect</c> during auto-hide animations
    /// while avoiding cross-process stalls on a hung Explorer thread and preserving "land stable geometry first, then reveal".
    /// </summary>
    public void SetWindowPosition(IntPtr windowHandle, IntPtr taskbarHandle, RECT taskbarRect, int width, int height)
    {
        SetWindowPositionCore(
            windowHandle,
            taskbarHandle,
            width,
            height,
            TryGetClientRect,
            SetWindowPos);
    }

    private static bool TryGetClientRect(IntPtr hWnd, out RECT rect) => GetClientRect(hWnd, out rect);

    internal delegate bool TryGetClientRectDelegate(IntPtr hWnd, out RECT rect);

    internal delegate bool SetWindowPosDelegate(IntPtr hWnd, int hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    internal static bool SetWindowPositionCore(
        IntPtr windowHandle,
        IntPtr taskbarHandle,
        int width,
        int height,
        TryGetClientRectDelegate getClientRect,
        SetWindowPosDelegate setWindowPos)
    {
        if (windowHandle == IntPtr.Zero || taskbarHandle == IntPtr.Zero)
            return false;

        RECT? parentClientRect = getClientRect(taskbarHandle, out var clientRect) ? clientRect : null;
        var bounds = ResolveChildHostBounds(width, height, parentClientRect);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        return setWindowPos(
            windowHandle,
            0,
            bounds.X,
            bounds.Y,
            bounds.Width,
            bounds.Height,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
    }

    internal static (int X, int Y, int Width, int Height) ResolveChildHostBounds(
        int requestedWidth,
        int requestedHeight,
        RECT? parentClientRect)
    {
        int width = requestedWidth;
        int height = requestedHeight;
        if (parentClientRect is { } client)
        {
            int clientWidth = client.Right - client.Left;
            int clientHeight = client.Bottom - client.Top;
            if (clientWidth > 0 && clientHeight > 0)
            {
                width = clientWidth;
                height = clientHeight;
            }
        }

        if (width <= 0 || height <= 0)
            return (0, 0, 0, 0);

        return (0, 0, width, height);
    }

    /// <summary>
    /// 合并给定物理矩形并转移 GDI 区域所有权给窗口，以限制任务栏子窗口的可交互范围。
    /// 调用 <c>SetWindowRgn</c> 时显式传 <c>bRedraw = false</c> 再异步失效本窗口客户区，避免跨进程同步迫使 <c>Shell_TrayWnd</c> 重绘导致任务栏死锁；
    /// 若 GDI 区域构造失败，绝不以 <see cref="IntPtr.Zero"/> 解除裁剪（否则透明全宽窗口会拦截整条任务栏点击），而是回退到 0×0 空区域。
    /// Combines the physical rectangles and transfers the resulting GDI region to the window to constrain its interactive area.
    /// Passes <c>bRedraw = false</c> to <c>SetWindowRgn</c> followed by non-blocking local invalidation so cross-process parent redraws cannot deadlock <c>Shell_TrayWnd</c>;
    /// never clears clipping with <see cref="IntPtr.Zero"/> on failure (which would make the full-width transparent window block all taskbar clicks),
    /// instead falling back safely to an empty 0x0 region.
    /// </summary>
    public bool ApplyInputRegion(IntPtr windowHandle, IReadOnlyList<RECT> rects)
    {
        using var operation = new UiFreezeWatchdog.Operation("Taskbar.Region");
        return ApplyInputRegionCore(
            windowHandle,
            rects,
            CreateRectRgn,
            CombineRgn,
            SetWindowRgn,
            DeleteObject,
            InvalidateWindowNonBlocking);
    }

    private static void InvalidateWindowNonBlocking(IntPtr windowHandle) =>
        InvalidateRect(windowHandle, IntPtr.Zero, false);

    internal static bool ApplyInputRegionCore(
        IntPtr windowHandle,
        IReadOnlyList<RECT> rects,
        Func<int, int, int, int, IntPtr> createRectRgn,
        Func<IntPtr, IntPtr, IntPtr, int, int> combineRgn,
        Func<IntPtr, IntPtr, bool, bool> setWindowRgn,
        Func<IntPtr, bool> deleteObject,
        Action<IntPtr>? invalidateWindow = null)
    {
        if (windowHandle == IntPtr.Zero)
            return false;

        IntPtr rgn = createRectRgn(0, 0, 0, 0);
        if (rgn == IntPtr.Zero)
            return false;

        foreach (var r in rects)
        {
            // skip empty rects
            if (r.Right <= r.Left || r.Bottom <= r.Top)
                continue;

            IntPtr newRgn = createRectRgn(r.Left, r.Top, r.Right, r.Bottom);
            if (newRgn == IntPtr.Zero)
                goto on_error;

            if (combineRgn(rgn, rgn, newRgn, RGN_OR) == 0)
            {
                deleteObject(newRgn);
                goto on_error;
            }

            deleteObject(newRgn);
        }

        if (!setWindowRgn(windowHandle, rgn, false))
            goto on_error;

        invalidateWindow?.Invoke(windowHandle);
        return true;

    on_error:
        // Regions not transferred to the window must be destroyed manually.
        // Apply an empty 0x0 region instead of IntPtr.Zero so the full-width transparent
        // taskbar host never becomes unclipped and blocks Explorer taskbar clicks on Win10/11.
        deleteObject(rgn);
        IntPtr emptyFallback = createRectRgn(0, 0, 0, 0);
        if (emptyFallback != IntPtr.Zero)
        {
            if (setWindowRgn(windowHandle, emptyFallback, false))
            {
                invalidateWindow?.Invoke(windowHandle);
            }
            else
            {
                deleteObject(emptyFallback);
            }
        }
        return false;
    }
}
