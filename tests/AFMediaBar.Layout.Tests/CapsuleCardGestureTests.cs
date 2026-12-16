using System.Windows;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PixelRect = System.Drawing.Rectangle;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleCardGestureTests
{
    [TestMethod]
    public void Bug507_NormalClickAndPositionDragKeepTheirOwnThresholds()
    {
        Assert.AreEqual(350, CapsuleCardGesture.HoldMs);
        Assert.IsTrue(CapsuleCardGesture.HoverMs < CapsuleCardGesture.HoldMs);
        Assert.IsTrue(CapsuleCardGesture.WithinSlop(new(-500, 200), new(-494, 204), 1.75));
        Assert.IsFalse(CapsuleCardGesture.WithinSlop(new(-500, 200), new(-493, 204), 1.75));
        Assert.IsFalse(CapsuleCardGesture.WithinSlop(new(12, 34), new(12, 30), 1));
        Assert.IsFalse(CapsuleCardGesture.CanDrop(0, false, true));
        Assert.IsFalse(CapsuleCardGesture.CanDrop(15, false, false));
        Assert.IsTrue(CapsuleCardGesture.CanDrop(16, false, false));
        Assert.IsFalse(CapsuleCardGesture.CanDrop(50, true, true));
        Assert.IsTrue(CapsuleCardGesture.CanDrop(-200, true, false));
    }

    [TestMethod]
    [DataRow(TaskbarEdge.Bottom, 40, 72)]
    [DataRow(TaskbarEdge.Top, 40, 188)]
    [DataRow(TaskbarEdge.Left, 228, 120)]
    [DataRow(TaskbarEdge.Right, -28, 120)]
    public void PullFromEveryTaskbarEdgeUsesPhysicalPixels(TaskbarEdge edge, int x, int y)
    {
        var distance = CapsuleCardGesture.InwardDistance(new PixelRect(0, 100, 200, 60), edge, new(x,y), 1.75);
        Assert.AreEqual(16, distance, .001);
    }

    [TestMethod]
    public void RevealGrowsMonotonicallyWithoutOvershoot()
    {
        double last = 0;
        for (var i = -30; i <= 300; i++)
        {
            var scale = CapsuleCardGesture.Reveal(i);
            Assert.IsTrue(scale >= last && scale is >= .63 and <= .961);
            if (i > -30) Assert.IsTrue(scale - last < .01);
            last = scale;
        }
        Assert.AreEqual(.96, last, .00001);
    }

    [TestMethod]
    public void DropAndRestoreUseDestinationDpiAndWorkAreaEvenOnNegativeDisplays()
    {
        var left = new DesktopCardWorkArea(new PixelRect(-2560,-640,2560,1356),168,168);
        var main = new DesktopCardWorkArea(new PixelRect(0,0,1920,1040),96,96);
        var size = new Size(572,208);
        var result = CapsuleCardGesture.Place(new(-1,714), left,size);
        Assert.AreEqual(-1001, result.X);
        Assert.AreEqual(352,result.Y);
        var saved = DesktopCardPlacementPolicy.Capture(result,120);
        Assert.AreEqual(result, DesktopCardPlacementPolicy.Restore(saved.Left,saved.Top,120,[main,left]));
        Assert.AreEqual(main.Bounds.Location, CapsuleCardGesture.Place(new(1,1),main,size));
        Assert.AreEqual(left.Bounds.Location, CapsuleCardGesture.Place(new(-2550,-638),left,size));
    }
}
