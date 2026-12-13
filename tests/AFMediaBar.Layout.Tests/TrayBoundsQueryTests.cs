using System.Windows;
using System.Windows.Threading;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>托盘菜单位置查询的时序与回退。 / Timing and fallback for tray menu placement.</summary>
[TestClass]
public sealed class TrayBoundsQueryTests
{
    [TestMethod]
    public async Task DelayedLookupDoesNotHoldDispatcherOrQueueMoreShellCalls()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
            {
                using var release = new ManualResetEventSlim();
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var calls = 0;
                bool onUi = true;
                TrayIconBounds? Block()
                {
                    Interlocked.Increment(ref calls);
                    onUi = dispatcher.CheckAccess();
                    entered.TrySetResult();
                    try
                    {
                        return release.Wait(TimeSpan.FromSeconds(5)) ? new(1, 2, 30, 40) : null;
                    }
                    finally { returned.TrySetResult(); }
                }
                try
                {
                    var lookup = new TrayIconBoundsCache(Block);
                    var pending = lookup.ReadForMenuAsync();
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    bool dispatched = await dispatcher.InvokeAsync(() => !returned.Task.IsCompleted, DispatcherPriority.Send);
                    Assert.IsTrue(dispatched);
                    Assert.IsFalse(onUi);
                    Assert.IsNull(await pending);
                    Assert.IsFalse(returned.Task.IsCompleted, "A timeout must not wait for a native return.");
                    var repeated = lookup.ReadForMenuAsync();
                    Assert.IsTrue(repeated.IsCompletedSuccessfully);
                    Assert.IsNull(await repeated);
                    Assert.AreEqual(1, calls);
                    release.Set();
                    await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.IsNull(await pending, "A late native result must not change the fallback.");
                    completion.TrySetResult();
                }
                catch (Exception e) { completion.TrySetException(e); }
                finally
                {
                    release.Set();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
                }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public async Task FreshAndMissingBoundsRetainMouseAndKeyboardPlacement()
    {
        var reads = new Queue<Func<TrayIconBounds?>>();
        reads.Enqueue(() => new TrayIconBounds(-572, 708, -548, 732));
        reads.Enqueue(() => null);
        reads.Enqueue(() => throw new InvalidOperationException());
        var probe = new TrayIconBoundsCache(() => reads.Dequeue()());
        var keyboard = new TrayMenuRequest(true, new Point(400, 180), 0);
        var pointer = new TrayMenuRequest(false, new Point(-557, 725), 0);
        var fresh = await probe.ReadForMenuAsync();
        Assert.AreEqual(new Point(-560, 720), keyboard.ResolveAnchor(fresh));
        Assert.IsTrue(probe.TryGetCached(out var cached, out _));
        Assert.AreEqual(fresh, cached);
        Assert.AreEqual(pointer.Pointer, pointer.ResolveAnchor(fresh));
        Assert.IsNull(keyboard.ResolveAnchor(await probe.ReadForMenuAsync()));
        Assert.AreEqual(pointer.Pointer, pointer.ResolveAnchor(await probe.ReadForMenuAsync()));
        Assert.AreEqual(new Point(-560, 720), (pointer with { Pointer = new Point(500, 600) }).ResolveAnchor(fresh));
    }

    [TestMethod]
    public async Task RestartCannotRepublishStaleMenuOrWheelBounds()
    {
        int reads = 0;
        TrayIconBoundsCache cache = null!;
        cache = new TrayIconBoundsCache(() =>
        {
            ++reads;
            if (reads <= 2) cache.Invalidate();
            return new TrayIconBounds(reads, 5, 32, 40);
        });
        Assert.IsNull(await cache.ReadForMenuAsync());
        Assert.IsFalse(cache.TryGetCached(out _, out var stale));
        Assert.IsNull(await cache.ReadAsync(stale, Environment.TickCount64 + 4_000));
        Assert.IsFalse(cache.TryGetCached(out _, out var current));
        Assert.AreEqual(3, (await cache.ReadAsync(current, Environment.TickCount64 + 4_000))?.Left);
        Assert.IsTrue(cache.TryGetCached(out var cached, out _));
        Assert.AreEqual(3, cached?.Left);
        Assert.AreEqual(3, reads);
    }

    [TestMethod]
    public void MenuEntryUsesAsynchronousBoundsAndRechecksInput()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Windows/MainWindow.xaml.cs");
        var body = File.ReadAllText(path).Split("private void AudioControl_OnTrayContextMenuRequested(")[1]
            .Split("private void RefreshTraySessionDiagnostics(")[0];
        StringAssert.Contains(body, "_trayIconService.ReadMenuBoundsAsync()");
        Assert.IsFalse(body.Contains("_trayIconService.TryGetBounds(", StringComparison.Ordinal));
        var afterWait = body.Split("request.ResolveAnchor(await trayBounds);").Last();
        StringAssert.Contains(afterWait, "cancelled || menu.IsOpen || !Current()");
        StringAssert.Contains(afterWait, "SettingsActivationGuard.Capture() != captured");
    }
}
