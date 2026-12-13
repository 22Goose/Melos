using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Services.TaskbarClickState;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class TaskbarClickDiagnosticTests
{
    [TestMethod]
    public void Bug300_PhysicalMidlineFindsPartialObstructionWithoutHittingTheLightMargin()
    {
        // Win10 1809 guest. Only the middle of this bar was behind a separate window.
        var bar = new TrayIconBounds(388, 730, 781, 766);
        var overlay = new TrayIconBounds(549, 728, 657, 792);
        var samples = TaskbarClickDiagnostic.Samples(bar).ToArray();
        Assert.AreEqual(9, samples.Length);
        Assert.IsTrue(samples.All(p => p.Y == 748 && bar.Contains(p.X, p.Y)));
        Assert.AreEqual(2, samples.Count(p => overlay.Contains(p.X, p.Y)));
        Assert.IsTrue(samples.Any(p => p.X < overlay.Left));
        Assert.IsTrue(samples.Any(p => p.X >= overlay.Right));
    }

    [TestMethod]
    public void Bug300_NegativeMonitorOriginAndVerticalBarsUseTheSamePhysicalCoordinates()
    {
        var bar = new TrayIconBounds(-88, -400, -20, -40);
        var samples = TaskbarClickDiagnostic.Samples(bar).ToArray();
        Assert.AreEqual(9, samples.Length);
        Assert.IsTrue(samples.All(p => p.X == -54 && bar.Contains(p.X, p.Y)));
        Assert.AreEqual(-220, samples[4].Y);
        Assert.IsFalse(TaskbarClickDiagnostic.Samples(new(2, 0, 2, 300)).Any());
        Assert.IsFalse(TaskbarClickDiagnostic.Samples(new(0, 2, 500, 0)).Any());
        Assert.AreEqual(Inconclusive, TaskbarClickDiagnostic.Check(bar, 0, 0).State);
    }

    [TestMethod]
    public void Bug300_OneBlockedPointOutweighsClearAndHiddenBarsOnOtherMonitors()
    {
        var blocked = new TaskbarClickReport(Covered, "TestOverlay");
        var clear = new TaskbarClickReport(Clear);
        var unsure = new TaskbarClickReport(Inconclusive);
        var hidden = new TaskbarClickReport(NotVisible);
        Assert.AreEqual(hidden, hidden.Combine(hidden));
        Assert.AreEqual(clear, hidden.Combine(clear).Combine(hidden));
        Assert.AreEqual(unsure, clear.Combine(unsure).Combine(clear));
        Assert.AreEqual(blocked, hidden.Combine(clear).Combine(unsure).Combine(blocked).Combine(clear).Combine(hidden));
        Assert.AreEqual(blocked, blocked.Combine(new(Covered, "Other")));
    }
}
