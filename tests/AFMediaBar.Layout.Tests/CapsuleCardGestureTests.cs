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
    public void Bug544_FoldStaysInsideThePressedCapsuleAndStartsAtTheArtwork()
    {
        foreach (double width in new[] { 78, 158.5, 320, 680 })
        {
            double scale = CapsuleCardGesture.PressScale(width);
            Assert.IsTrue(scale >= .96 && scale < 1 && width * (1 - scale) <= 10.001);
            var box = new Rect(18.7, 5, width * scale, 36 * scale);
            foreach (double hand in new[] { box.Left - 1, box.Left + 15, box.Left + width * .65, box.Right + 2 })
            {
                var target = CapsuleCardGesture.FoldTarget(box, 29.5, hand);
                Assert.IsTrue(target.Left >= box.Left && target.Left + target.Width <= box.Right + .001);
                Assert.AreEqual(43.5, target.Width, .001);
            }
        }
        double lead = CapsuleCardGesture.PressMs;
        Assert.AreEqual(360.0 / CapsuleCardGesture.SpinPeriodMs, 2 * CapsuleCardGesture.PressDegrees(0) / lead, .00001);
        string file = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AFMediaBar",
            "Views", "Windows", "TaskbarWindow.CardPull.cs");
        string code = File.ReadAllText(file);
        StringAssert.Contains(code, "MediaControl.RenderTransform = press;");
        StringAssert.Contains(code, "_pullAnchor = Math.Clamp(press.X/");
        StringAssert.Contains(code, "_pulling.Follow(point,_pullAnchor");
        StringAssert.Contains(code, "MediaControl.ClearValue(OpacityProperty)");
        Assert.IsFalse(code.Contains("cover.Opacity = 0;"));
        Assert.IsFalse(code.Contains("DesktopMusicCardWindow"));
    }

    [TestMethod]
    public void Bug548_FoldAnticipatesCaptureWithoutReachingRestEarly()
    {
        Assert.IsTrue(CapsuleCardGesture.PressMs > 100 && CapsuleCardGesture.PressMs < CapsuleCardGesture.HoldMs);
        var atCapture = (double)(CapsuleCardGesture.HoldMs - CapsuleCardGesture.PressMs) / CapsuleCardGesture.FoldMs;
        Assert.IsTrue(CapsuleCardGesture.DiscTravel(atCapture) is > .85 and < 1);
        Assert.AreEqual(0d, CapsuleCardGesture.DiscTravel(0));
        Assert.AreEqual(1d, CapsuleCardGesture.DiscTravel(1));
        // A short click and the end of a drag both reach the return path.
        var file = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src",
            "AFMediaBar", "Views", "Windows", "TaskbarWindow.CardPull.cs");
        string code = File.ReadAllText(file);
        StringAssert.Contains(code, "if (_cardPhase == CardPhase.Pressed) ReleasePressure();");
    }

    [TestMethod]
    public void Bug548_SpinJoinsBothClocksAtTheirLiveSpeed()
    {
        const int duration = 206;
        const double dt = .00001;
        foreach (double speed in new[] { 0d, 45d, 120d, 200d, 230d })
        {
            double held = speed + 2000 * CapsuleCardGesture.PressDegrees(speed) / CapsuleCardGesture.PressMs;
            double Coast(double t) => CapsuleCardGesture.CoastDegrees(speed, duration, t);
            Assert.AreEqual(CapsuleCardGesture.HeldSpeed, held, .0001);
            Assert.AreEqual(held, Coast(dt) * 1000 / (duration * dt), .002);
            Assert.AreEqual(speed, (Coast(1) - Coast(1 - dt)) * 1000 / (duration * dt), .002);
        }
    }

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
