using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class TaskbarObservationRecoveryTests
{
    [STATestMethod]
    [DataRow("hidden", true)]
    [DataRow("moving", true)]
    [DataRow("disabled", false)]
    [DataRow("disableQueued", false)]
    [DataRow("displayOff", false)]
    [DataRow("suspended", false)]
    [DataRow("recovering", false)]
    [DataRow("detached", false)]
    [DataRow("closing", false)]
    public void Bug410_ResumeOnlyRestartsThePositionClockWhileTheBarIsHidden(string state, bool expected)
    {
        // No HWND or media control. An early attempt to enable input or sample audio must fail.
        var host = (TaskbarWindow)RuntimeHelpers.GetUninitializedObject(typeof(TaskbarWindow));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(string name, object value) => typeof(TaskbarWindow).GetField(name, flags)!.SetValue(host, value);
        var cadence = TimeSpan.FromSeconds(3);
        var timer = new DispatcherTimer { Interval = cadence };
        Set("_timer", timer);
        Set("_taskbarMotionState", new TaskbarMotionState(true, default, 0, state == "moving", state != "moving"));
        Set("_capsuleDisabled", state == "disabled");
        Set("_isEnvironmentSuspended", state == "recovering");
        Set("_isDetachedFromTaskbar", state == "detached");
        Set("_isClosing", state == "closing");
        Set("_backgroundPruneLevel", state switch
        {
            "displayOff" => MemoryPruneLevel.DisplayOff,
            "suspended" => MemoryPruneLevel.Suspended,
            _ => MemoryPruneLevel.None
        });

        var settings = SettingsManager.Current;
        bool enabled = settings.TaskbarBarEnabled;
        try
        {
            settings.TaskbarBarEnabled = state != "disableQueued";
            typeof(TaskbarWindow).GetMethod("ResumeOperationalTimers", flags)!.Invoke(host, null);
            Assert.AreEqual(expected, timer.IsEnabled, state);
            Assert.AreEqual(cadence, timer.Interval);
        }
        finally
        {
            timer.Stop();
            settings.TaskbarBarEnabled = enabled;
        }
    }
}
