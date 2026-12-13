using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Runtime.CompilerServices;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class OutputDeviceSelectionTests
{
    private static readonly AudioDeviceOption[] Devices =
    [
        new("A", "A", "Speaker", true),
        new("B", "B", "Speaker", false),
        new("C", "C", "Headphones", false)
    ];

    [TestMethod]
    [DataRow("b", "C")]
    [DataRow("C", "A")]
    public void Bug383_FirstStepAfterRebasingUsesTheActualDefault(string output, string next)
    {
        var updated = AudioApplyPolicy.RebaseOutput(Devices, output);
        int current = AudioApplyPolicy.OutputIndex(updated, 2, (1, "A"));
        Assert.AreSame(updated.Single(d => d.IsDefault), updated[current]);
        int index = WheelInput.MoveCircular(current, TrayWheelPolicy.GetDeviceSteps(-120), updated.Count);
        Assert.AreEqual(next, updated[index].Id);
        Assert.IsTrue(Devices[0].IsDefault);
    }

    [TestMethod]
    public void Bug383_RefreshPreservesOnlyAVisiblePreviewOnTheSameOutput()
    {
        Assert.AreEqual(1, AudioApplyPolicy.OutputIndex(Devices, 5, (5, "b")));
        Assert.AreEqual(0, AudioApplyPolicy.OutputIndex(Devices, 5, (3, "B")));
        Assert.AreEqual(0, AudioApplyPolicy.OutputIndex(Devices, 5, (5, "removed")));
        var stale = AudioApplyPolicy.RebaseOutput(Devices, "D");
        Assert.AreEqual(-1, AudioApplyPolicy.OutputIndex(stale, 5, null));
    }

    [STATestMethod]
    public void Bug388_ARecreatedMenuCannotInheritAnOlderPresentation()
    {
        // Only the actual presentation identity is read. No HWND, devices or hooks are created.
        static TaskbarCompactFlyoutWindow NewOwner() =>
            (TaskbarCompactFlyoutWindow)RuntimeHelpers.GetUninitializedObject(typeof(TaskbarCompactFlyoutWindow));

        var first = NewOwner();
        var pending = first.PresentationVersion;
        var reopened = NewOwner().PresentationVersion;
        Assert.AreEqual(pending.Version, reopened.Version);
        Assert.AreEqual(pending, first.PresentationVersion);
        Assert.AreNotEqual(pending, reopened);
        Assert.AreNotEqual(pending, new FlyoutPresentation(first, pending.Version + 1));
    }

    [TestMethod]
    public void Bug388_SelectionAndReadbackBothRequireTheOriginalOutput()
    {
        using var monitor = new AudioMonitorService();
        monitor.ReportDefaultOutput("A");
        var previous = monitor.DefaultOutput;
        monitor.ReportDefaultOutput("C");
        var actual = monitor.DefaultOutput;
        var list = AudioApplyPolicy.RebaseOutput(Devices, actual.Id);
        var next = AudioApplyPolicy.OutputIndex(list, actual.Version, (previous.Version, "B"));
        Assert.AreEqual("C", list[next].Id);
        Assert.IsFalse(AudioApplyPolicy.CanApplyOutput(previous.Version, actual.Version, previous.Id, actual.Id));
        Assert.IsFalse(PanelAudioConfirmationPolicy.DeviceConfirmed("B", list));
        Assert.IsTrue(PanelAudioConfirmationPolicy.DeviceConfirmed("C", list));
        Assert.AreEqual(0, AudioApplyPolicy.RebaseOutput(Devices, "removed").Count);
    }

    [TestMethod]
    public void Bug384_ReturningToTheSameIdDoesNotRevalidateAnOldPreview()
    {
        using var monitor = new AudioMonitorService();
        monitor.ReportDefaultOutput("A");
        var before = monitor.DefaultOutput;
        monitor.ReportDefaultOutput("a");
        Assert.IsTrue(AudioApplyPolicy.CanApplyOutput(before.Version, monitor.DefaultOutputVersion, before.Id, "a"));
        Assert.IsFalse(AudioApplyPolicy.CanApplyOutput(before.Version, monitor.DefaultOutputVersion, before.Id, "C"));
        monitor.ReportDefaultOutput("B");
        monitor.ReportDefaultOutput("A");
        Assert.IsFalse(AudioApplyPolicy.CanApplyOutput(before.Version, monitor.DefaultOutputVersion, before.Id, "A"));
        Assert.IsFalse(AudioApplyPolicy.CanApplyOutput(before.Version, monitor.DefaultOutputVersion, null, "A"));
    }
}
