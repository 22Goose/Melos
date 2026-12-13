using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

// Exercise the actual Dispatcher paths without constructing a Shell icon or installing WH_MOUSE_LL.
[TestClass, DoNotParallelize]
public sealed class TrayInteractionBoundsTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Detached<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Set(object obj, string field, object value) =>
        obj.GetType().GetField(field, Private)!.SetValue(obj, value);

    private static void PumpUntil(Func<bool> finished)
    {
        var frame = new DispatcherFrame();
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(5), DispatcherPriority.Normal,
            (_, _) => frame.Continue = !finished() && clock.ElapsedMilliseconds < 4_000, Dispatcher.CurrentDispatcher);
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.IsTrue(finished(), "The tray request did not complete.");
    }

    private sealed class Host : IDisposable
    {
        private readonly AppSettings _before = SettingsManager.Current;
        internal readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(10) };
        internal readonly AudioControlViewModel View = Detached<AudioControlViewModel>();
        internal readonly NativeMouseInputMonitor Mouse = Detached<NativeMouseInputMonitor>();
        internal readonly TrayIconBoundsCache Cache;
        internal readonly List<(TrayClickAction Action, TrayIconBounds? Area, long Press)> Opened = [];

        internal Host(TrayClickAction action, Func<TrayIconBounds?> read)
        {
            SettingsManager.Replace(new AppSettings { Interaction = GlobalInteractionSettings.Default with { TrayClickAction = action } });
            var shell = Detached<ShellTrayIconService>();
            Cache = new(read);
            Set(shell, "_isAdded", true);
            Set(shell, "_messageWindowHandle", (nint)1);
            Set(shell, "_bounds", Cache);
            Set(Mouse, "_trayIcon", shell);
            Set(View, "_mouseInputMonitor", Mouse);
            Set(View, "_trayIconService", shell);
            Set(View, "_trayTooltipTimer", Timer);
            View.FlyoutToggleRequested += (b, p) => Opened.Add((TrayClickAction.OpenAudioControl, b, p));
            View.OutputDeviceMenuRequested += (b, p) => Opened.Add((TrayClickAction.OpenOutputDeviceMenu, b, p));
            View.CurrentAppVolumeMenuRequested += (b, p) => Opened.Add((TrayClickAction.OpenCurrentAppVolumeMenu, b, p));
            Timer.Start();
        }

        internal Task Invoke(bool tooltip, long press = 0)
        {
            var method = tooltip ? "AdvanceTrayTooltipPoll" : "DispatchTrayLeftClick";
            object?[] args = tooltip ? [] : [press, new TrayMenuRequest(press == 0, null, 0)];
            return typeof(AudioControlViewModel).GetMethod(method, Private)!.Invoke(View, args) as Task ?? Task.CompletedTask;
        }

        public void Dispose()
        {
            Timer.Stop();
            SettingsManager.Replace(_before);
        }
    }

    [STATestMethod]
    [DataRow(TrayClickAction.OpenAudioControl, true)]
    [DataRow(TrayClickAction.OpenAudioControl, false)]
    [DataRow(TrayClickAction.OpenOutputDeviceMenu, false)]
    [DataRow(TrayClickAction.OpenCurrentAppVolumeMenu, false)]
    public void Bug396_BlockedBoundsNeverHoldTheTooltipOrAudioDispatcher(TrayClickAction action, bool tooltip)
    {
        var ui = Dispatcher.CurrentDispatcher;
        using var release = new ManualResetEventSlim();
        using var returned = new ManualResetEventSlim();
        bool onUi = false, responsive = false;
        int calls = 0;
        using var host = new Host(action, () =>
        {
            Interlocked.Increment(ref calls);
            onUi = ui.CheckAccess();
            release.Wait(TimeSpan.FromSeconds(onUi ? .35 : 5));
            returned.Set();
            return null;
        });
        try
        {
            Task? request = null;
            ui.InvokeAsync(() =>
            {
                ui.InvokeAsync(() => responsive = !returned.IsSet, DispatcherPriority.Send);
                request = host.Invoke(tooltip);
            });
            PumpUntil(() => request?.IsCompleted == true);
            request!.GetAwaiter().GetResult();
            Assert.AreEqual(1, calls);
            Assert.IsTrue(responsive && !onUi, "The Dispatcher waited on the Shell query.");
            Assert.IsFalse(returned.IsSet);
            Assert.AreEqual(!tooltip, host.Timer.IsEnabled);
            Assert.AreEqual(tooltip ? 0 : 1, host.Opened.Count);
            if (!tooltip) Assert.AreEqual((action, (TrayIconBounds?)null, 0L), host.Opened.Single());
        }
        finally { release.Set(); returned.Wait(TimeSpan.FromSeconds(2)); }
    }

    [STATestMethod]
    [DataRow(TrayClickAction.OpenAudioControl)]
    [DataRow(TrayClickAction.OpenOutputDeviceMenu)]
    [DataRow(TrayClickAction.OpenCurrentAppVolumeMenu)]
    public void Bug396_ColdAndWarmClicksKeepTheSameBoundsAndPress(TrayClickAction action)
    {
        var area = new TrayIconBounds(-80, 10, -40, 50);
        var count = 0;
        using var host = new Host(action, () => { Interlocked.Increment(ref count); return area; });
        Set(host.Mouse, "_leftButtonState", 6L);
        for (var i = 0; i < 2; i++)
        {
            var dispatch = Dispatcher.CurrentDispatcher.InvokeAsync(() => host.Invoke(false, 3));
            var pending = dispatch.Task.Unwrap();
            PumpUntil(() => pending.IsCompleted);
            pending.GetAwaiter().GetResult();
        }
        Assert.AreEqual(1, count);
        Assert.AreEqual(2, host.Opened.Count);
        foreach (var entry in host.Opened) Assert.AreEqual((action, (TrayIconBounds?)area, 3L), entry);
    }

    [STATestMethod]
    [DataRow("new-left")]
    [DataRow("new-right")]
    [DataRow("wheel")]
    [DataRow("restart")]
    [DataRow("disposed")]
    [DataRow("reconfigured")]
    public void Bug396_AStaleLookupNeverOpensAnOldFlyout(string change)
    {
        using var release = new ManualResetEventSlim();
        using var host = new Host(TrayClickAction.OpenAudioControl, () =>
        {
            release.Wait(TimeSpan.FromSeconds(2));
            return new(10, 10, 50, 50);
        });
        Set(host.Mouse, "_leftButtonState", 6L);
        var dispatch = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            var pending = host.Invoke(false, 3);
            switch (change)
            {
                case "new-left": Set(host.Mouse, "_leftButtonState", 8L); break;
                case "new-right": Set(host.Mouse, "_rightButtonState", 2L); break;
                case "wheel": Set(host.View, "_trayLeftWheelPress", 3L); break;
                case "restart": host.Cache.Invalidate(); break;
                case "disposed": Set(host.View, "_disposed", true); break;
                case "reconfigured":
                    SettingsManager.Replace(new AppSettings { Interaction = GlobalInteractionSettings.Default with
                        { TrayClickAction = TrayClickAction.OpenOutputDeviceMenu } });
                    break;
            }
            release.Set();
            return pending;
        }).Task.Unwrap();
        PumpUntil(() => dispatch.IsCompleted);
        dispatch.GetAwaiter().GetResult();
        Assert.AreEqual(0, host.Opened.Count);
    }
}
