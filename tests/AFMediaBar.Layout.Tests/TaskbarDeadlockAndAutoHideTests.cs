using System.IO;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 覆盖 Win11 任务栏跨进程死锁防护（非阻塞 SetWindowRgn、异步面板/会话派发、WM_CANCELMODE/WM_MOUSEACTIVATE、拖动节流）
/// 以及自动隐藏任务栏客户区 (0,0) 锚定与防提前结算不变量。
/// Unit tests for Win11 taskbar cross-process deadlock prevention (non-blocking SetWindowRgn, async panel/session dispatch,
/// WM_CANCELMODE/WM_MOUSEACTIVATE, drag throttling) and auto-hide taskbar client-(0,0) anchoring and anti-premature-settle invariants.
/// </summary>
[TestClass]
public sealed class TaskbarDeadlockAndAutoHideTests
{
    [STATestMethod]
    public void DockingAHiddenNativeTaskbarHostStartsWithAnEmptyInputRegion()
    {
        static HwndSource Hidden(string title) => new(new HwndSourceParameters(title, 800, 40)
        {
            WindowStyle = WS_POPUP
        });
        using var mockShell = Hidden("Isolated Melos shell test parent");
        using var host = Hidden("Isolated Melos full-width capsule child");
        var service = new TaskbarDockService(new DisplayMonitorService());
        var region = CreateRectRgn(0, 0, 0, 0);
        Assert.AreNotEqual(IntPtr.Zero, region);
        try
        {
            Assert.AreEqual(0, GetWindowRgn(host.Handle, region), "An untouched HWND has no clipping.");
            Assert.IsTrue(service.DockAndPump(host.Handle, mockShell.Handle));
            Assert.AreEqual(mockShell.Handle, GetParent(host.Handle));
            Assert.AreEqual(1, GetWindowRgn(host.Handle, region), "An attached host without a laid-out capsule must remain click-through.");
            Assert.IsTrue(service.ApplyInputRegion(host.Handle, [RectOf(10, 0, 75, 39)]));
            Assert.AreEqual(2, GetWindowRgn(host.Handle, region), "A valid capsule can regain its bounded hit region.");
            Assert.IsTrue(PtInRegion(region, 30, 20));
            Assert.IsFalse(PtInRegion(region, 400, 20), "The host must not consume taskbar clicks well outside the capsule.");
        }
        finally
        {
            DeleteObject(region);
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint window, nint region);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PtInRegion(nint region, int x, int y);

    [TestMethod]
    public void ShellDockAndPaintCacheRequireAnAcknowledgedInputRegion()
    {
        var root = ResolveRepositoryRoot();
        var dock = File.ReadAllText(Path.Combine(root, "src", "AFMediaBar", "Classes", "Services", "Taskbar", "TaskbarDockService.cs"));
        var dockStart = dock.IndexOf("private bool CommitDock(", StringComparison.Ordinal);
        Assert.IsTrue(dockStart >= 0);
        var gate = dock.IndexOf("if (!ApplyInputRegion(windowHandle, []))", dockStart, StringComparison.Ordinal);
        var reparent = dock.IndexOf("SetParent(windowHandle, taskbarHandle);", dockStart, StringComparison.Ordinal);
        Assert.IsTrue(gate >= 0 && reparent > gate, "Explorer must never receive an unclipped full-width child.");
        StringAssert.Contains(dock[gate..reparent], "return false;");

        var motion = File.ReadAllText(Path.Combine(root, "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.CapsuleMotion.cs"));
        StringAssert.Matches(motion, new Regex(@"_lastAppliedPaintRegion = _taskBarService\.ApplyInputRegion\(handle, \[\]\)\s+\? emptyKey\s+: null;"));
        StringAssert.Matches(motion, new Regex(@"_lastAppliedPaintRegion = _taskBarService\.ApplyInputRegion\(handle, \[rect\]\)\s+\? regionKey\s+: null;"));
    }

    [TestMethod]
    public void ApplyInputRegionCore_AlwaysUsesNonBlockingRedrawFalseAndInvalidatesAsynchronously()
    {
        var redrawFlags = new List<bool>();
        var invalidatedHandles = new List<IntPtr>();
        int nextHandle = 100;

        bool ok = TaskbarDockService.ApplyInputRegionCore(
            windowHandle: new IntPtr(51),
            rects: [new RECT { Left = 20, Top = 2, Right = 340, Bottom = 46 }],
            createRectRgn: (_, _, _, _) => new IntPtr(++nextHandle),
            combineRgn: (_, _, _, _) => 2,
            setWindowRgn: (_, _, bRedraw) =>
            {
                redrawFlags.Add(bRedraw);
                return true;
            },
            deleteObject: _ => true,
            invalidateWindow: h => invalidatedHandles.Add(h));

        Assert.IsTrue(ok);
        CollectionAssert.AreEqual(new[] { false }, redrawFlags,
            "SetWindowRgn on a WS_CHILD of Shell_TrayWnd must pass bRedraw=false to avoid synchronous Explorer parent repaints.");
        CollectionAssert.AreEqual(new[] { new IntPtr(51) }, invalidatedHandles,
            "A non-blocking local InvalidateRect should follow a successful SetWindowRgn.");
    }

    [TestMethod]
    public void ApplyInputRegionCore_ErrorFallbackAlsoUsesNonBlockingRedrawFalse()
    {
        var redrawFlags = new List<bool>();
        var invalidatedHandles = new List<IntPtr>();
        var appliedRegions = new List<IntPtr>();
        int nextHandle = 300;

        bool ok = TaskbarDockService.ApplyInputRegionCore(
            windowHandle: new IntPtr(88),
            rects: [new RECT { Left = 0, Top = 0, Right = 200, Bottom = 48 }],
            createRectRgn: (_, _, _, _) => new IntPtr(++nextHandle),
            combineRgn: (_, _, _, _) => 0,
            setWindowRgn: (_, hRgn, bRedraw) =>
            {
                appliedRegions.Add(hRgn);
                redrawFlags.Add(bRedraw);
                return true;
            },
            deleteObject: _ => true,
            invalidateWindow: h => invalidatedHandles.Add(h));

        Assert.IsFalse(ok);
        Assert.AreEqual(1, appliedRegions.Count);
        Assert.AreNotEqual(IntPtr.Zero, appliedRegions[0]);
        CollectionAssert.AreEqual(new[] { false }, redrawFlags);
        CollectionAssert.AreEqual(new[] { new IntPtr(88) }, invalidatedHandles);
    }

    [TestMethod]
    public void SetWindowPositionCore_AlwaysAnchorsAtClientOriginWithoutAutoHideUpwardShift()
    {
        var calls = new List<(IntPtr Window, int X, int Y, int Width, int Height, uint Flags)>();

        bool Capture(IntPtr hwnd, int insertAfter, int x, int y, int cx, int cy, uint flags)
        {
            calls.Add((hwnd, x, y, cx, cy, flags));
            return true;
        }

        // Standard Win11 bottom taskbar sliding up during auto-hide: parent client rect is always (0, 0, 1920, 48).
        bool bottomOk = TaskbarDockService.SetWindowPositionCore(
            windowHandle: new IntPtr(10),
            taskbarHandle: new IntPtr(20),
            width: 1920,
            height: 48,
            getClientRect: (IntPtr _, out RECT client) =>
            {
                client = new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 48 };
                return true;
            },
            setWindowPos: Capture);

        // Win10 / custom taskbar with 1px non-client top border: client height 47 vs window height 48, still anchored at (0, 0).
        bool insetOk = TaskbarDockService.SetWindowPositionCore(
            windowHandle: new IntPtr(10),
            taskbarHandle: new IntPtr(21),
            width: 1920,
            height: 48,
            getClientRect: (IntPtr _, out RECT client) =>
            {
                client = new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 47 };
                return true;
            },
            setWindowPos: Capture);

        // Fallback when GetClientRect fails: uses requested dimensions and still anchors at (0, 0) rather than negative Y.
        bool fallbackOk = TaskbarDockService.SetWindowPositionCore(
            windowHandle: new IntPtr(10),
            taskbarHandle: new IntPtr(22),
            width: 62,
            height: 1080,
            getClientRect: (IntPtr _, out RECT client) =>
            {
                client = default;
                return false;
            },
            setWindowPos: Capture);

        Assert.IsTrue(bottomOk);
        Assert.IsTrue(insetOk);
        Assert.IsTrue(fallbackOk);
        Assert.AreEqual(3, calls.Count);

        const uint expectedFlags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS;
        Assert.AreEqual((new IntPtr(10), 0, 0, 1920, 48, expectedFlags), calls[0]);
        Assert.AreEqual((new IntPtr(10), 0, 0, 1920, 47, expectedFlags), calls[1]);
        Assert.AreEqual((new IntPtr(10), 0, 0, 62, 1080, expectedFlags), calls[2]);
    }

    [TestMethod]
    public void SetWindowPositionCore_RejectsInvalidHandlesOrEmptyDimensions()
    {
        int invokeCount = 0;
        bool NoopSetWindowPos(IntPtr hwnd, int insertAfter, int x, int y, int cx, int cy, uint flags)
        {
            invokeCount++;
            return true;
        }

        Assert.IsFalse(TaskbarDockService.SetWindowPositionCore(
            IntPtr.Zero, new IntPtr(1), 1920, 48,
            (IntPtr _, out RECT r) => { r = default; return false; },
            NoopSetWindowPos));

        Assert.IsFalse(TaskbarDockService.SetWindowPositionCore(
            new IntPtr(1), IntPtr.Zero, 1920, 48,
            (IntPtr _, out RECT r) => { r = default; return false; },
            NoopSetWindowPos));

        Assert.IsFalse(TaskbarDockService.SetWindowPositionCore(
            new IntPtr(1), new IntPtr(2), 0, 48,
            (IntPtr _, out RECT r) => { r = default; return false; },
            NoopSetWindowPos));

        Assert.AreEqual(0, invokeCount);
    }

    [TestMethod]
    public void IsChildRectAlignedWithTaskbar_DetectsUpwardShiftAndAllowsSmallNonClientInset()
    {
        var taskbar = RectOf(0, 1032, 1920, 1080);

        Assert.IsTrue(TaskbarWindow.IsChildRectAlignedWithTaskbar(RectOf(0, 1032, 1920, 1080), taskbar));
        Assert.IsTrue(TaskbarWindow.IsChildRectAlignedWithTaskbar(RectOf(0, 1033, 1920, 1080), taskbar),
            "A 1px positive non-client top border inset must count as aligned.");

        Assert.IsFalse(TaskbarWindow.IsChildRectAlignedWithTaskbar(RectOf(0, 1020, 1920, 1068), taskbar),
            "Any upward shift (negative Y relative to taskbar) must trigger immediate re-anchoring.");
        Assert.IsFalse(TaskbarWindow.IsChildRectAlignedWithTaskbar(RectOf(0, 1044, 1920, 1092), taskbar),
            "A significant downward drift must trigger re-anchoring.");
        Assert.IsFalse(TaskbarWindow.IsChildRectAlignedWithTaskbar(RectOf(0, 1032, 1280, 1080), taskbar),
            "A width mismatch must trigger re-anchoring.");
    }

    [TestMethod]
    public void TaskbarMotionPolicy_BurstyWinEventCallbacksCannotSettleMidAutoHideSlide()
    {
        var monitor = new Rect(0, 0, 1920, 1080);
        var hidden = RectOf(0, 1078, 1920, 1126);
        var midSlide = RectOf(0, 1054, 1920, 1102);
        var revealed = RectOf(0, 1032, 1920, 1080);

        // Baseline: settled auto-hidden taskbar.
        var state = TaskbarMotionPolicy.Observe(default, hidden, monitor, LayoutOrientation.Horizontal);
        Assert.IsFalse(state.IsMoving);
        Assert.IsTrue(state.IsHidden);

        // First motion event: enters moving state.
        Assert.IsTrue(TaskbarMotionPolicy.ShouldAdvanceObservation(state, midSlide, fromSettleTimer: false));
        state = TaskbarMotionPolicy.Observe(state, midSlide, monitor, LayoutOrientation.Horizontal);
        Assert.IsTrue(state.IsMoving);

        // Duplicate WinEvent bursts reporting the same mid-slide rect within milliseconds MUST NOT advance stability.
        Assert.IsFalse(TaskbarMotionPolicy.ShouldAdvanceObservation(state, midSlide, fromSettleTimer: false));
        Assert.IsFalse(TaskbarMotionPolicy.ShouldAdvanceObservation(state, midSlide, fromSettleTimer: false));
        Assert.IsTrue(state.IsMoving);

        // Final rect arrives via WinEvent: allowed to update LastRect and reset stability count.
        Assert.IsTrue(TaskbarMotionPolicy.ShouldAdvanceObservation(state, revealed, fromSettleTimer: false));
        state = TaskbarMotionPolicy.Observe(state, revealed, monitor, LayoutOrientation.Horizontal);
        Assert.IsTrue(state.IsMoving);
        Assert.AreEqual(0, state.StableSamples);

        // Only timed settle samples advance stability to completion.
        for (int i = 0; i < TaskbarMotionPolicy.RequiredStableSamples - 1; i++)
        {
            Assert.IsTrue(TaskbarMotionPolicy.ShouldAdvanceObservation(state, revealed, fromSettleTimer: true));
            state = TaskbarMotionPolicy.Observe(state, revealed, monitor, LayoutOrientation.Horizontal);
            Assert.IsTrue(state.IsMoving);
        }

        Assert.IsTrue(TaskbarMotionPolicy.ShouldAdvanceObservation(state, revealed, fromSettleTimer: true));
        state = TaskbarMotionPolicy.Observe(state, revealed, monitor, LayoutOrientation.Horizontal);
        Assert.IsFalse(state.IsMoving);
        Assert.IsFalse(state.IsHidden);
    }

    [TestMethod]
    public void Bug003_VisibilityWriteFollowsAnEarlyReturnForAnUnresponsiveParent()
    {
        var source = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar",
            "Views", "Windows", "TaskbarWindow.xaml.cs"));
        int start = source.IndexOf("private void ApplyMediaBarVisibility(", StringComparison.Ordinal);
        Assert.IsTrue(start >= 0);
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.IsTrue(end > start);
        var body = Regex.Replace(source[start..end], @"//[^\n]*", "");
        int write = body.IndexOf("Visibility = target;", StringComparison.Ordinal);
        Assert.IsTrue(write > 0);
        StringAssert.Contains(body[..write], "parent != IntPtr.Zero && verified is null");
        StringAssert.Matches(body[..write], new Regex(
            @"if\s*\(parent != IntPtr.Zero && verified is null\)\s*\{[^}]*ProbeVisibilityAsync\([^}]*\}\s*return;\s*\}"));
        StringAssert.Contains(body[..write], "binding.Child != hwnd || binding.Tray != parent || !binding.IsCurrent");
        Assert.IsFalse(source.Contains("SendMessageTimeout", StringComparison.Ordinal));
        StringAssert.Contains(source, "await binding.GetResponseTickAsync(");
        StringAssert.Contains(source, "TaskbarRecoveryPolicy.FreshReply(response, Environment.TickCount64)");
        StringAssert.Contains(source, "ApplyMediaBarVisibility(parking: true, verified: target)");
    }

    [TestMethod]
    public void Bug479_ExpiredOrMissingTrayRepliesAreNeverApplied()
    {
        Assert.IsFalse(TaskbarRecoveryPolicy.FreshReply(null, 200));
        Assert.IsFalse(TaskbarRecoveryPolicy.FreshReply(201, 200));
        Assert.IsTrue(TaskbarRecoveryPolicy.FreshReply(80, 200));
        Assert.IsFalse(TaskbarRecoveryPolicy.FreshReply(79, 200));
    }

    [STATestMethod]
    public void Bug479_AttachedHostCanProcessWorkWhileTheTrayIsUnresponsive() =>
        CheckBusyParent(undock: false);

    [STATestMethod]
    public void Bug494_UndockYieldsToInputAndIgnoresTimeoutOrRetiredHost() =>
        CheckBusyParent(undock: true);

    private static void CheckBusyParent(bool undock)
    {
        using var ready = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var finished = new ManualResetEventSlim();
        nint parent = 0;
        System.Windows.Threading.Dispatcher? remote = null;
        int delay = 0;
        var worker = new Thread(() =>
        {
            using var tray = new HwndSource(new HwndSourceParameters("Delayed test tray", 800, 40) { WindowStyle = WS_POPUP });
            parent = tray.Handle;
            remote = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            tray.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
            {
                if (message == 0 && Interlocked.Exchange(ref delay, 0) == 1)
                {
                    entered.Set();
                    release.Wait(TimeSpan.FromSeconds(3));
                    finished.Set();
                }
                return 0;
            });
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(5)));
        using var child = new HwndSource(new HwndSourceParameters("Test capsule", 120, 32) { WindowStyle = WS_POPUP });
        var dock = new TaskbarDockService(new DisplayMonitorService());
        try
        {
            Assert.IsTrue(dock.DockAndPump(child.Handle, parent));
            var target = TaskbarDockService.ParkingTarget.Capture(child.Handle, parent);
            Volatile.Write(ref delay, 1);
            var style = GetWindowLong(child.Handle, GWL_STYLE);
            var exStyle = GetWindowLong(child.Handle, GWL_EXSTYLE);
            async Task<bool> ProbeVisibilityAsync() =>
                await target.GetResponseTickAsync(CancellationToken.None).ConfigureAwait(false) is not null;
            var probe = undock ? dock.UndockWindowAsync(child.Handle, () => true) : ProbeVisibilityAsync();
            Assert.IsFalse(probe.IsCompleted, "A delayed parent must not be probed from the owner thread.");
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(3)));
            // Work posted to the actual owner's WPF dispatcher still runs before the tray resumes.
            var frame = new System.Windows.Threading.DispatcherFrame();
            bool processed = false;
            child.Dispatcher.BeginInvoke(() =>
            {
                processed = !finished.IsSet;
                frame.Continue = false;
            });
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Assert.IsTrue(processed);
            Assert.IsFalse(TestTrayDocking.Pump(probe));
            Assert.IsTrue(target.IsCurrent);
            Assert.AreEqual(style, GetWindowLong(child.Handle, GWL_STYLE));
            Assert.AreEqual(exStyle, GetWindowLong(child.Handle, GWL_EXSTYLE));
            release.Set();
            Assert.IsTrue(finished.Wait(TimeSpan.FromSeconds(2)));
            Assert.IsTrue(target.IsCurrent);
            if (undock)
            {
                bool current = true;
                var pending = dock.UndockWindowAsync(child.Handle, () => current);
                current = false;
                Assert.IsFalse(TestTrayDocking.Pump(pending));
                Assert.IsTrue(target.IsCurrent);
                Assert.AreEqual(style, GetWindowLong(child.Handle, GWL_STYLE));
                Assert.IsTrue(dock.UndockAndPump(child.Handle));
                Assert.AreEqual(IntPtr.Zero, GetParent(child.Handle));
                Assert.AreEqual(0, GetWindowLong(child.Handle, GWL_STYLE) & WS_CHILD);
            }
            else
            {
                Assert.IsTrue(TestTrayDocking.Pump(ProbeVisibilityAsync()));
            }
        }
        finally
        {
            release.Set();
            dock.UndockAndPump(child.Handle);
            remote?.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Normal);
            Assert.IsTrue(worker.Join(3000));
        }
    }

    [TestMethod]
    public void TaskbarHostMessagePolicy_HandlesWmCancelModeAndWmMouseActivate()
    {
        Assert.IsTrue(TaskbarHostMessagePolicy.ShouldCancelDrag(TaskbarHostMessagePolicy.WmCancelMode));
        Assert.IsFalse(TaskbarHostMessagePolicy.ShouldCancelDrag(NativeMethods.WM_LBUTTONUP));

        Assert.IsTrue(TaskbarHostMessagePolicy.ShouldPreventMouseActivation(TaskbarHostMessagePolicy.WmMouseActivate));
        Assert.AreEqual(3, TaskbarHostMessagePolicy.MaNoActivate);
        Assert.IsFalse(TaskbarHostMessagePolicy.ShouldPreventMouseActivation(NativeMethods.WM_LBUTTONDOWN));
    }

    [TestMethod]
    public void DragFrameThrottle_SkipsRedundantHighRateMovesAndFlushesOnIntervalOrLargeJump()
    {
        const long minInterval = 140_000; // 14 ms in 100ns ticks
        const int immediateJump = 48;

        // First move always applies.
        Assert.IsTrue(TaskbarWindow.ShouldApplyDragFrame(0, 1_000_000, minInterval, 500, 505, immediateJump));

        // Identical primary cursor coordinate is always skipped.
        Assert.IsFalse(TaskbarWindow.ShouldApplyDragFrame(1_000_000, 1_500_000, minInterval, 505, 505, immediateJump));

        // Small move within 14ms budget is throttled.
        Assert.IsFalse(TaskbarWindow.ShouldApplyDragFrame(1_000_000, 1_050_000, minInterval, 505, 512, immediateJump));

        // Small move after 14ms budget applies.
        Assert.IsTrue(TaskbarWindow.ShouldApplyDragFrame(1_000_000, 1_140_000, minInterval, 505, 512, immediateJump));

        // Large rapid flick (>= 48px) applies immediately even within 14ms.
        Assert.IsTrue(TaskbarWindow.ShouldApplyDragFrame(1_000_000, 1_020_000, minInterval, 505, 560, immediateJump));
    }

    [TestMethod]
    public void DisabledCapsule_CannotMoveAnOpenPanelOrHonorAnEarlierClick()
    {
        string windows = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows");
        string host = File.ReadAllText(Path.Combine(windows, "TaskbarWindow.xaml.cs"));
        string refresh = File.ReadAllText(Path.Combine(windows, "TaskbarFullPanelWindow.Anchor.cs"));
        string main = File.ReadAllText(Path.Combine(windows, "MainWindow.xaml.cs"));

        StringAssert.Contains(host, "CanAnchorPanel => !_capsuleDisabled && !HostUnavailable && SettingsManager.Current.TaskbarBarEnabled");
        int start = host.IndexOf("private void ScheduleOpenFullPanelRequested(", StringComparison.Ordinal);
        int invoke = host.IndexOf("OpenFullPanelRequested?.Invoke", start, StringComparison.Ordinal);
        StringAssert.Contains(host[start..invoke], "if (!CanAnchorPanel)");
        StringAssert.Contains(refresh, "_anchorTaskbar is not { CanAnchorPanel: true }");
        Assert.IsFalse(main.Contains("_taskbarWindows.FirstOrDefault(window => window.IsVisible", StringComparison.Ordinal),
            "Settings, onboarding and connection panels must ignore a disabled host even before WPF Hide succeeds.");
    }

    [TestMethod]
    public void TaskbarAndIslandHosts_NeverUseBlockingDispatcherInvokeOrSyncPanelShowOnMouseUp()
    {
        string repoRoot = ResolveRepositoryRoot();
        string taskbarSource = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.xaml.cs"));
        string islandSource = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "DynamicIslandWindow.xaml.cs"));
        string fullPanelSource = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "TaskbarFullPanelWindow.xaml.cs"));
        string dockServiceSource = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Classes", "Services", "Taskbar", "TaskbarDockService.cs"));

        // Zero blocking Dispatcher.Invoke calls in TaskbarWindow or DynamicIslandWindow.
        Assert.IsFalse(Regex.IsMatch(taskbarSource, @"\bDispatcher\.Invoke\s*\("),
            "TaskbarWindow must not use synchronous Dispatcher.Invoke (deadlock hazard with Explorer-attached input queue).");
        Assert.IsFalse(Regex.IsMatch(islandSource, @"\bDispatcher\.Invoke\s*\("),
            "DynamicIslandWindow must not use synchronous Dispatcher.Invoke.");

        // OpenFullPanelRequested must be scheduled asynchronously off the mouse-up callback.
        Assert.IsTrue(taskbarSource.Contains("ScheduleOpenFullPanelRequested(_mediaBarLeftReleaseId);", StringComparison.Ordinal),
            "MediaControl_OpenFullPanelRequested must defer panel opening asynchronously.");
        Assert.IsTrue(taskbarSource.Contains("OpenFullPanelRequested?.Invoke(this, releaseId);", StringComparison.Ordinal),
            "Deferred OpenFullPanelRequested dispatch must preserve the captured releaseId.");

        // TaskbarFullPanelWindow.ToggleNearPhysical must defer diagnostics & favorite refresh off the synchronous Show/Activate frame.
        int toggleStart = fullPanelSource.IndexOf("private void ToggleNearPhysical(", StringComparison.Ordinal);
        int toggleEnd = fullPanelSource.IndexOf("private void ScheduleDeferredOpenRefresh()", StringComparison.Ordinal);
        Assert.IsTrue(toggleStart >= 0 && toggleEnd > toggleStart, "Expected ToggleNearPhysical followed by ScheduleDeferredOpenRefresh.");
        string toggleBody = fullPanelSource[toggleStart..toggleEnd];
        Assert.IsFalse(toggleBody.Contains("RefreshConnectionPanelUi(", StringComparison.Ordinal),
            "ToggleNearPhysical must not run synchronous RefreshConnectionPanelUi on the Show/Activate frame.");
        Assert.IsFalse(toggleBody.Contains("RefreshClientFavorite(", StringComparison.Ordinal),
            "ToggleNearPhysical must not run synchronous RefreshClientFavorite on the Show/Activate frame.");
        Assert.IsTrue(toggleBody.Contains("ScheduleDeferredOpenRefresh();", StringComparison.Ordinal),
            "ToggleNearPhysical must schedule deferred diagnostics and favorite refresh.");

        // TaskbarDockService.SetWindowPosition must not use ScreenToClient (prevents auto-hide race upward shift).
        int setPosStart = dockServiceSource.IndexOf("public void SetWindowPosition(", StringComparison.Ordinal);
        int applyRegionStart = dockServiceSource.IndexOf("public bool ApplyInputRegion(", StringComparison.Ordinal);
        Assert.IsTrue(setPosStart >= 0 && applyRegionStart > setPosStart);
        string setPosSection = dockServiceSource[setPosStart..applyRegionStart];
        Assert.IsFalse(setPosSection.Contains("ScreenToClient(", StringComparison.Ordinal),
            "SetWindowPosition must anchor directly at parent client (0, 0) instead of calling ScreenToClient on a potentially stale taskbarRect.");

        // TaskbarDockService.ApplyInputRegionCore must never pass bRedraw=true.
        string applyRegionSection = dockServiceSource[applyRegionStart..];
        Assert.IsFalse(Regex.IsMatch(applyRegionSection, @"setWindowRgn\s*\([^;]+,\s*true\s*\)"),
            "ApplyInputRegionCore must never pass bRedraw=true to SetWindowRgn.");
    }

    [TestMethod]
    public void Bug118And119_DelayedShellAttachObservesTheCurrentTrayBeforePositioning()
    {
        var source = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.xaml.cs"));
        var start = source.IndexOf("private void CalculateAndSetPosition(", StringComparison.Ordinal);
        var observe = source.IndexOf("ObserveTaskbarMotion(taskbarRect,", start, StringComparison.Ordinal);
        var confirm = source.IndexOf("ConfirmNativeTaskbarPlacement(", start, StringComparison.Ordinal);
        Assert.IsTrue(observe > start && confirm > observe);
        StringAssert.Contains(source[observe..confirm], "IsTaskbarPresentationSuspended");

        start = source.IndexOf("private void ObserveTaskbarMotion(", StringComparison.Ordinal);
        var end = source.IndexOf("private void ApplyTaskbarPresentationState(", start, StringComparison.Ordinal);
        var motion = source[start..end];
        Assert.IsFalse(motion.Contains("_appliedOrientation", StringComparison.Ordinal));
        StringAssert.Contains(motion, "GetTaskbarMonitorBounds(");
        StringAssert.Contains(motion, "Dispatcher.BeginInvoke(_hostActions.RequestTaskbarHostReload,");
    }

    private static RECT RectOf(int left, int top, int right, int bottom) => new()
    {
        Left = left,
        Top = top,
        Right = right,
        Bottom = bottom
    };

    private static string ResolveRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "AFMediaBar.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing src/AFMediaBar.slnx.");
    }
}
