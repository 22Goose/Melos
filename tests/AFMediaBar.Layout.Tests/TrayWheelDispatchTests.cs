using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Audio;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

// No hooks, Shell windows or audio devices. Both audio queues are held before the first API call.
[TestClass, DoNotParallelize]
public sealed class TrayWheelDispatchTests
{
    private static readonly TrayIconBounds Icon = new(-60, 5, -40, 25);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(4);

    private static async Task PrimeAsync(TrayIconBoundsCache cache, TrayIconBounds? expected)
    {
        Assert.IsFalse(cache.TryGetCached(out _, out var version));
        Assert.AreEqual(expected, await cache.ReadAsync(version, Environment.TickCount64 + (long)Limit.TotalMilliseconds));
        Assert.IsTrue(cache.TryGetCached(out var cached, out _), "Both hits and misses must be cached.");
        Assert.AreEqual(expected, cached);
    }

    [TestMethod]
    public async Task Bug386_BlockedShellNeverHoldsTheHookOrAccumulatesWorkers()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0, posts = 0;
        var cache = new TrayIconBoundsCache(() =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(Limit);
            return Icon;
        });
        var input = new TrayWheelDispatch(cache, () => false, _ => Interlocked.Increment(ref posts), _ => { });
        input.Configure(GlobalInteractionSettings.Default with { Modifier = InteractionModifier.RightMouseButton }, () => default);
        try
        {
            var hook = Task.Run(() => input.Observe(-50, 10, 120, 0, 7));
            Assert.IsTrue(entered.Wait(Limit));
            await hook.WaitAsync(TimeSpan.FromSeconds(1));
            Assert.IsTrue(input.WaitForPressAsync(0, false).IsCompletedSuccessfully);
            Assert.IsTrue(input.WaitForPressAsync(3, true).IsCompletedSuccessfully);
            Assert.IsTrue(input.WaitForPressAsync(4, false).IsCompletedSuccessfully);
            await input.WaitForPressAsync(3, false).WaitAsync(TimeSpan.FromSeconds(1));
            for (int i = 0; i < 10000; i++) input.Observe(-50, 10, 120, 0, 7);
            Assert.IsTrue(cache.ReadPending);
            Assert.IsFalse(cache.TryGetCached(out _, out var version));
            var repeated = cache.ReadAsync(version, Environment.TickCount64 + 120);
            Assert.IsTrue(repeated.IsCompletedSuccessfully, "An expired click must not wait for the blocked call.");
            Assert.IsNull(await repeated);
            Assert.AreEqual(1, calls);
        }
        finally { release.Set(); }
        Assert.IsTrue(SpinWait.SpinUntil(() => !cache.ReadPending, Limit));
        Assert.AreEqual(0, posts);
        Assert.IsFalse(cache.TryGetCached(out _, out _), "A late response must not refresh the cache.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Bug386_OrdinaryScrollDoesNotAllocateOrWakeTheDispatcher(bool hasIcon)
    {
        int reads = 0, posts = 0, keys = 0;
        var cache = new TrayIconBoundsCache(() => { reads++; return hasIcon ? Icon : null; });
        await PrimeAsync(cache, hasIcon ? Icon : null);
        var input = new TrayWheelDispatch(cache, () => { keys++; return false; }, _ => posts++, _ => { });
        input.Configure(GlobalInteractionSettings.Default, () => default);
        // Warm the same path first so a one-time runtime setup cost isn't attributed to a scroll.
        for (int i = 0; i < 20000; i++) input.Observe(80, 90, 120, 0, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) input.Observe(80, 90, 120, 0, 0);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(0L, allocated);
        Assert.AreEqual((1, 0, 0), (reads, posts, keys));
    }

    [TestMethod]
    public void Bug386_OverflowAndDisabledInputCannotReserveAnUnrelatedPress()
    {
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        int calls = 0, posts = 0;
        var cache = new TrayIconBoundsCache(() =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(Limit);
            return Icon;
        });
        var input = new TrayWheelDispatch(cache, () => false, _ => posts++, _ => { });
        var left = GlobalInteractionSettings.Default with { Modifier = InteractionModifier.LeftMouseButton };
        input.Configure(left with { TrayChordWheelAction = TrayWheelBehavior.Disabled }, () => default);
        input.Observe(-50, 10, 120, 3, 0);
        input.Observe(-50, 10, 0, 0, 0);
        Assert.IsTrue(input.WaitForPressAsync(1, true).IsCompletedSuccessfully);
        input.Configure(left, () => default);
        try
        {
            input.Observe(999, 999, 120, 0, 0);
            Assert.IsTrue(entered.Wait(Limit));
            for (int i = 0; i < 200; i++) input.Observe(999, 999, 120, 0, 0);
            input.Observe(-50, 10, 120, 5, 0);
            Assert.IsTrue(input.WaitForPressAsync(2, true).IsCompletedSuccessfully);
        }
        finally { release.Set(); }
        Assert.IsTrue(SpinWait.SpinUntil(() => !cache.ReadPending, Limit));
        Assert.AreEqual((1, 0), (calls, posts));
    }

    [TestMethod]
    public async Task Bug386_SharedLookupPreservesOrderAndOnlyPostsRealHits()
    {
        using var release = new ManualResetEventSlim();
        int calls = 0;
        var cache = new TrayIconBoundsCache(() =>
        {
            Interlocked.Increment(ref calls);
            release.Wait(Limit);
            return Icon;
        });
        bool shift = true;
        int source = 1;
        var queue = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<TrayWheelEventArgs>();
        var input = new TrayWheelDispatch(cache, () => shift, queue.SetResult, seen.Add);
        input.Configure(GlobalInteractionSettings.Default, () => new(source, 1));
        try
        {
            input.Observe(999, 999, 120, 0, 0);
            input.Observe(-60, 5, 120, 3, 0);
            shift = false;
            source++;
            input.Observe(-45, 24, -240, 2, 5);
            input.Observe(-45, 25, 120, 0, 0);
        }
        finally { release.Set(); }
        (await queue.Task.WaitAsync(Limit))();
        Assert.AreEqual(1, calls);
        Assert.AreEqual(2, seen.Count);
        Assert.AreEqual((120, true, true, 1), (seen[0].Delta, seen[0].IsShiftDown,
            seen[0].IsLeftButtonDown, seen[0].VolumeContext!.Value.SourceVersion));
        Assert.AreEqual((-240, false, true, 2), (seen[1].Delta, seen[1].IsShiftDown,
            seen[1].IsRightButtonDown, seen[1].VolumeContext!.Value.SourceVersion));
    }

    [TestMethod]
    [DataRow("invalidate")]
    [DataRow("rebind")]
    [DataRow("dispose")]
    [DataRow("timeout")]
    public async Task Bug386_StalePostedHitsAreRejected(string change)
    {
        int deliveries = 0;
        var cache = new TrayIconBoundsCache(() => Icon);
        await PrimeAsync(cache, Icon);
        var queue = new Queue<Action>();
        var input = new TrayWheelDispatch(cache, () => true, queue.Enqueue, _ => deliveries++);
        input.Configure(GlobalInteractionSettings.Default, () => default);
        input.Observe(-50, 10, 120, 0, 0);
        Assert.AreEqual(1, queue.Count);
        switch (change)
        {
            case "invalidate": cache.Invalidate(); break;
            case "rebind": input.Configure(GlobalInteractionSettings.Default, () => default); break;
            case "dispose": input.Stop(); break;
            case "timeout": await Task.Delay(180); break;
        }
        queue.Dequeue()();
        Assert.AreEqual(0, deliveries);
    }

    [TestMethod]
    [DataRow(true, "hit")]
    [DataRow(false, "hit")]
    [DataRow(true, "outside")]
    [DataRow(false, "null")]
    [DataRow(false, "throw")]
    [DataRow(true, "source")]
    [DataRow(false, "output")]
    [DataRow(true, "disposed")]
    public async Task Bug386_OnlyAnAppliedWheelOwnsTheMatchingClick(bool left, string result)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static T Detached<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        static void Set(object obj, string name, object value) => obj.GetType().GetField(name, flags)!.SetValue(obj, value);
        var previous = SettingsManager.Current;
        using var release = new ManualResetEventSlim();
        using var ui = new BlockingCollection<Action>();
        var media = Detached<MediaSessionService>();
        var monitor = Detached<AudioMonitorService>();
        var audio = Detached<AudioInteractionService>();
        Set(audio, "_mediaSessionService", media);
        Set(audio, "_audioMonitorService", monitor);
        var mouse = Detached<NativeMouseInputMonitor>();
        var vm = Detached<AudioControlViewModel>();
        Set(vm, "_audioInteraction", audio);
        Set(vm, "_mouseInputMonitor", mouse);
        Set(vm, "_isProcessingTrayVolume", true);
        Set(vm, "_isProcessingTrayDevice", true);
        var handler = typeof(AudioControlViewModel).GetMethod("OnTrayWheelChanged", flags)!;
        var click = typeof(AudioControlViewModel).GetMethod("CanDispatchTrayClickAsync", flags)!;
        Task<bool> Click(long id) => (Task<bool>)click.Invoke(vm, [id, left])!;
        var cache = new TrayIconBoundsCache(() =>
        {
            release.Wait(Limit);
            return result switch { "null" => null, "throw" => throw new InvalidOperationException(), _ => Icon };
        });
        bool shift = true;
        var seen = new List<TrayWheelEventArgs>();
        var input = new TrayWheelDispatch(cache, () => shift, ui.Add, e =>
        {
            seen.Add(e);
            handler.Invoke(vm, [mouse, e]);
        });
        Set(mouse, "<TrayWheel>k__BackingField", input);
        try
        {
            var settings = GlobalInteractionSettings.Default with
            {
                Modifier = left ? InteractionModifier.LeftMouseButton : InteractionModifier.RightMouseButton,
                TrayChordWheelAction = TrayWheelBehavior.AdjustVolume
            };
            SettingsManager.Replace(new AppSettings { Interaction = settings });
            input.Configure(settings, () => audio.CurrentVolumeContext);
            input.Observe(result == "outside" ? -40 : -50, 10, 120, left ? 7 : 0, left ? 0 : 7);
            shift = false;
            string button = left ? "_leftButtonState" : "_rightButtonState";
            Set(mouse, button, 6L);
            var pending = Click(3);
            Assert.IsFalse(pending.IsCompleted);
            Assert.IsTrue(await Click(0), "Keyboard entry must not wait on a mouse press.");
            if (result == "disposed")
            {
                Set(vm, "_disposed", true);
                input.Stop();
            }
            release.Set();
            if (result is "hit" or "source" or "output")
            {
                Assert.IsTrue(ui.TryTake(out var deliver, Limit));
                if (result == "source") Set(media, "_transportSourceVersion", 2);
                if (result == "output") Set(monitor, "_defaultOutputVersion", 2);
                deliver!();
                var e = seen.Single();
                Assert.IsTrue(e.IsShiftDown);
                Assert.AreEqual((left, !left), (e.IsLeftButtonDown, e.IsRightButtonDown));
                Assert.AreEqual(3L, left ? e.LeftPressId : e.RightPressId);
            }
            Assert.AreEqual(result is not ("hit" or "disposed"), await pending.WaitAsync(Limit));
            Assert.AreEqual(result == "hit" ? 1 : 0, (int)typeof(AudioControlViewModel)
                .GetField("_pendingTrayVolumeSteps", flags)!.GetValue(vm)!);
            Assert.AreEqual(0, ui.Count);
            Set(mouse, button, 8L);
            Assert.AreEqual(result != "disposed", await Click(4));
        }
        finally
        {
            release.Set();
            input.Stop();
            SettingsManager.Replace(previous);
        }
    }

    [TestMethod]
    public void Bug386_HookForwardsInputWithoutCallingShell()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Classes/Services/Input/NativeMouseInputMonitor.cs");
        var hook = File.ReadAllText(path).Split("private IntPtr OnMouseEvent(")[1].Split("private void Post(")[0];
        StringAssert.Contains(hook, "if (WheelChanged is null)");
        StringAssert.Contains(hook, "TrayWheel.Observe(");
        Assert.IsFalse(hook.Contains("TryGetBounds(", StringComparison.Ordinal));
        StringAssert.Contains(hook, "return NativeMethods.CallNextHookEx(");
    }
}
