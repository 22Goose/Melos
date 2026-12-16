using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Layout.Tests;

// Only test-owned STA threads pump a nested frame. Production always yields to WPF.
internal static class TestTrayDocking
{
    internal static bool DockAndPump(this ITaskbarDockService service, nint child, nint tray,
        Func<bool>? canAttach = null) =>
        Pump(service.DockWindowAsync(child, tray, canAttach ?? (() => true)));

    internal static bool UndockAndPump(this ITaskbarDockService service, nint child) =>
        Pump(service.UndockWindowAsync(child, () => true));

    internal static bool Pump(Task<bool> operation)
    {
        var bounded = operation.WaitAsync(TimeSpan.FromSeconds(5));
        if (!bounded.IsCompleted)
        {
            var frame = new DispatcherFrame();
            _ = bounded.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        return bounded.GetAwaiter().GetResult();
    }
}

/// <summary>
/// BUG-001、BUG-493：使用隔离的窗口验证挂接期间界面响应和过期回执保护。
/// Checks responsiveness and stale reply rejection while docking to an isolated tray.
/// </summary>
[TestClass, DoNotParallelize]
public sealed class TaskbarDockRequestTests
{
    private static HwndSource Hidden(string name, nint owner = 0) =>
        new(new HwndSourceParameters(name, 800, 40) { WindowStyle = WS_POPUP, ParentWindow = owner });

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint window, nint region);

    [STATestMethod]
    public void Bug493_BusyTrayDoesNotBlockDispatcherOrChangeOwnerAndCanRecover()
    {
        using var busy = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var resumed = new ManualResetEventSlim();
        var ready = new TaskCompletionSource<(nint Handle, Dispatcher Ui)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int delay = 1;
        var thread = new Thread(() =>
        {
            using var tray = Hidden("Delayed test tray");
            tray.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
            {
                if (message == 0 && Interlocked.Exchange(ref delay, 0) == 1)
                {
                    busy.Set();
                    release.Wait(TimeSpan.FromSeconds(5));
                    resumed.Set();
                }
                return 0;
            });
            ready.SetResult((tray.Handle, Dispatcher.CurrentDispatcher));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var (parent, remote) = ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        using var owner = Hidden("Local popup owner");
        using var child = Hidden("Local child", owner.Handle);
        var service = new TaskbarDockService(new DisplayMonitorService());
        int style = GetWindowLong(child.Handle, GWL_STYLE);
        int exStyle = GetWindowLong(child.Handle, GWL_EXSTYLE);
        var region = CreateRectRgn(0, 0, 0, 0);
        try
        {
            var pending = service.DockWindowAsync(child.Handle, parent, () => true);
            Assert.IsFalse(pending.IsCompleted, "A delayed tray must never be probed inline.");
            Assert.IsTrue(busy.Wait(TimeSpan.FromSeconds(3)));
            var frame = new DispatcherFrame();
            bool interactive = false;
            child.Dispatcher.BeginInvoke(() =>
            {
                interactive = !resumed.IsSet;
                frame.Continue = false;
            }, DispatcherPriority.Input);
            Dispatcher.PushFrame(frame);
            Assert.IsTrue(interactive);
            Assert.IsFalse(TestTrayDocking.Pump(pending));
            Assert.AreEqual(owner.Handle, GetParent(child.Handle));
            Assert.AreEqual(style, GetWindowLong(child.Handle, GWL_STYLE));
            Assert.AreEqual(exStyle, GetWindowLong(child.Handle, GWL_EXSTYLE));
            Assert.AreEqual(0, GetWindowRgn(child.Handle, region));

            release.Set();
            Assert.IsTrue(resumed.Wait(TimeSpan.FromSeconds(3)));
            // A reply to a request cancelled by disable/replacement must not mutate the HWND.
            bool current = true;
            var cancelled = service.DockWindowAsync(child.Handle, parent, () => current);
            current = false;
            Assert.IsFalse(TestTrayDocking.Pump(cancelled));
            Assert.AreEqual(owner.Handle, GetParent(child.Handle));
            Assert.AreEqual(0, GetWindowRgn(child.Handle, region));

            Assert.IsTrue(service.DockAndPump(child.Handle, parent));
            Assert.AreEqual(parent, GetParent(child.Handle));
            Assert.AreEqual(1, GetWindowRgn(child.Handle, region), "Empty until safe placement.");
            Assert.AreNotEqual(0, GetWindowLong(child.Handle, GWL_EXSTYLE) & WS_EX_NOACTIVATE);
            service.UndockAndPump(child.Handle);
            Assert.AreEqual(owner.Handle, GetParent(child.Handle));
        }
        finally
        {
            release.Set();
            DeleteObject(region);
            if (GetParent(child.Handle) == parent)
                service.UndockAndPump(child.Handle);
            remote.BeginInvokeShutdown(DispatcherPriority.Send);
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(5)));
        }
    }

    [STATestMethod]
    public void Bug493_StyleReentryCanRetireADockBeforeSetParent()
    {
        using var tray = Hidden("Test tray");
        using var owner = Hidden("Local owner");
        using var child = Hidden("Reentrant capsule", owner.Handle);
        var service = new TaskbarDockService(new DisplayMonitorService());
        var style = GetWindowLong(child.Handle, GWL_STYLE);
        var exStyle = GetWindowLong(child.Handle, GWL_EXSTYLE);
        bool current = true;
        child.AddHook((nint handle, int message, nint _, nint _, ref bool handled) =>
        {
            const int WM_STYLECHANGED = 0x007d;
            if (message == WM_STYLECHANGED && (GetWindowLong(handle, GWL_STYLE) & WS_CHILD) != 0)
                current = false;
            return 0;
        });
        Assert.IsFalse(service.DockAndPump(child.Handle, tray.Handle, () => current));
        Assert.IsFalse(current);
        Assert.AreEqual(owner.Handle, GetParent(child.Handle));
        Assert.AreEqual(style, GetWindowLong(child.Handle, GWL_STYLE));
        Assert.AreEqual(exStyle, GetWindowLong(child.Handle, GWL_EXSTYLE));
        service.UndockAndPump(child.Handle);
        Assert.AreEqual(owner.Handle, GetParent(child.Handle));
    }

    [TestMethod]
    public void Bug493_AllDockPathsShareThePendingRequestAndRetireItBeforeShutdown()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "AFMediaBar.slnx")))
            root = root.Parent;
        var source = File.ReadAllText(Path.Combine(root!.FullName, "src", "AFMediaBar", "Views", "Windows", "TaskbarWindow.xaml.cs"));
        Assert.AreEqual(1, source.Split("_taskBarService.DockWindowAsync(").Length - 1);
        StringAssert.Contains(source, "RequestDock(_lastTaskbarHandle);");
        StringAssert.Contains(source, "RequestDock(taskbarHandle);");
        StringAssert.Contains(source, "_localParent is null && CanPresentCapsule && _lastAppliedPaintRegion is { HasRect: true }");
        StringAssert.Contains(source, "if (_lastTaskbarHandle != IntPtr.Zero && GetParent(_windowHandle) == _lastTaskbarHandle)",
            "Disable must check the native parent even if the docking continuation has not cleared the previous owner.");
        var service = File.ReadAllText(Path.Combine(root.FullName, "src", "AFMediaBar", "Classes", "Services", "Taskbar", "TaskbarDockService.cs"));
        Assert.IsFalse(service.Contains("SHAppBarMessage(", StringComparison.Ordinal),
            "Missing geometry must not reintroduce an earlier synchronous shell probe.");
        foreach (string marker in new[] { "private void SyncCapsuleVisibility(", "internal void SuspendForEnvironmentRecovery(",
                     "internal Task<bool> DetachFromTaskbarAsync(", "if (msg == WM_NCDESTROY)", "if (taskbarHandle != _lastTaskbarHandle)" })
        {
            var start = source.IndexOf(marker, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, marker);
            int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
            StringAssert.Contains(source[start..end], "_pendingDock = null;", marker);
        }
    }
}
