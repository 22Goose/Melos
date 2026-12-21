using System.IO;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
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
    [TestMethod]
    public void Bug635_GameCapsuleSecondaryCardAndNotificationsShareShellExclusion()
    {
        string app = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar");
        string windows = Path.Combine(app, "Views", "Windows");
        string taskbar = File.ReadAllText(Path.Combine(windows, "TaskbarWindow.xaml.cs"));
        string main = File.ReadAllText(Path.Combine(windows, "MainWindow.xaml.cs"));
        string display = File.ReadAllText(Path.Combine(app, "Classes", "Services", "Display", "DisplayMonitorService.cs"));
        var probe = taskbar[taskbar.IndexOf("private void ProbeFullscreenForeground()", StringComparison.Ordinal)..
            taskbar.IndexOf("SyncGameCapsule(suspended", StringComparison.Ordinal)];
        StringAssert.Contains(probe, "!DisplayMonitorService.IsShellSurface(className, processId)");
        foreach (var name in new[] { "IsForegroundFullscreenAppActive", "IsPrimaryMonitorFullscreenActive" })
        {
            int start = main.IndexOf("bool " + name + "()", StringComparison.Ordinal);
            string path = main[start..main.IndexOf("catch", start, StringComparison.Ordinal)];
            StringAssert.Contains(path, "!DisplayMonitorService.IsShellSurface(className, processId)");
        }
        StringAssert.Contains(display, "!IsShellSurface(");
        Assert.IsFalse(DisplayMonitorService.IsShellSurface("Windows.UI.Core.CoreWindow", Environment.ProcessId));
        Assert.IsFalse(DisplayMonitorService.IsShellSurface("UnrealWindow", 0));
        Assert.IsTrue(DisplayMonitorService.IsShellSurface("Progman", 0));
    }

    [TestMethod]
    public void Bug605_HoverRequiresAFreshHostAndTheOriginalDwell()
    {
        var source = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(),
            "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.CardPull.cs"));
        int begin = source.IndexOf("ScheduleCardPhase(CardPhase.Peeking,", StringComparison.Ordinal);
        int ready = source.IndexOf("await CheckPanelHostAsync()", begin, StringComparison.Ordinal);
        int show = source.IndexOf("ShowCardPeek();", ready, StringComparison.Ordinal);
        StringAssert.Contains(source[begin..ready], "++_peekRequest");
        StringAssert.Contains(source[ready..show], "request != _peekRequest || _cardPhase != CardPhase.Peeking");
        StringAssert.Contains(source[ready..show], "!ready || !CanShowCardPeek || !OverTrackText");
        StringAssert.Contains(source[ready..show], "HasOpenPanel?.Invoke() == true");
        StringAssert.Contains(source[show..], "Taskbar.PreviewShow");
    }

    [TestMethod]
    public void CornerNeedsTheLeftEdgeAndEnoughSpaceForTheCapsule()
    {
        foreach (double dpi in new[] { 1d, 1.25, 1.75, 2.0 })
        {
            int start = TaskbarWindow.ResolveEdgePaddingPixels(dpi);
            int width = (int)Math.Ceiling(168 * dpi);
            Assert.IsTrue(TaskbarWindow.FreeCorner(new(start, start + width), dpi, 168));
            Assert.IsFalse(TaskbarWindow.FreeCorner(new(start, start + width - 1), dpi, 168));
            Assert.IsFalse(TaskbarWindow.FreeCorner(new(start + 1, start + width + 200), dpi, 168));
            Assert.IsFalse(TaskbarWindow.FreeCorner(default, dpi, 168));
        }
    }

    [TestMethod]
    public void DetachedCapsuleRightClickNeverInvokesGlobalSettings()
    {
        string windows = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows");
        string shell = File.ReadAllText(Path.Combine(windows, "GameCapsuleWindow.cs"));
        string owner = File.ReadAllText(Path.Combine(windows, "TaskbarWindow.GameCapsule.cs"));
        var rightClick = shell[shell.IndexOf("override void OnMouseRightButtonUp", StringComparison.Ordinal)..
            shell.IndexOf("override void OnLostMouseCapture", StringComparison.Ordinal)];
        StringAssert.Contains(rightClick, "if (!_unlocked || _closed) return;");
        StringAssert.Contains(rightClick, "ShowCapsuleSettings();");
        Assert.IsFalse(rightClick.Contains("OpenSettings", StringComparison.Ordinal));
        Assert.IsFalse(owner.Contains("OpenSettingsCommand", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Bug555_FocusConsumesTheSourceButAnOrdinaryDropStaysOnTheDesktop()
    {
        string windows = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows");
        string shell = File.ReadAllText(Path.Combine(windows, "GameCapsuleWindow.cs"));
        string motion = File.ReadAllText(Path.Combine(windows, "GameCapsuleWindow.Motion.cs"));
        string owner = File.ReadAllText(Path.Combine(windows, "TaskbarWindow.GameCapsule.cs"));
        var done = motion[motion.IndexOf("private void EndFlight()", StringComparison.Ordinal)..
            motion.IndexOf("private void SyncFocus()", StringComparison.Ordinal)];
        StringAssert.Contains(done, "Close();");
        Assert.IsFalse(done.Contains("SyncFocus()", StringComparison.Ordinal));
        StringAssert.Contains(shell, "onFlightCompleted:EndFlight");
        StringAssert.Contains(shell, "if (_inFlight && !FocusFlightTransitionWindow.IsFlightActive) EndFlight();");
        StringAssert.Contains(shell, "DropOnDesktop();");
        var retire = owner[owner.IndexOf("if (ReferenceEquals(_floating, window))", StringComparison.Ordinal)..
            owner.IndexOf("if (ReferenceEquals(_gameCapsule,window))", StringComparison.Ordinal)];
        int clear = retire.IndexOf("_floating = null;", StringComparison.Ordinal);
        int restore = retire.IndexOf("Dispatcher.BeginInvoke(UpdatePosition", StringComparison.Ordinal);
        Assert.IsTrue(clear > 0 && restore > clear);
        StringAssert.Contains(retire[..clear], "bool restore = HiddenByFloatingCapsule;");
        StringAssert.Contains(retire[clear..restore], "if (restore && !HostUnavailable)");
        StringAssert.Contains(owner, "if (HiddenByFloatingCapsule) ApplyMediaBarVisibility();");
        StringAssert.Contains(owner, "_floating != null && SettingsManager.Current.Interaction.HideTaskbarWhenFloating");
        var reuse = shell[shell.IndexOf("if (FocusLyricsWindow.TryActivateExisting", StringComparison.Ordinal)..
            shell.IndexOf("var palette = PanelArtworkPalettePolicy", StringComparison.Ordinal)];
        StringAssert.Contains(reuse, "Close();");
    }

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

    [STATestMethod]
    public void Bug540_EmptyTrayStopsFastSamplingAndTheSlowTickCanRecoverTheSameRectangle()
    {
        var monitor = new Rect(0, 0, 1920, 1080);
        var shown = RectOf(0, 1032, 1920, 1080);
        var state = TaskbarMotionPolicy.Observe(default, RectOf(0, 1078, 1920, 1126), monitor);
        state = TaskbarMotionPolicy.Observe(state, shown, monitor);
        state = TaskbarMotionPolicy.Observe(state, shown, monitor);
        Assert.IsTrue(state.IsMoving && state.IsHidden);
        Assert.AreEqual(1, state.StableSamples);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Start();
        try
        {
            Assert.IsFalse(TaskbarWindow.PrepareTaskbarMotionSample(ref state, default, true, timer));
            Assert.IsFalse(timer.IsEnabled);
            Assert.AreEqual(0, state.StableSamples);
            Assert.IsFalse(TaskbarWindow.PrepareTaskbarMotionSample(ref state, RectOf(0, 100, 100, 100), false, timer));
            Assert.IsFalse(timer.IsEnabled);
            // Only the existing slow tick or a new location event is needed to resume.
            Assert.IsFalse(TaskbarWindow.PrepareTaskbarMotionSample(ref state, shown, false, timer));
            Assert.IsTrue(timer.IsEnabled);
            Assert.IsFalse(TaskbarWindow.PrepareTaskbarMotionSample(ref state, shown, false, timer));
            Assert.AreEqual(0, state.StableSamples);
            for (int i = 0; i < TaskbarMotionPolicy.RequiredStableSamples; i++)
            {
                Assert.IsTrue(state.IsMoving);
                Assert.IsTrue(TaskbarWindow.PrepareTaskbarMotionSample(ref state, shown, true, timer));
                state = TaskbarMotionPolicy.Observe(state, shown, monitor);
            }
            Assert.IsFalse(state.IsMoving || state.IsHidden);
        }
        finally { timer.Stop(); }

        string host = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar",
            "Views", "Windows", "TaskbarWindow.xaml.cs"));
        int start = host.IndexOf("private void PositionTimer_Tick(", StringComparison.Ordinal);
        int suspended = host.IndexOf("if (IsTaskbarPresentationSuspended)", start, StringComparison.Ordinal);
        StringAssert.Contains(host[start..suspended], "ObserveTaskbarMotion();");
        int resume = host.IndexOf("private void ResumeOperationalTimers()", StringComparison.Ordinal);
        int moving = host.IndexOf("if (_taskbarMotionState.IsMoving", resume, StringComparison.Ordinal);
        StringAssert.Contains(host[resume..moving], "_timer.Start();");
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

    [STATestMethod]
    public void Bug532_RepeatOpenChecksTheAttachedTrayAndRetiresDelayedRequests() =>
        CheckBusyParent(undock: false, repeatOpen: true);

    [TestMethod]
    public void Bug532_PanelCloseCannotReenterActivationAndAReopenedCardIgnoresTheOldClose()
    {
        string windows = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows");
        string panel = File.ReadAllText(Path.Combine(windows, "TaskbarFullPanelWindow.xaml.cs"));
        int start = panel.IndexOf("private void Window_Deactivated(", StringComparison.Ordinal);
        int end = panel.IndexOf("private async void Window_PreviewKeyDown", start, StringComparison.Ordinal);
        string close = panel[start..end];
        int dispatch = close.IndexOf("Dispatcher.BeginInvoke(", StringComparison.Ordinal);
        StringAssert.Contains(close[..dispatch], "DeactivatingForClose?.Invoke");
        Assert.IsFalse(close[..dispatch].Contains("RequestClose();", StringComparison.Ordinal));
        StringAssert.Contains(close[dispatch..], "version == _panelExitVersion && IsVisible && !IsActive && !KeepOpen()");
        StringAssert.Contains(close[dispatch..], "RequestClose();");
        string host = File.ReadAllText(Path.Combine(windows, "TaskbarWindow.xaml.cs"));
        int show = host.IndexOf("OpenFullPanelRequested?.Invoke(this, releaseId)", StringComparison.Ordinal);
        StringAssert.Contains(host[..show], "if (await CanDispatchPanelAsync(binding, Current))");
    }

    [TestMethod]
    public void Bug594_ReopeningUsesTheRemainingFadeAndRespectsIntensity()
    {
        var full = TaskbarFullPanelWindow.TaskbarFadeIn(0, 1);
        Assert.AreEqual(TimeSpan.FromMilliseconds(202), full);
        Assert.AreEqual(full / 2, TaskbarFullPanelWindow.TaskbarFadeIn(.75, 1));
        Assert.AreEqual(TimeSpan.Zero, TaskbarFullPanelWindow.TaskbarFadeIn(1, 1));
        Assert.IsTrue(TaskbarFullPanelWindow.TaskbarFadeIn(0, .25) < full);
    }

    [TestMethod]
    public void AvoidanceKeepsTheDesktopPlayerHiddenOnlyInsideItsPhysicalBounds()
    {
        var bounds = new RECT { Left = -1080, Top = -50, Right = -640, Bottom = 6 };
        bool Inside(int x, int y) => DesktopPointerAvoidance.ContainsPointer(bounds, new POINT { X = x, Y = y });
        Assert.IsTrue(Inside(-1080, -50));
        Assert.IsTrue(Inside(-641, 5));
        Assert.IsFalse(Inside(-1081, -50));
        Assert.IsFalse(Inside(-1080, -51));
        Assert.IsFalse(Inside(-640, 5));
        Assert.IsFalse(Inside(-641, 6));
    }

    [TestMethod]
    public void Bug650_TrayActivationRepairsIndependentOrderWithoutTreatingFocusAsLayout()
    {
        foreach (var type in new[] { EVENT_SYSTEM_FOREGROUND, EVENT_OBJECT_FOCUS, EVENT_OBJECT_REORDER, EVENT_OBJECT_SHOW })
        {
            Assert.IsTrue(TaskbarHostMessagePolicy.IsDockOrderEvent(type, true, false));
            Assert.IsFalse(TaskbarHostMessagePolicy.IsDockOrderEvent(type, false, false));
            Assert.AreEqual(type == EVENT_OBJECT_FOCUS, TaskbarHostMessagePolicy.IsDockOrderEvent(type, false, true));
        }
        Assert.IsFalse(TaskbarHostMessagePolicy.IsLayoutEvent(EVENT_OBJECT_FOCUS, OBJID_WINDOW));
        Assert.IsFalse(TaskbarHostMessagePolicy.IsDockOrderEvent(EVENT_OBJECT_HIDE, true, false));
        Assert.IsFalse(TaskbarHostMessagePolicy.IsDockOrderEvent(EVENT_OBJECT_LOCATIONCHANGE, true, false));
        var host = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.xaml.cs"));
        StringAssert.Contains(host, "UnhookWinEvent(_taskbarForegroundHook)");
        int start = host.IndexOf("private void QueueDockOrderRepair(", StringComparison.Ordinal);
        int end = host.IndexOf("private static bool IsTaskbarLayoutChild(", start, StringComparison.Ordinal);
        string repair = host[start..end];
        StringAssert.Contains(repair, "Interlocked.Exchange(ref _dockOrderQueued, 1)");
        StringAssert.Contains(repair, "_independentDock != dock");
        StringAssert.Contains(repair, "TaskbarDockService.AlignIndependent(dock, default, move: false)");
        StringAssert.Contains(repair, "DispatcherPriority.Input");
    }

    [TestMethod]
    public void Bug651_IsolatedDockDoesNotFreezeAudioAfterTheClickFrame()
    {
        var content = MotionPolicy.Resolve(true, false, false);
        var shell = TaskbarFullPanelWindow.TransitionFor(content, true);
        Assert.IsFalse(shell.UseContinuousMotion);
        Assert.IsTrue(TaskbarFullPanelWindow.AllowMelodyLoop(content, true, false, 1, false));
        Assert.IsFalse(TaskbarFullPanelWindow.AllowMelodyLoop(content, false, false, 1, false));
        Assert.IsFalse(TaskbarFullPanelWindow.AllowMelodyLoop(content, true, true, 1, false));
        Assert.IsFalse(TaskbarFullPanelWindow.AllowMelodyLoop(content, true, false, 0, false));
        Assert.IsFalse(TaskbarFullPanelWindow.AllowMelodyLoop(content, true, false, 1, true));
        Assert.IsFalse(TaskbarFullPanelWindow.AllowMelodyLoop(MotionPolicy.Resolve(true, false, true), true, false, 1, false));
        var melody = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows", "TaskbarFullPanelWindow.Melody.cs"));
        Assert.AreEqual(2, melody.Split("var motion = ResolveContentMotion();").Length - 1);
        StringAssert.Contains(melody, "AllowMelodyLoop(motion, stageVisible, _clickForeground.HasValue");
    }

    [TestMethod]
    public void Bug654_BackgroundSurvivesPreferenceChangesDisplaySleepAndIndependentDock()
    {
        var content = MotionPolicy.Resolve(true, false, false);
        foreach (int percent in new[] { 100, 80, 100 })
        {
            var profile = FullPanelPresentationPolicy.ResolveMotion(content,
                new FullPanelPresentationSettings { MotionIntensityPercent = percent });
            Assert.IsTrue(profile.UseContinuousMotion);
            Assert.IsFalse(TaskbarFullPanelWindow.TransitionFor(profile, true).UseContinuousMotion);
        }
        Assert.IsFalse(FullPanelPresentationPolicy.ResolveMotion(content,
            new FullPanelPresentationSettings { MotionIntensityPercent = 0 }).UseContinuousMotion);
        var prefix = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows", "TaskbarFullPanelWindow.");
        var visuals = File.ReadAllText(prefix + "Visuals.cs");
        StringAssert.Contains(visuals, "materialActive = content.UseContinuousMotion");
        StringAssert.Contains(visuals, "PanelGradFlow.SetPlayback(playing && materialActive");
        StringAssert.Contains(visuals, "PanelGradFlow?.SetPlayback(false, PanelMotionStrength)");
        Assert.IsFalse(visuals.Contains("StopPanelGlowFlowForClose("));
        var host = File.ReadAllText(prefix + "xaml.cs");
        StringAssert.Contains(host, "StopPanelGlowFlowForClose();");
        StringAssert.Contains(host.Split("private void OnPanelPerformanceTierChanged")[1].Split("private void")[0],
            "UpdatePlaybackMotion();");
    }

    [TestMethod]
    public void Bug652_GrowAboutTheAnchorOnlyWithFullMotionWithoutMovingTheNativeWindow()
    {
        var full = MotionPolicy.Resolve(true, false, false);
        Assert.AreEqual(.915, TaskbarFullPanelWindow.EntranceScale(full, 1), .0001);
        Assert.AreEqual(.9575, TaskbarFullPanelWindow.EntranceScale(full, .5), .0001);
        Assert.AreEqual(1, TaskbarFullPanelWindow.EntranceScale(full, 0));
        Assert.AreEqual(1, TaskbarFullPanelWindow.EntranceScale(MotionPolicy.Resolve(false, false, false), 1));
        Assert.AreEqual(1, TaskbarFullPanelWindow.EntranceScale(MotionPolicy.Resolve(true, false, true), 1));
        var panel = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows", "TaskbarFullPanelWindow.xaml.cs"));
        int resume = panel.IndexOf("Panel.ResumeMotion", StringComparison.Ordinal);
        int scale = panel.IndexOf("ResumeTaskbarScale();", resume, StringComparison.Ordinal);
        Assert.IsTrue(resume > 0 && scale > resume && scale < panel.IndexOf("UpdatePlaybackMotion();", resume, StringComparison.Ordinal));
        StringAssert.Contains(panel, "PanelRoot.RenderTransformOrigin = _panelPivot;");
        StringAssert.Contains(panel, "PanelScale.ScaleX = EntranceScale(ResolveContentMotion(), PanelMotionStrength);");
    }

    [TestMethod]
    public void Bug553_TaskbarSurfaceKeepsReducedProfileWithoutChangingOtherWindowsOrRefreshBudget()
    {
        var budget = HardwarePerformanceTierPolicy.CurrentBudget;
        var full = MotionPolicy.Resolve(true,false,false);
        var reduced = MotionPolicy.Resolve(true,false,true);
        var instant = MotionPolicy.Resolve(false,false,false);
        Assert.AreEqual(reduced,TaskbarFullPanelWindow.TransitionFor(full, true));
        Assert.AreEqual(reduced,TaskbarFullPanelWindow.TransitionFor(reduced, true));
        Assert.AreEqual(instant,TaskbarFullPanelWindow.TransitionFor(instant, true));
        Assert.AreEqual(full,TaskbarFullPanelWindow.TransitionFor(full, false));
        Assert.AreSame(budget,HardwarePerformanceTierPolicy.CurrentBudget);
    }

    [TestMethod]
    public void Bug553_AFreshParentReplyIsRequiredAfterConstructionAndBeforeActivation()
    {
        string windows = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows");
        string main = File.ReadAllText(Path.Combine(windows,"MainWindow.xaml.cs"));
        string anchor = File.ReadAllText(Path.Combine(windows,"TaskbarFullPanelWindow.Anchor.cs"));
        string panel = File.ReadAllText(Path.Combine(windows,"TaskbarFullPanelWindow.xaml.cs"));
        StringAssert.Contains(main,"await panel.ToggleFromClickAsync(taskbarWindow, targetDeviceId, foreground)");
        int check = anchor.IndexOf("await taskbar.CheckPanelHostAsync()",StringComparison.Ordinal);
        int show = anchor.IndexOf("ToggleNearTaskbar(taskbar, monitorDeviceId);",StringComparison.Ordinal);
        Assert.IsTrue(check >= 0 && show > check);
        StringAssert.Contains(anchor[check..show],"request != _showRequest");
        StringAssert.Contains(anchor[check..show],"GetForegroundWindow() != foreground");
        int activate = panel.IndexOf("private async Task<bool> ActivatePanelAsync(",StringComparison.Ordinal);
        int native = panel.IndexOf("IsActive || Activate()",activate,StringComparison.Ordinal);
        StringAssert.Contains(panel[activate..native],"await taskbar.CheckPanelHostAsync()");
        StringAssert.Contains(panel,"exitVersion != _panelExitVersion");
        foreach (string stage in new[] {"Show","Layout","Position","Entrance","FirstFrame","Activate","Close"})
            StringAssert.Contains(panel, "UiFreezeWatchdog.Operation(\"Panel." + stage + "\")");
    }

    [TestMethod]
    public void Bug553_AResponsiveTrayDoesNotAuthorizeSynchronousFocusTransfer()
    {
        var foreign = new SettingsActivationGuard.Target(101, 97, Environment.ProcessId + 1);
        var active = new SettingsActivationGuard(foreign, default, 101);
        var focused = new SettingsActivationGuard(default, foreign, 101);
        int attempts = 0;
        bool Transfer() { attempts++; return true; }

        Assert.IsFalse(TaskbarFullPanelWindow.TryActivateTaskbarPanel(true, active, Transfer));
        Assert.IsFalse(TaskbarFullPanelWindow.TryActivateTaskbarPanel(true, focused, Transfer));
        Assert.IsFalse(TaskbarFullPanelWindow.TryActivateTaskbarPanel(false, null, Transfer));
        Assert.AreEqual(0, attempts);
        Assert.IsTrue(TaskbarFullPanelWindow.TryActivateTaskbarPanel(true, null, Transfer));
        Assert.AreEqual(1, attempts);
        Assert.IsFalse(TaskbarFullPanelWindow.TryActivateTaskbarPanel(true, null, () => false));
    }

    [TestMethod]
    public void Bug559_CapsuleClicksLeaveFocusWithExplorerUntilTheCardIsPressed()
    {
        string panel = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows", "TaskbarFullPanelWindow.xaml.cs"));
        int start = panel.IndexOf("protected override void OnContentRendered", StringComparison.Ordinal);
        var firstFrame = panel[start..panel.IndexOf("private async Task<bool> ActivatePanelAsync", start, StringComparison.Ordinal)];
        StringAssert.Contains(firstFrame, "_passiveForeground = foreground");
        Assert.IsFalse(firstFrame.Contains("ActivatePanelAsync("));
        Assert.IsFalse(firstFrame.Contains("Activate()"));
        StringAssert.Contains(firstFrame, "Panel.ResumeMotion");
    }

    [TestMethod]
    public void Bug553_PassivePanelDismissalIsArmedUntilRealActivation()
    {
        string windows = Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar", "Views", "Windows");
        string panel = File.ReadAllText(Path.Combine(windows, "TaskbarFullPanelWindow.xaml.cs"));
        int start = panel.IndexOf("private async Task<bool> ActivatePanelAsync(", StringComparison.Ordinal);
        int arm = panel.IndexOf("_passiveForeground = NativeMethods.GetForegroundWindow()", start, StringComparison.Ordinal);
        int focus = panel.IndexOf("TryActivateTaskbarPanel(ready, SettingsActivationGuard.Capture()", start, StringComparison.Ordinal);
        Assert.IsTrue(arm > start && focus > arm);
        StringAssert.Contains(panel, "foreground != _passiveForeground");
        var anchor = File.ReadAllText(Path.Combine(windows, "TaskbarFullPanelWindow.Anchor.cs"));
        StringAssert.Contains(anchor, "taskbar.GetMediaBarScreenPhysicalBounds().ToRect().Contains(screenX, screenY)");
        StringAssert.Contains(anchor, "protected override void OnActivated");
        StringAssert.Contains(File.ReadAllText(Path.Combine(windows, "MainWindow.xaml.cs")),
            "panel.DismissPassivePanelOutside(e.ScreenX, e.ScreenY)");
    }

    [STATestMethod]
    public void Bug553_PreviewIsReleasedImmediatelyButItsHwndClosesAfterInputReturns()
    {
        var old = new Window { ShowActivated=false, ShowInTaskbar=false, Opacity=0, Width=16, Height=16 };
        var replacement = new Window { ShowActivated=false, ShowInTaskbar=false, Opacity=0, Width=16, Height=16 };
        try
        {
            old.Show();
            Window? current = old;
            TaskbarWindow.RetireCardPeek(ref current);
            Assert.IsNull(current);
            Assert.IsTrue(old.IsVisible);
            current = replacement;
            replacement.Show();
            old.Dispatcher.Invoke(() => { },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsFalse(old.IsVisible);
            Assert.IsTrue(replacement.IsVisible);
            Assert.AreSame(current,replacement);
        }
        finally
        {
            if(old.IsVisible) old.Close();
            replacement.Close();
        }
    }

    [TestMethod]
    public void Bug533_FullscreenSkipsDesktopSamplingButNotMissingRegionRecovery()
    {
        var host = File.ReadAllText(Path.Combine(ResolveRepositoryRoot(), "src", "AFMediaBar",
            "Views", "Windows", "TaskbarWindow.xaml.cs"));
        int tick = host.IndexOf("private void PositionTimer_Tick(", StringComparison.Ordinal);
        int skip = host.IndexOf("if (_fullscreenGameFocused", tick, StringComparison.Ordinal);
        int end = host.IndexOf("return;", skip, StringComparison.Ordinal);
        StringAssert.Contains(host[tick..skip], "!MatchesNativePaintRegion(cached)");
        StringAssert.Contains(host[skip..end], "if (!_isDragging && CanPresentCapsule &&");
        StringAssert.Contains(host[skip..end], "_lastAppliedPaintRegion is not { HasRect: true }");
        StringAssert.Contains(host[skip..end], "UpdatePosition();");
        StringAssert.Contains(host[tick..skip], "ApplyMediaBarVisibility(verifyNative: true);");
        Assert.IsFalse(host[tick..end].Contains("_foregroundSamplingSession.RequestRefresh", StringComparison.Ordinal));
    }

    [STATestMethod]
    public void Bug533_RestoreTheNativeChildWithoutRevealingItsParentOrTouchingARetiredHost()
    {
        static HwndSource Hidden(string name) => new(new HwndSourceParameters(name, 740, 42) { WindowStyle = WS_POPUP });
        using var tray = Hidden("Hidden test tray");
        using var child = Hidden("Test capsule");
        var dock = new TaskbarDockService(new DisplayMonitorService());
        Assert.IsTrue(dock.DockAndPump(child.Handle, tray.Handle));
        var target = TaskbarDockService.ParkingTarget.Capture(child.Handle, tray.Handle);
        Assert.IsTrue(TaskbarWindow.IsHiddenDockedChild(child.Handle, tray.Handle));
        Assert.IsTrue(TaskbarWindow.RevealDockedChild(target));
        Assert.IsFalse(TaskbarWindow.IsHiddenDockedChild(child.Handle, tray.Handle));
        Assert.IsFalse(IsWindowVisible(tray.Handle));
        Assert.IsFalse(IsWindowVisible(child.Handle), "A hidden parent must not trigger repeated repair.");
        Assert.IsFalse(TaskbarWindow.RevealDockedChild(target));
        Assert.IsTrue(SetWindowPos(child.Handle, 0, 0, 0, 0, 0,
            SWP_HIDEWINDOW | SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOMOVE | SWP_NOSIZE));
        Assert.IsTrue(TaskbarWindow.IsHiddenDockedChild(child.Handle, tray.Handle));
        Assert.IsTrue(dock.UndockAndPump(child.Handle));
        Assert.IsFalse(TaskbarWindow.RevealDockedChild(target));
        Assert.IsFalse(IsWindowVisible(child.Handle));
    }

    private static void CheckBusyParent(bool undock, bool repeatOpen = false)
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
                // A waiting STA can pump a nested WM_NULL. Keep every attempt blocked
                // until release so the activation guard's retry sees the same busy tray.
                if (message == 0 && Volatile.Read(ref delay) == 1 && !release.IsSet)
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
            if (repeatOpen)
                Assert.IsTrue(TestTrayDocking.Pump(TaskbarWindow.CanDispatchPanelAsync(target, () => true)));
            Volatile.Write(ref delay, 1);
            var style = GetWindowLong(child.Handle, GWL_STYLE);
            var exStyle = GetWindowLong(child.Handle, GWL_EXSTYLE);
            async Task<bool> ProbeVisibilityAsync() =>
                await target.GetResponseTickAsync(CancellationToken.None).ConfigureAwait(false) is not null;
            var probe = repeatOpen ? TaskbarWindow.CanDispatchPanelAsync(target, () => true)
                : undock ? dock.UndockWindowAsync(child.Handle, () => true) : ProbeVisibilityAsync();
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
            if (repeatOpen)
            {
                int checks = 0;
                var stale = TaskbarWindow.CanDispatchPanelAsync(target, () => ++checks == 1);
                Assert.IsFalse(TestTrayDocking.Pump(stale));
                Assert.IsTrue(TestTrayDocking.Pump(TaskbarWindow.CanDispatchPanelAsync(target, () => true)));
                Assert.IsTrue(dock.UndockAndPump(child.Handle));
                Assert.IsFalse(TestTrayDocking.Pump(TaskbarWindow.CanDispatchPanelAsync(target, () => true)));
            }
            else if (undock)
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
