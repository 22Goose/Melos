using System.Reflection;
using System.Runtime.CompilerServices;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Audio;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Windows;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SessionState = AFMediaBar.Classes.Services.Audio.ApplicationVolumeService.AudioSessionState;

namespace AFMediaBar.Layout.Tests;

[TestClass]
[DoNotParallelize]
public sealed class VolumeOutputChangeTests
{
    private static ApplicationVolumeSnapshot Volume(int percent) =>
        new("synthetic", "Synthetic", percent, false, true, null);

    [TestMethod]
    [DataRow(true, 80, false)]
    [DataRow(false, 80, false)]
    [DataRow(true, 20, true)]
    [DataRow(false, 20, true)]
    public void Bug631_OldOutputCannotChangeTheCurrentVolumeOrMute(bool oldFirst, int percent, bool muted)
    {
        var aggregate = new ApplicationVolumeService.Aggregate("synthetic", false);
        byte[] icon = [1];
        void AddOld() => aggregate.Add("Synthetic", null, SessionState.Inactive, 1 - percent / 100f, !muted, icon);
        if (oldFirst) AddOld();
        aggregate.Add(null, null, SessionState.Active, percent / 100f, muted, null);
        if (!oldFirst) AddOld();

        var snapshot = aggregate.Create(true);
        Assert.AreEqual((percent, muted), (snapshot.VolumePercent, snapshot.IsMuted));
        Assert.AreEqual("Synthetic", snapshot.DisplayName);
        Assert.AreSame(icon, snapshot.IconData);
        Assert.IsTrue(aggregate.HasActiveSession);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void Bug631_AveragesAllActiveSessionsOrAllIdleSessionsWhenPaused(bool active, bool secondMuted)
    {
        var aggregate = new ApplicationVolumeService.Aggregate("synthetic", false);
        var state = active ? SessionState.Active : SessionState.Inactive;
        aggregate.Add("Synthetic", null, state, 0.30f, true, null);
        if (active) aggregate.Add("Synthetic", null, SessionState.Inactive, 0.05f, false, null);
        aggregate.Add("Synthetic", null, state, 0.70f, secondMuted, null);

        var snapshot = aggregate.Create(false);
        Assert.AreEqual((50, secondMuted), (snapshot.VolumePercent, snapshot.IsMuted));
        Assert.AreEqual(active, aggregate.HasActiveSession);
        Assert.IsFalse(snapshot.IsCurrentMedia);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug255_ChangeResetsBothBarsOnceEvenWhenSystemNotificationArrivesFirst(bool systemFirst)
    {
        using var audio = new AudioMonitorService();
        var left = new TaskbarVolumeSession();
        var right = new TaskbarVolumeSession();
        void ResetLeft() => left.ResetForOutput(audio.DefaultOutputVersion);
        void ResetRight() => right.ResetForOutput(audio.DefaultOutputVersion);
        audio.DefaultOutputChanged += ResetLeft;
        audio.DefaultOutputChanged += ResetRight;
        foreach (var bar in new[] { left, right })
        {
            bar.AcceptRead(0, Volume(78));
            bar.Queue(80);
        }
        var staleWrite = left.TakePending()!;
        var versionBeforeSwitch = audio.DefaultOutputVersion;
        audio.ReportDefaultOutput("New", systemFirst ? null : versionBeforeSwitch);
        Assert.IsNull(left.Current);
        Assert.IsNull(right.Pending);
        Assert.IsFalse(left.IsCurrent(staleWrite));
        Assert.IsFalse(right.AcceptRefresh(0, 1, Volume(78)));
        Assert.IsTrue(right.AcceptRead(1, Volume(26)));
        right.Queue(28);
        audio.ReportDefaultOutput("NEW", systemFirst ? versionBeforeSwitch : null);
        audio.ReportDefaultOutput("new");
        Assert.AreEqual(1, left.SourceVersion);
        Assert.AreEqual(28, right.Pending?.Percent);
        audio.DefaultOutputChanged -= ResetLeft;
        audio.ReportDefaultOutput("Other");
        audio.ReportDefaultOutput("New");
        Assert.AreEqual(1, left.SourceVersion);
        Assert.AreEqual(3, right.SourceVersion);
        Assert.IsFalse(right.AcceptRead(1, Volume(26)));
        Assert.IsNull(right.DisplayedPercent);
        audio.DefaultOutputChanged -= ResetRight;
    }

    [TestMethod]
    public void Bug255_ConfirmedSwitchWinsWhenTheInterveningSystemNotificationIsLate()
    {
        using var audio = new AudioMonitorService();
        var bar = new TaskbarVolumeSession();
        audio.DefaultOutputChanged += () => bar.ResetForOutput(audio.DefaultOutputVersion);
        audio.ReportDefaultOutput("Known");
        // The system moved to a different endpoint but has not delivered its notification yet.
        bar.AcceptRead(bar.SourceVersion, Volume(69));
        var before = audio.DefaultOutputVersion;
        audio.ReportDefaultOutput("Known", before);
        Assert.IsNull(bar.DisplayedPercent);
        Assert.AreEqual(before + 1, audio.DefaultOutputVersion);
        Assert.IsTrue(bar.AcceptRead(bar.SourceVersion, Volume(22)));
        bar.Queue(24);
        audio.ReportDefaultOutput("Known");
        Assert.AreEqual(24, bar.DisplayedPercent);
    }

    [TestMethod]
    public void Bug255_RepeatedConcurrentNotificationsShareOneOutputVersion()
    {
        using var audio = new AudioMonitorService();
        int calls = 0;
        audio.DefaultOutputChanged += () => Interlocked.Increment(ref calls);
        Parallel.For(0, 80, i => audio.ReportDefaultOutput(i % 2 == 0 ? "Device" : "DEVICE"));
        Assert.AreEqual(1, calls);
        Assert.AreEqual(1, audio.DefaultOutputVersion);
        audio.ReportDefaultOutput(null);
        audio.ReportDefaultOutput(null);
        audio.ReportDefaultOutput("Device");
        Assert.AreEqual(3, calls);
        Assert.AreEqual(3, audio.DefaultOutputVersion);
    }

    [STATestMethod]
    [DataRow("unchanged", 120, 3)]
    [DataRow("unchanged", -120, 1)]
    [DataRow("unchanged", -240, 0)]
    [DataRow("duplicate", -120, 1)]
    [DataRow("source-returned", -120, -1)]
    [DataRow("source-returned", 120, 1)]
    [DataRow("output-returned", -120, -1)]
    [DataRow("output-returned", 120, 1)]
    public void Bug258_TrayAccumulatesOnlyStepsForCurrentPlayerAndOutput(string change, int delta, int expected)
    {
        // Hold the worker before it reaches an audio API. No monitor, tray icon or media catalog is started.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static T Detached<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        static void Set(object obj, string name, object value) =>
            obj.GetType().GetField(name, flags)!.SetValue(obj, value);
        using var monitor = new AudioMonitorService();
        var media = Detached<MediaSessionService>();
        var actions = Detached<AudioInteractionService>();
        Set(actions, "_mediaSessionService", media);
        Set(actions, "_audioMonitorService", monitor);
        var tray = Detached<AudioControlViewModel>();
        Set(tray, "_audioInteraction", actions);
        Set(tray, "_mediaSessionService", media);
        Set(tray, "_isProcessingTrayVolume", true);
        var handler = typeof(AudioControlViewModel).GetMethod("OnTrayWheelChanged", flags)!;
        void Wheel(int value) => handler.Invoke(tray, [null, new TrayWheelEventArgs(value, false, false, false)]);

        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { Interaction = GlobalInteractionSettings.Default });
            monitor.ReportDefaultOutput("A");
            Wheel(240);
            if (change == "source-returned") Set(media, "_transportSourceVersion", 2);
            if (change == "output-returned") monitor.ReportDefaultOutput("B");
            if (change is "duplicate" or "output-returned") monitor.ReportDefaultOutput("A");
            Wheel(delta);
            var field = typeof(AudioControlViewModel).GetField("_pendingTrayVolumeSteps", flags)!;
            Assert.AreEqual(expected, (int)field.GetValue(tray)!);
        }
        finally { SettingsManager.Replace(previous); }
    }
}
