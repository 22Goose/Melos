using System.Windows;
using System.Windows.Interop;
using System.IO;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 验证胶囊在停用、切换屏幕和重新启用时始终保留本地所有者。
/// Ensures the popup retains its local owner through disable, display changes and restart.
/// </summary>
[TestClass, DoNotParallelize]
public sealed class TaskbarOwnerRecoveryTests
{
    private static HwndSource Hidden(string title) =>
        new(new HwndSourceParameters(title, 800, 40) { WindowStyle = WS_POPUP });

    [STATestMethod]
    public void Bug409_DisabledStartupKeepsTheOriginalParentWithoutFirstJoiningTheTray()
    {
        using var tray = Hidden("Synthetic tray");
        using var owner = Hidden("Hidden owner");
        var dock = new TaskbarDockService(new DisplayMonitorService());
        foreach (var parent in new[] { IntPtr.Zero, owner.Handle })
        {
            using var host = new HwndSource(new HwndSourceParameters("Capsule", 90, 32)
            {
                WindowStyle = WS_POPUP,
                ParentWindow = parent
            });
            Assert.IsFalse(dock.DockAndPump(host.Handle, tray.Handle, () => false));
            Assert.AreEqual(parent, GetParent(host.Handle));
            Assert.AreEqual(0, GetWindowLong(host.Handle, GWL_STYLE) & WS_CHILD);

            Assert.IsTrue(dock.DockAndPump(host.Handle, tray.Handle));
            Assert.AreEqual(parent, GetParent(host.Handle));
            Assert.AreEqual(0, GetWindowLong(host.Handle, GWL_STYLE) & WS_CHILD);
        }
    }

    [TestMethod]
    public void Bug670_DisabledHostNeverWaitsForTheTrayToReleaseItsRegion()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "AFMediaBar.slnx")))
            dir = dir.Parent;
        var source = File.ReadAllText(Path.Combine(dir!.FullName, "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.xaml.cs"));
        Assert.IsFalse(source.Contains("ParkDisabledHostAsync("));
        StringAssert.Contains(source, "ApplyCapsulePaintRegion(hwnd, default, 1.0);");
        StringAssert.Contains(source, "_independentDock == binding && binding.IsCurrent");
        foreach (var transition in new[] { "private void SyncCapsuleVisibility(", "internal void SuspendForEnvironmentRecovery(",
                     "if (msg == WM_NCDESTROY)" })
        {
            int start = source.IndexOf(transition, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0);
            int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
            StringAssert.Contains(source[start..end], "_pendingDock = null;", transition);
        }
    }

    [STATestMethod]
    public void DisabledHost_DockRejectsReplacedOwnersAndNewTaskbarThreads()
    {
        using var tray = Hidden("Synthetic tray");
        using var other = Hidden("Secondary tray");
        using var owner = Hidden("Hidden owner");
        using var source = new HwndSource(new HwndSourceParameters("Capsule", 90, 32)
        {
            WindowStyle = WS_POPUP,
            ParentWindow = owner.Handle
        });
        var dock = new TaskbarDockService(new DisplayMonitorService());
        Assert.IsTrue(dock.DockAndPump(source.Handle, tray.Handle));
        var target = TaskbarDockService.DockBinding.Capture(source.Handle, tray.Handle);
        Assert.IsTrue(target.IsCurrent);
        Assert.AreEqual(owner.Handle, target.Owner);
        Assert.IsFalse((target with { Owner = other.Handle }).IsCurrent);
        Assert.IsFalse((target with { ThreadId = target.ThreadId + 1 }).IsCurrent);
        Assert.IsFalse((target with { ProcessId = target.ProcessId + 1 }).IsCurrent);

        Assert.IsTrue(dock.DockAndPump(source.Handle, other.Handle));
        var next = TaskbarDockService.DockBinding.Capture(source.Handle, other.Handle);
        Assert.AreNotEqual(target, next);
        Assert.IsTrue(next.IsCurrent);
        Assert.AreEqual(owner.Handle, GetParent(source.Handle));
    }

    [TestMethod]
    public async Task DisabledHost_AQueuedCheckCanBeCancelledBeforeItsFirstProbe()
    {
        var target = default(TaskbarDockService.DockBinding);
        var token = new CancellationToken(canceled: true);
        var check = target.GetResponseTickAsync(token);
        try { await check; }
        catch (OperationCanceledException) when (check.IsCanceled) { }
        Assert.IsTrue(check.IsCanceled);
    }

    [STATestMethod]
    public void Bug331_WpfWindowNeverLeavesItsLocalOwnerAndCanDockAgain()
    {
        using var tray = Hidden("Synthetic tray");
        using var other = Hidden("Other monitor");
        var dock = new TaskbarDockService(new DisplayMonitorService());
        var window = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            // GW_OWNER also works for a WPF window before it receives WS_POPUP.
            var owner = TaskbarDockService.DockBinding.Capture(handle, tray.Handle).Owner;
            foreach (var target in new[] { tray.Handle, other.Handle, tray.Handle })
            {
                Assert.IsTrue(dock.DockAndPump(handle, target));
                Assert.AreEqual(owner, GetParent(handle));
                Assert.IsTrue(TaskbarDockService.DockBinding.Capture(handle, target).IsCurrent);
                Assert.AreEqual(0, GetWindowLong(handle, GWL_STYLE) & WS_CHILD);
                Assert.AreNotEqual(0, GetWindowLong(handle, GWL_STYLE) & WS_POPUP);
                Assert.IsTrue(dock.ApplyInputRegion(handle, []));
                Assert.AreEqual(1, GetWindowRgnBox(handle, out _));
            }
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void Bug670_RejectsAnAlreadyParentedChildAndIndirectShellOwnership()
    {
        using var tray = Hidden("Synthetic tray");
        using var child = new HwndSource(new HwndSourceParameters("Existing child", 90, 32)
            { WindowStyle = WS_CHILD, ParentWindow = tray.Handle });
        using var intermediary = new HwndSource(new HwndSourceParameters("Shell owned", 90, 32)
            { WindowStyle = WS_POPUP, ParentWindow = tray.Handle });
        using var popup = new HwndSource(new HwndSourceParameters("Indirectly owned", 90, 32)
            { WindowStyle = WS_POPUP, ParentWindow = intermediary.Handle });
        var dock = new TaskbarDockService(new DisplayMonitorService());
        Assert.IsFalse(dock.DockAndPump(child.Handle, tray.Handle));
        Assert.IsFalse(dock.DockAndPump(popup.Handle, tray.Handle));
        Assert.IsFalse(TaskbarDockService.DockBinding.Capture(popup.Handle, tray.Handle).IsCurrent);
        Assert.AreEqual(tray.Handle, GetParent(child.Handle));
        Assert.AreEqual(intermediary.Handle, GetParent(popup.Handle));
    }

    [STATestMethod]
    public void Bug670_MultipleMonitorsStayIndependentWhenOneTrayDisappears()
    {
        using var main = Hidden("First tray");
        using var first = Hidden("First capsule");
        using var second = Hidden("Second capsule");
        using var secondTray = Hidden("Second tray");
        var service = new TaskbarDockService(new DisplayMonitorService());
        Assert.IsTrue(service.DockAndPump(first.Handle, main.Handle));
        Assert.IsTrue(service.DockAndPump(second.Handle, secondTray.Handle));
        var a = TaskbarDockService.DockBinding.Capture(first.Handle, main.Handle);
        var b = TaskbarDockService.DockBinding.Capture(second.Handle, secondTray.Handle);
        Assert.IsTrue(a.IsCurrent && b.IsCurrent);
        secondTray.Dispose();
        Assert.IsFalse(b.IsCurrent);
        Assert.IsTrue(a.IsCurrent);
        Assert.AreEqual(IntPtr.Zero, GetParent(second.Handle));
        Assert.IsTrue(service.DockAndPump(second.Handle, main.Handle));
        Assert.IsFalse(TaskbarDockService.AlignIndependent(b, default, move: false));
        Assert.IsTrue(a.IsCurrent);
    }
}
