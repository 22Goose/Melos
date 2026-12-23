using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Audio;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>本地滑块预览与异步读回的顺序。 / Volume drag previews versus delayed mixer results.</summary>
[TestClass]
[DoNotParallelize]
public sealed class PanelVolumeDragTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object owner, string name, object value) =>
        owner.GetType().GetField(name, Members)!.SetValue(owner, value);
    private static int Version(TaskbarFullPanelWindow panel) =>
        (int)typeof(TaskbarFullPanelWindow).GetField("_volumeApplyVersion", Members)!.GetValue(panel)!;
    private static void Invoke(TaskbarFullPanelWindow panel, string name, params object?[] args) =>
        typeof(TaskbarFullPanelWindow).GetMethod(name, Members)!.Invoke(panel, args);

    private static ApplicationVolumeSnapshot Volume(string owner, int percent) =>
        new(owner, owner, percent, false, true, null);

    private static void Refresh(TaskbarFullPanelWindow panel, ApplicationVolumeSnapshot? volume, string device = "speaker")
    {
        Invoke(panel, "ApplyDeviceOptions", (object)new[] { new AudioDeviceOption(device, device, device, true) });
        Invoke(panel, "ApplyAudioVolumeResult", volume, false);
    }

    private static TaskbarFullPanelWindow StartDrag(CancellationTokenSource lifetime)
    {
        // The monitor only supplies the output version. Do not start audio capture or connect a device.
        var panel = (TaskbarFullPanelWindow)RuntimeHelpers.GetUninitializedObject(typeof(TaskbarFullPanelWindow));
        typeof(FrameworkElement).GetConstructor(Type.EmptyTypes)!.Invoke(panel, null);
        var monitor = new AudioMonitorService();
        lifetime.Token.Register(monitor.Dispose);
        Set(panel, "_audioMonitor", monitor);
        Set(panel, "_audioInteractionService", RuntimeHelpers.GetUninitializedObject(typeof(AudioInteractionService)));
        panel.DeviceCombo = new();
        panel.MuteIcon = new();
        panel.MuteIconButton = new();
        panel.VolumeSlider = new Slider { Maximum = 100 };
        panel.ProgressSlider = new();
        Set(panel, "_seekConfirmation", new PanelSeekConfirmation());
        panel.VolumeText = new();
        panel.VolumeAvailableControls = new();
        panel.VolumeUnavailableText = new();
        Set(panel, "_snapshot", MediaSnapshot.Disconnected with { SourceId = "player-a", IsConnected = true });
        // Keep the production queue busy so the release schedules exactly one write, without reaching any API.
        var queue = new PanelAudioCommandQueue();
        Set(panel, "_interactionLifetime", lifetime);
        Set(panel, "_audioCommandQueue", queue);
        var hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = queue.RunAsync(() => hold.Task, () => true, CancellationToken.None);
        lifetime.Token.Register(() => { Set(panel, "_isClosing", true); hold.TrySetResult(true); });
        Refresh(panel, Volume("player-a", 28));
        Invoke(panel, "VolumeSlider_PreviewMouseLeftButtonDown", panel.VolumeSlider, null);
        panel.VolumeSlider.Value = 79;
        Invoke(panel, "VolumeSlider_ValueChanged", panel.VolumeSlider, new RoutedPropertyChangedEventArgs<double>(28, 79));
        Assert.AreEqual("79%", panel.VolumeText.Text);
        return panel;
    }

    [STATestMethod]
    public void Bug679_SamePlayerSessionReplacementDuringDragDropsZeroBeforeRelease()
    {
        using var lifetime = new CancellationTokenSource();
        var panel = StartDrag(lifetime);
        try
        {
            panel.VolumeSlider.Value = 0;
            Refresh(panel, Volume("player-a", 64) with { SessionIds = ["replacement"] });
            var before = Version(panel);
            Invoke(panel, "VolumeSlider_MouseLeftButtonUp", panel.VolumeSlider, null);
            Assert.AreEqual(before, Version(panel));
            Assert.AreEqual(64d, panel.VolumeSlider.Value);
        }
        finally { lifetime.Cancel(); }
    }

    [STATestMethod]
    public void Bug246_RefreshDuringDragPreservesThePreviewAndReleaseAllowsNewValues()
    {
        using var lifetime = new CancellationTokenSource();
        var panel = StartDrag(lifetime);
        Refresh(panel, Volume("PLAYER-A", 28));
        Assert.AreEqual(79d, panel.VolumeSlider.Value);
        Assert.AreEqual("79%", panel.VolumeText.Text);

        var before = Version(panel);
        try
        {
            Invoke(panel, "VolumeSlider_MouseLeftButtonUp", panel.VolumeSlider, null);
            Invoke(panel, "VolumeSlider_LostMouseCapture", panel.VolumeSlider, null);
            Assert.AreEqual(before + 1, Version(panel));
            Assert.AreEqual(79d, panel.VolumeSlider.Value);
            Refresh(panel, Volume("player-a", 78));
            Assert.AreEqual(78d, panel.VolumeSlider.Value);
            Assert.AreEqual("78%", panel.VolumeText.Text);
        }
        finally { lifetime.Cancel(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug246_MixerReplacementCannotInheritTheOldDrag(bool lostSession)
    {
        using var lifetime = new CancellationTokenSource();
        var panel = StartDrag(lifetime);
        try
        {
            if (lostSession) Refresh(panel, null);
            Refresh(panel, Volume("player-b", 42));
            Assert.AreEqual(42d, panel.VolumeSlider.Value);
            var before = Version(panel);
            Invoke(panel, "VolumeSlider_MouseLeftButtonUp", panel.VolumeSlider, null);
            Assert.AreEqual(before, Version(panel), "The old gesture must not dispatch a write for player B.");
            Assert.AreEqual("42%", panel.VolumeText.Text);
        }
        finally { lifetime.Cancel(); }
    }

    [STATestMethod]
    public void Bug250_DeviceChangeCancelsTheDragEvenForTheSameProcess()
    {
        using var lifetime = new CancellationTokenSource();
        var panel = StartDrag(lifetime);
        try
        {
            Refresh(panel, Volume("player-a", 55), "headphones");
            Assert.AreEqual(55d, panel.VolumeSlider.Value);
            var before = Version(panel);
            Invoke(panel, "VolumeSlider_MouseLeftButtonUp", panel.VolumeSlider, null);
            Assert.AreEqual(before, Version(panel));
        }
        finally { lifetime.Cancel(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug250_ChangingPlayerRetiresDeviceReadbackAndResetsTheRefreshDelay(bool returnToFirstPlayer)
    {
        using var lifetime = new CancellationTokenSource();
        var panel = StartDrag(lifetime);
        try
        {
            var before = Version(panel);
            Set(panel, "_lastAudioRefreshAt", DateTimeOffset.UtcNow);
            void Switch(string source)
            {
                var next = MediaSnapshot.Disconnected with { IsConnected = true, SourceId = source };
                Invoke(panel, "HandleInteractionSnapshotChange", next);
                Set(panel, "_snapshot", next);
            }

            Switch("player-b");
            if (returnToFirstPlayer) Switch("player-a");
            Assert.AreEqual(DateTimeOffset.MinValue,
                typeof(TaskbarFullPanelWindow).GetField("_lastAudioRefreshAt", Members)!.GetValue(panel));
            Refresh(panel, Volume(returnToFirstPlayer ? "player-a" : "player-b", 63));
            Invoke(panel, "TryApplyVolumeReadback", before, "player-a", Volume("player-a", 28));
            Assert.AreEqual(63d, panel.VolumeSlider.Value);
        }
        finally { lifetime.Cancel(); }
    }
}
