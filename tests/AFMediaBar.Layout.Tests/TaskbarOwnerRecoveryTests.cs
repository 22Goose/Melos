using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 验证停用时仅借用同线程隐藏窗口，并能恢复任务栏停靠。
/// Verifies a hidden same-thread owner can host the disabled capsule and release it for docking again.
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
            var disabled = TaskbarWindow.InitialDock(dock, host.Handle, tray.Handle, enabled: false);
            Assert.IsFalse(disabled.Attached);
            Assert.AreEqual<IntPtr?>(parent, disabled.LocalParent);
            Assert.AreEqual(parent, GetParent(host.Handle));
            Assert.AreEqual(0, GetWindowLong(host.Handle, GWL_STYLE) & WS_CHILD);

            var enabled = TaskbarWindow.InitialDock(dock, host.Handle, tray.Handle, enabled: true);
            Assert.IsTrue(enabled.Attached);
            Assert.IsNull(enabled.LocalParent);
            Assert.AreEqual(tray.Handle, GetParent(host.Handle));
            dock.UndockWindow(host.Handle);
        }
    }

    [TestMethod]
    public void DisabledHost_CancelsPendingParkingWhenTheHostIsRetiredOrEnabled()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "AFMediaBar.slnx")))
            dir = dir.Parent;
        var source = File.ReadAllText(Path.Combine(dir!.FullName, "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.xaml.cs"));
        StringAssert.Contains(source, "ParkDisabledHostAsync(", "The disabled host must retry a busy tray.");
        foreach (var transition in new[] { "private void SyncCapsuleVisibility(", "internal void SuspendForEnvironmentRecovery(",
                     "internal void DetachFromTaskbar(", "if (msg == WM_NCDESTROY)" })
        {
            int start = source.IndexOf(transition, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0);
            int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
            StringAssert.Contains(source[start..end], "_pendingParking?.Cancel()", transition);
        }
    }

    [STATestMethod]
    public void DisabledHost_AnOldParkingRequestRejectsReplacedOwnersAndNewTaskbars()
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
        Assert.IsTrue(dock.DockWindow(source.Handle, tray.Handle));
        var target = TaskbarDockService.ParkingTarget.Capture(source.Handle, tray.Handle);
        Assert.IsTrue(target.IsCurrent);
        Assert.AreEqual(owner.Handle, target.Owner);
        Assert.IsFalse((target with { Owner = other.Handle }).IsCurrent);
        Assert.IsFalse((target with { ThreadId = target.ThreadId + 1 }).IsCurrent);
        Assert.IsFalse((target with { ProcessId = target.ProcessId + 1 }).IsCurrent);

        Assert.IsTrue(dock.DockWindow(source.Handle, other.Handle));
        Assert.IsFalse(target.IsCurrent);
        Assert.AreEqual(other.Handle, GetParent(source.Handle));
        dock.UndockWindow(source.Handle);
    }

    [TestMethod]
    public async Task DisabledHost_AQueuedCheckCanBeCancelledBeforeItsFirstProbe()
    {
        var target = default(TaskbarDockService.ParkingTarget);
        var token = new CancellationToken(canceled: true);
        var check = target.GetResponseTickAsync(token);
        try { await check; }
        catch (OperationCanceledException) when (check.IsCanceled) { }
        Assert.IsTrue(check.IsCanceled);
    }

    [STATestMethod]
    public void Bug331_UndockReleasesTheTrayThroughTheHiddenOwnerBeforeRestoringPopupStyle()
    {
        using var tray = Hidden("Synthetic tray");
        using var owner = Hidden("Hidden owner");
        using var source = new HwndSource(new HwndSourceParameters("Capsule", 90, 32)
        {
            WindowStyle = WS_POPUP,
            ParentWindow = owner.Handle
        });
        var dock = new TaskbarDockService(new DisplayMonitorService());
        Assert.AreEqual(owner.Handle, GetParent(source.Handle));
        Assert.IsTrue(dock.DockWindow(source.Handle, tray.Handle));

        bool movedLocally = false;
        source.AddHook((IntPtr handle, int message, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (GetParent(handle) == owner.Handle && (GetWindowLong(handle, GWL_STYLE) & WS_CHILD) != 0)
                movedLocally = true;
            return IntPtr.Zero;
        });
        dock.UndockWindow(source.Handle);

        Assert.IsTrue(movedLocally, "The final popup has the same GetParent value even if the local step was skipped.");
        Assert.AreEqual(0, GetWindowLong(source.Handle, GWL_STYLE) & WS_CHILD);
        Assert.AreNotEqual(0, GetWindowLong(source.Handle, GWL_STYLE) & WS_POPUP);
        Assert.AreEqual(owner.Handle, GetParent(source.Handle));
    }

    [STATestMethod]
    public void Bug331_HiddenWpfWindowParksOnlyFromItsExpectedTrayAndCanDockAgain()
    {
        using var tray = Hidden("Synthetic tray");
        var dock = new TaskbarDockService(new DisplayMonitorService());
        var window = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            Assert.IsTrue(dock.DockWindow(handle, tray.Handle));
            Assert.AreEqual(IntPtr.Zero, TaskbarDockService.TryMoveToLocalOwner(handle, IntPtr.Zero));
            Assert.AreEqual(tray.Handle, GetParent(handle));

            var local = TaskbarDockService.TryMoveToLocalOwner(handle, tray.Handle);
            Assert.AreNotEqual(IntPtr.Zero, local);
            Assert.AreNotEqual(tray.Handle, local);
            Assert.AreEqual(GetCurrentThreadId(), GetWindowThreadProcessId(local, out int ownerProcess));
            Assert.AreEqual(Environment.ProcessId, ownerProcess);
            Assert.IsFalse(IsWindowVisible(local));
            Assert.AreEqual(local, GetParent(handle));
            Assert.AreNotEqual(0, GetWindowLong(handle, GWL_STYLE) & WS_CHILD);
            Assert.IsTrue(dock.DockWindow(handle, tray.Handle));
            Assert.AreEqual(tray.Handle, GetParent(handle));
            dock.UndockWindow(handle);
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void Bug331_MissingOwnerLeavesTheChildAttachedUntilNormalUndock()
    {
        using var tray = Hidden("Synthetic tray");
        using var child = Hidden("Ownerless child");
        var dock = new TaskbarDockService(new DisplayMonitorService());
        Assert.IsTrue(dock.DockWindow(child.Handle, tray.Handle));
        Assert.AreEqual(IntPtr.Zero, TaskbarDockService.TryMoveToLocalOwner(child.Handle, tray.Handle));
        Assert.AreEqual(tray.Handle, GetParent(child.Handle));
        dock.UndockWindow(child.Handle);
        Assert.AreEqual(IntPtr.Zero, GetParent(child.Handle));
        Assert.AreEqual(0, GetWindowLong(child.Handle, GWL_STYLE) & WS_CHILD);
    }

    [TestMethod]
    [DataRow(7, true, false, false)]
    [DataRow(8, true, true, true)]   // UI hide probe missed a tray that had just answered the worker.
    [DataRow(8, true, false, true)]
    [DataRow(8, false, false, true)] // The tray stalled after the host was hidden.
    [DataRow(8, false, true, false)] // A missing local owner cannot be repaired by another tray response.
    [DataRow(9, true, false, false)]
    public void Bug414_OneWakeCoversTheFinalHideCheckAndTheTotalWaitStaysCapped(
        int checks, bool pendingHide, bool fresh, bool wake)
    {
        Assert.AreEqual(wake, TaskbarRecoveryPolicy.NeedsParkingReply(checks, pendingHide, fresh));
        Assert.AreEqual(9, TaskbarRecoveryPolicy.ParkingCheckLimit);
        Assert.IsTrue(TaskbarRecoveryPolicy.ParkingTimeoutMs > 0);
        Assert.IsTrue(TaskbarRecoveryPolicy.ParkingTimeoutMs * TaskbarRecoveryPolicy.ParkingCheckLimit <= 120);
    }

    [STATestMethod]
    public void Bug411_TrayReplyOnlyWakesTheCurrentParkingRequest()
    {
        // The foreign dispatcher owns both hidden windows. Neither window attaches to the shell or the test thread.
        using var pump = new ManualResetEventSlim();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ready = new TaskCompletionSource<(TaskbarDockService.ParkingTarget Target, Dispatcher Ui)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            using var tray = Hidden("Delayed tray");
            using var child = new HwndSource(new HwndSourceParameters("Hidden child")
                { WindowStyle = WS_CHILD, ParentWindow = tray.Handle });
            ready.SetResult((TaskbarDockService.ParkingTarget.Capture(child.Handle, tray.Handle), Dispatcher.CurrentDispatcher));
            if (pump.Wait(TimeSpan.FromSeconds(10))) Dispatcher.Run();
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        var (target, ui) = ready.Task.WaitAsync(timeout.Token).GetAwaiter().GetResult();
        try
        {
            Assert.IsTrue(target.IsCurrent);
            var wrongTray = target with { ProcessId = target.ProcessId + 1 };
            Assert.IsFalse(wrongTray.WaitForTrayReplyAsync(timeout.Token).GetAwaiter().GetResult());

            using var retired = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            var previous = target.WaitForTrayReplyAsync(retired.Token);
            Assert.IsFalse(previous.IsCompleted);
            retired.Cancel();
            try { previous.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) when (previous.IsCanceled) { }
            Assert.IsTrue(previous.IsCanceled);

            var current = target.WaitForTrayReplyAsync(timeout.Token);
            Assert.IsFalse(current.IsCompleted);
            var frame = new DispatcherFrame();
            _ = current.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            pump.Set();
            Dispatcher.PushFrame(frame);
            Assert.IsTrue(current.GetAwaiter().GetResult());
            Assert.IsTrue(previous.IsCanceled, "A late callback cannot complete a retired request.");
        }
        finally
        {
            pump.Set();
            ui.BeginInvokeShutdown(DispatcherPriority.Send);
            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(5)));
        }
    }
}
