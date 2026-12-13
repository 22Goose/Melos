using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class VerticalTaskbarCoverTests
{
    [TestMethod]
    [DataRow(1d, 20)]
    [DataRow(1.25d, 25)]
    [DataRow(1.5d, 30)]
    [DataRow(1.75d, 35)]
    [DataRow(2d, 40)]
    public void Bug319_OnlyACompleteVerticalCoverFits(double dpi, int minimumPixels)
    {
        // An 18-DIP disc and two 1-DIP edges. Horizontal controls own their own compact layout.
        foreach (var length in new[] { 1, 3, 8, minimumPixels - 1 })
        {
            var slit = new TaskbarPrimaryRange(747, 747 + length);
            Assert.AreEqual(default(TaskbarPrimaryRange), TaskbarWindow.ResolveUsableRange(slit, LayoutOrientation.Vertical, dpi));
            Assert.AreEqual(slit, TaskbarWindow.ResolveUsableRange(slit, LayoutOrientation.Horizontal, dpi));
        }
        var full = new TaskbarPrimaryRange(747, 747 + minimumPixels);
        Assert.AreEqual(full, TaskbarWindow.ResolveUsableRange(full, LayoutOrientation.Vertical, dpi));
    }

    [TestMethod]
    [DataRow(TaskbarBarPosition.Start)]
    [DataRow(TaskbarBarPosition.End)]
    public void Bug319_FixedPlacementRecoversOnlyInAnIndependentlyConfirmedSlot(TaskbarBarPosition position)
    {
        IReadOnlyList<TaskbarPrimaryRange>? pending = null;
        TaskbarPrimaryRange? previous = null;
        TaskbarPrimaryRange Select(IReadOnlyList<TaskbarPrimaryRange> ranges)
        {
            var range = TaskbarFreeRangeCalculator.SelectStable(ranges, position, 70, previous, ref pending);
            var usable = TaskbarWindow.ResolveUsableRange(range, LayoutOrientation.Vertical, 1.75);
            previous = usable;
            return usable;
        }

        var first = new TaskbarPrimaryRange(40, 120);
        var last = new TaskbarPrimaryRange(700, 780);
        var target = position == TaskbarBarPosition.Start ? first : last;
        Assert.AreEqual(target, Select([first, last]));
        for (int i = 0; i < 3; i++)
        {
            var slit = new TaskbarPrimaryRange(747, 750);
            Assert.AreEqual(0, Select([slit]).Length);
            var drag = TaskbarBarPlacementCalculator.ResolveDragPlacement(748, [slit], 70, 1024, 10);
            Assert.AreEqual(0, TaskbarWindow.ResolveUsableRange(drag.SelectedRange, LayoutOrientation.Vertical, 1.75).Length);
            var reopened = new[] { first, last };
            Assert.AreEqual(0, Select(reopened).Length);
            Assert.AreEqual(0, Select(reopened).Length);
            Assert.AreEqual(target, Select(reopened.ToArray()));
        }
    }
}
