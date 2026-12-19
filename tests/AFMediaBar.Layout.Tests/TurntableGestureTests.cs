using AFMediaBar.Classes.Services.Layout;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Screen = AFMediaBar.Classes.Utils.MonitorUtil.MonitorInfo;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class TurntableGestureTests
{
    private static readonly Screen Main = new()
        { monitorArea = new(0, 0, 3840, 2160), dpiX = 168, dpiY = 168, deviceId = "main" };
    private static readonly Screen Left = new()
        { monitorArea = new(-1920, -140, 1920, 1080), dpiX = 96, dpiY = 96, deviceId = "left" };
    private static readonly Screen Right = new()
        { monitorArea = new(3840, 100, 2560, 1440), dpiX = 144, dpiY = 144, deviceId = "right" };

    [TestMethod]
    public void Bug545_FoldConvergesFromBothEndsWithoutPassingTheDisc()
    {
        foreach (double width in new[] { 72d, 286d, 420d })
        foreach (double pointer in new[] { -5d, 142d, 446d })
        {
            var box = new System.Windows.Rect(0, 0, width, 32);
            var (left, span) = CapsuleCardGesture.FoldTarget(box, 26, pointer);
            var last = box;
            for (int i = 0; i <= 100; ++i)
            {
                double t = i / 100d;
                var next = CapsuleCardGesture.FoldBounds(box.Size, left, span, t);
                Assert.IsTrue(next.Left >= last.Left - 1e-8 && next.Right <= last.Right + 1e-8);
                double center = 18 + (left + span / 2 - 18) * CapsuleCardGesture.DiscTravel(t);
                Assert.IsTrue(center - 13 >= next.Left && center + 13 <= next.Right);
                last = next;
            }
            Assert.AreEqual(left, last.Left, 1e-8);
            Assert.AreEqual(span, last.Width, 1e-8);
        }
    }

    [TestMethod]
    public void Bug545_FastPullAndReversalSettleWithoutJumpingToThePointer()
    {
        foreach (double hz in new[] { 30d, 60d, 144d })
        {
            double phase = 0, speed = 0;
            foreach (double target in new[] { 1d, 0d, .72d, .13d })
            {
                for (int i = 0; i < hz; ++i)
                {
                    double next = CapsuleCardGesture.FollowPhase(phase, target, ref speed, 1 / hz);
                    Assert.IsTrue(Math.Abs(next - phase) <= 5.2 / hz + 1e-8);
                    Assert.IsTrue(Math.Abs(next - target) <= Math.Abs(phase - target) + 1e-8);
                    phase = next;
                }
                Assert.AreEqual(target, phase);
                Assert.AreEqual(0d, speed);
            }
        }
    }

    [TestMethod]
    public void Bug549_LiftGrowsWithTheHandAndLeavesTheSpindleUnderIt()
    {
        foreach (var scale in new[] { .72, 1, 1.65 })
        foreach (uint dpi in new uint[] { 96, 144, 168, 192 })
        {
            var work = new DesktopCardWorkArea(new(-3840, -600, 3840, 2060), dpi, dpi);
            var spec = DesktopCardLayoutPolicy.Resolve(AFMediaBar.Classes.Settings.DesktopCardStyle.Turntable,
                scale, lyricsVisible: true, hideArtwork: false);
            double diameter = 29 / scale;
            var last = CapsuleCardGesture.Pose(0, diameter / 2);
            for (int distance = 17; distance <= 480; ++distance)
            {
                var t = CapsuleCardGesture.PullPhase(distance, scale);
                var pose = CapsuleCardGesture.Pose(t, diameter / 2);
                Assert.IsTrue(pose.Aperture.Contains(last.Aperture), $"scale={scale}, distance={distance}");
                Assert.IsTrue((pose.Aperture.Width - last.Aperture.Width) * scale < 2.8);
                Assert.IsTrue(pose.LeftCorner + pose.RightCorner <= pose.Aperture.Width + 1e-8);
                Assert.IsTrue(2 * Math.Max(pose.LeftCorner, pose.RightCorner) <= pose.Aperture.Height + 1e-8);
                int y = work.Bounds.Bottom - (int)Math.Round(distance * dpi / 96d);
                var origin = CapsuleCardGesture.PlaceDeck(new(-2000, y), work, spec, pose.Aperture, t);
                double spindle = origin.Y + (spec.ShadowMarginTop + DesktopCardLayoutPolicy.SpindleY * scale) * dpi / 96d;
                Assert.AreEqual(y, spindle, 1.1, $"scale={scale}, dpi={dpi}, distance={distance}");
                last = pose;
            }
            Assert.AreEqual(DesktopCardLayoutPolicy.DeckWidth, last.Aperture.Width, 1e-8);
        }
        var middle = CapsuleCardGesture.Pose(CapsuleCardGesture.PullPhase(156));
        Assert.IsTrue(middle.Aperture.Width is > 280 and < 320 && middle.Words == 0);
    }

    [TestMethod]
    public void Bug549_HandleStopsAndReversesWithoutCoastingPastTheHand()
    {
        foreach (double hz in new[] { 30d, 60d, 144d })
        foreach (double incoming in new[] { -3.9, 3.9 })
        foreach (double goal in new[] { .47, .5, .53 })
        {
            double speed = incoming, phase = .5;
            for (int i = 0; i < hz / 3; ++i)
            {
                double next = CapsuleCardGesture.FollowPhase(phase, goal, ref speed, 1 / hz);
                Assert.IsTrue(next >= Math.Min(phase, goal) && next <= Math.Max(phase, goal));
                phase = next;
            }
            Assert.AreEqual(goal, phase);
            Assert.AreEqual(0d, speed);
        }
    }

    [TestMethod]
    public void Bug545_ReleaseKeepsGrowingAndSettlesAtFullSize()
    {
        foreach (double start in new[] { 0d, .31, .93, 1d })
        foreach (double slope in new[] { -2d, 0d, .42, 12d })
        {
            Assert.AreEqual(start, CapsuleCardGesture.LandPhase(start, slope, 0));
            double last = start;
            for (int i = 1; i <= 100; ++i)
            {
                double phase = CapsuleCardGesture.LandPhase(start, slope, i / 100d);
                Assert.IsTrue(phase >= last && phase <= 1 && phase - last <= .021);
                last = phase;
            }
            Assert.AreEqual(1d, last, 1e-8);
        }
    }

    [TestMethod]
    public void Bug545_EarlyDropAtEachEdgeKeepsTheMovingDiscInsideTheWindow()
    {
        foreach (double scale in new[] { .72, 1, 1.65 })
        {
            var spec = DesktopCardLayoutPolicy.Resolve(AFMediaBar.Classes.Settings.DesktopCardStyle.Turntable,
                scale, lyricsVisible: true, hideArtwork: false);
            foreach (int x in new[] { -600, 0, 600 })
            foreach (int y in new[] { -360, 0, 360 })
            for (int i = 0; i <= 100; ++i)
            {
                var r = CapsuleCardGesture.Pose(i / 100d).Aperture;
                var offset = CapsuleCardGesture.ConstrainLanding(spec, r, new(x, y));
                double left = spec.ShadowMarginHorizontal + offset.X;
                double top = spec.ShadowMarginTop + offset.Y;
                Assert.IsTrue(left + r.Left * scale >= -1e-8 && top + r.Top * scale >= -1e-8);
                Assert.IsTrue(left + r.Right * scale <= spec.WindowWidth + 1e-8 &&
                    top + r.Bottom * scale <= spec.WindowHeight + 1e-8);
                if (x == 0 && y == 0) Assert.AreEqual(new System.Windows.Vector(), offset);
            }
        }
    }

    [TestMethod]
    public void Bug531_VerticalLiftThenThrowRespectsBrakingAndTheLastStroke()
    {
        var gesture = new TurntableGesture(new(1600, 2110), [Left, Main, Right]);
        gesture.Sample(new(1600, 2110), 0);
        gesture.Sample(new(1610, 730), 320);
        gesture.Sample(new(1850, 717), 395);
        Assert.AreEqual("right", gesture.Target?.deviceId);
        gesture.Sample(new(1842, 716), 409);
        Assert.AreEqual("right", gesture.Target?.deviceId);
        gesture.Sample(new(1834, 716), 423);
        Assert.IsNull(gesture.Target);
        gesture.Sample(new(1630, 728), 472);
        Assert.AreEqual("left", gesture.Target?.deviceId);
        gesture.Sample(new(1630, 728), 608);
        Assert.IsNull(gesture.Target);
        Assert.AreEqual("Turntable.Keep", gesture.Hint);
    }

    [TestMethod]
    public void Bug531_TopTargetToleratesSmallReversalsAndRequiresReentry()
    {
        var gesture = new TurntableGesture(new(1700, 2130), [Main]);
        gesture.Sample(new(1650, 32), 200);
        Assert.IsNull(gesture.Target);
        gesture.Sample(new(1650, 26), 240);
        Assert.AreEqual("Turntable.Here", gesture.Hint);
        gesture.Sample(new(1650, 39), 280);
        Assert.AreEqual("main", gesture.Target?.deviceId);
        gesture.Sample(new(1650, 46), 310);
        Assert.IsNull(gesture.Target);
        gesture.Sample(new(1650, 39), 350);
        Assert.IsNull(gesture.Target);
    }

    [TestMethod]
    public void Bug531_ReversePullRetracesTheRecordWithoutClippingOrEarlyLanding()
    {
        var last = CapsuleCardGesture.Pose(0, 13);
        Assert.AreEqual(13d, last.Label);
        Assert.AreEqual(last.Label, last.Radius);
        Assert.AreEqual(1d, CapsuleCardGesture.Inspect(last, 0, true).Clearance);
        const double x = DesktopCardLayoutPolicy.SpindleX, y = DesktopCardLayoutPolicy.SpindleY;
        for (int distance = 0; distance <= 310; ++distance)
        {
            var pose = CapsuleCardGesture.Pose(CapsuleCardGesture.PullPhase(distance), 13);
            Assert.IsTrue(pose.Aperture.Contains(last.Aperture), $"distance {distance}");
            Assert.IsTrue(pose.Label <= pose.Radius);
            Assert.IsTrue(pose.Aperture.Contains(new System.Windows.Rect(x - pose.Radius, y - pose.Radius,
                pose.Radius * 2, pose.Radius * 2)));
            Assert.IsTrue(pose.Controls <= pose.Words);
            var folded = CapsuleCardGesture.Inspect(pose, 0, true);
            Assert.AreEqual(0d, folded.Arm);
            Assert.AreEqual(0d, folded.Travel);
            last = pose;
        }
        Assert.AreEqual(1d, last.Controls);
        Assert.AreEqual(0d, CapsuleCardGesture.Inspect(last, 1, true).Clearance);
        Assert.AreEqual(DesktopCardLayoutPolicy.DeckWidth, last.Aperture.Width);
        Assert.AreEqual(DesktopCardLayoutPolicy.DeckHeight, last.Aperture.Height);
        Assert.AreEqual(13d, CapsuleCardGesture.Pose(CapsuleCardGesture.PullPhase(10), 13).Radius);
    }

    [TestMethod]
    [DataRow(96, .72)]
    [DataRow(168, 1d)]
    [DataRow(192, 1.65)]
    public void Bug531_SpindleStaysUnderGripAndReleaseFitsOnNegativeDisplays(int dpi, double scale)
    {
        var work = new DesktopCardWorkArea(new(-3840, -600, 3840, 2060), (uint)dpi, (uint)dpi);
        var spec = DesktopCardLayoutPolicy.Resolve(AFMediaBar.Classes.Settings.DesktopCardStyle.Turntable,
            scale, lyricsVisible: true, hideArtwork: false);
        var steady = new System.Drawing.Point(-2200, 400);
        var edge = new System.Drawing.Point(-1, 1459);
        var start = CapsuleCardGesture.PlaceDeck(steady, work, spec, CapsuleCardGesture.Pose(0).Aperture, 0);
        Assert.AreEqual(steady.X, start.X + (spec.ShadowMarginHorizontal + DesktopCardLayoutPolicy.SpindleX * spec.ScaleFactor) * dpi / 96, .501);
        Assert.AreEqual(steady.Y, start.Y + (spec.ShadowMarginTop + DesktopCardLayoutPolicy.SpindleY * spec.ScaleFactor) * dpi / 96, .501);
        for (int i = 0; i <= 100; i++)
        {
            var phase = i / 100d;
            var aperture = CapsuleCardGesture.Pose(phase).Aperture;
            Assert.AreEqual(start, CapsuleCardGesture.PlaceDeck(steady, work, spec, aperture, phase));
            var drop = CapsuleCardGesture.PlaceDeck(edge, work, spec, aperture, 1);
            Assert.AreEqual(work.Bounds.Right, drop.X + (int)Math.Ceiling(spec.WindowWidth * dpi / 96));
            Assert.AreEqual(work.Bounds.Bottom, drop.Y + (int)Math.Ceiling(spec.WindowHeight * dpi / 96));
        }
    }

    [TestMethod]
    public void Bug548_PickupStartsAtTheRealDiscEvenOutsideTheWorkArea()
    {
        foreach (uint dpi in new uint[] { 96, 120, 168, 192 })
        foreach (double scale in new[] { .72, 1, 1.65 })
        {
            var work = new DesktopCardWorkArea(new(-3840, -600, 3840, 2060), dpi, dpi);
            var spec = DesktopCardLayoutPolicy.Resolve(AFMediaBar.Classes.Settings.DesktopCardStyle.Turntable,
                scale, lyricsVisible: true, hideArtwork: false);
            var center = new System.Windows.Point(-1332.7, 1493.1);
            var pos = CapsuleCardGesture.SpindleOrigin(center, work, spec);
            Assert.AreEqual(center.X, pos.X + (spec.ShadowMarginHorizontal + DesktopCardLayoutPolicy.SpindleX * spec.ScaleFactor) * dpi / 96, .501);
            Assert.AreEqual(center.Y, pos.Y + (spec.ShadowMarginTop + DesktopCardLayoutPolicy.SpindleY * spec.ScaleFactor) * dpi / 96, .501);
        }
    }

    [TestMethod]
    public void TopFollowsDestinationDpiAndDisarmsWhenBackedAway()
    {
        var gesture = new TurntableGesture(new(800, 2120), [Main, Left]);
        gesture.Sample(new(-300, -125), 300);
        Assert.AreEqual("left", gesture.Target?.deviceId);
        Assert.AreEqual("Turntable.Here", gesture.Hint);
        gesture.Sample(new(-300, -110), 350);
        Assert.IsNull(gesture.Target);
        gesture.Sample(new(820, 25), 510);
        Assert.AreEqual("main", gesture.Target?.deviceId);
        gesture.Sample(new(820, 110), 550);
        Assert.IsNull(gesture.Target);
    }

    [TestMethod]
    public void Bug583_PauseAtSharedEdgeAfterLongVerticalCapsulePullOpensTheOtherScreen()
    {
        var portrait = new Screen { monitorArea = new(-1080, 363, 1080, 1920), dpiX = 96, dpiY = 96, deviceId = "portrait" };
        foreach (int x in new[] { 38, 0, -1, -25 })
        {
            var route = new TurntableGesture(new(308, 2110), [portrait, Main]) { FromCapsule = true };
            route.Sample(new(308, 2110), 0);
            route.Sample(new(740, 1040), 1000);
            route.Sample(new(x, 1040), 2600);
            route.Sample(new(x, 1040), 3200);
            Assert.AreEqual("portrait", route.Target?.deviceId, $"x={x}");
            Assert.AreEqual("Turntable.Left", route.Hint);
            route.Sample(new(-120, 1040), 3900);
            Assert.IsNull(route.Target);
        }
        var right = new TurntableGesture(new(3530, 2110), [Main, Right]) { FromCapsule = true };
        right.Sample(new(3802, 1040), 2000);
        Assert.AreEqual("right", right.Target?.deviceId);
        Assert.AreEqual("Turntable.Right", right.Hint);
    }

    [TestMethod]
    public void Bug583_OnlyCapsulesMovingTowardAnAdjacentDisplayUseTheWiderBand()
    {
        var route = new TurntableGesture(new(308, 2110), [Left, Main]) { FromCapsule = true };
        route.Sample(new(38, 1040), 1000); // Below the left monitor.
        Assert.IsNull(route.Target);
        route.Sample(new(100, 640), 2000); // Away from the seam.
        Assert.IsNull(route.Target);
        var vertical = new TurntableGesture(new(45, 2110), [Left, Main]) { FromCapsule = true };
        vertical.Sample(new(38, 640), 1000);
        Assert.IsNull(vertical.Target);
        var deck = new TurntableGesture(new(308, 2110), [Left, Main]);
        deck.Sample(new(38, 640), 1000);
        Assert.IsNull(deck.Target);
        route.Sample(new(38, 640), 3000);
        Assert.AreEqual("left", route.Target?.deviceId);
        route.Sample(new(38, 4), 4000);
        Assert.AreEqual("Turntable.Here", route.Hint);
    }

    [TestMethod]
    public void Bug586_ReturnFromLowerDpiScreenUsesTheReceivingScaleAndRequiresATouchingEdge()
    {
        var portrait = new Screen { monitorArea = new(-1080, 363, 1080, 1920), dpiX = 96, dpiY = 96, deviceId = "portrait" };
        var route = new TurntableGesture(new(-300, 2220), [portrait, Main]) { FromCapsule = true };
        route.Sample(new(38, 1040), 1000);
        Assert.AreEqual("main", route.Target?.deviceId);
        route.Sample(new(48, 1040), 1600);
        Assert.IsNull(route.Target);
        route.Sample(new(15, 300), 2500);
        Assert.IsNull(route.Target);
        var gap = new Screen { monitorArea = new(10, 0, 3840, 2160), dpiX = 168, dpiY = 168, deviceId = "gap" };
        route = new TurntableGesture(new(-300, 2220), [portrait, gap]) { FromCapsule = true };
        route.Sample(new(12, 1040), 1000);
        Assert.IsNull(route.Target);
        // Existing horizontal throws still work when display edges do not meet.
        route.Sample(new(-310, 880), 2000);
        route.Sample(new(-100, 880), 2060);
        Assert.AreEqual("gap", route.Target?.deviceId);
    }

    [TestMethod]
    public void HorizontalMomentumExpiresAndSlowPlacementSurvivesASeam()
    {
        var gesture = new TurntableGesture(new(1700, 600), [Left, Main, Right]);
        gesture.Sample(new(1700, 600), 0);
        gesture.Sample(new(1920, 613), 80);
        Assert.AreEqual("right", gesture.Target?.deviceId);
        gesture.Sample(new(1920, 613), 225);
        Assert.IsNull(gesture.Target);
        gesture.Sample(new(1600, 621), 300);
        Assert.AreEqual("left", gesture.Target?.deviceId);
        gesture.Sample(new(-3, 610), 3000);
        Assert.AreEqual("left", gesture.Target?.deviceId);
        gesture.Sample(new(-200, 610), 4000);
        Assert.IsNull(gesture.Target);
        Assert.AreEqual("Turntable.Keep", gesture.Hint);
    }

    [TestMethod]
    public void NoImplicitFlightWhenStationaryOrWithoutASideScreen()
    {
        var above = new Screen { monitorArea = new(0,-1080,1920,1080), deviceId = "above" };
        var gesture = new TurntableGesture(new(3200, 2000), [Main, above]);
        gesture.Sample(new(3200, 2000), 0);
        gesture.Sample(new(3839, 2020), 60);
        Assert.IsNull(gesture.Target);
        gesture.Sample(new(2100, 1100), 8000);
        Assert.IsNull(gesture.Target);
        var edge = new TurntableGesture(new(212, 10), [Main, Left]);
        edge.Sample(new(212, 5), 3000);
        Assert.IsNull(edge.Target);
    }

    [TestMethod]
    public void Bug527_PausedDeckStartsAtTheCurrentLyricWithoutWaitingForATimer()
    {
        var now = DateTimeOffset.UtcNow;
        var paused = AFMediaBar.Classes.Models.MediaSnapshot.Disconnected with
        {
            IsConnected = true, CanSeek = true, IsPlaying = false, Position = 51.35,
            Duration = 214.8, TimelineUpdatedAt = now.AddMinutes(-3), Title = "Je Veux"
        };
        var state = new AFMediaBar.Classes.Services.PanelSeekConfirmation();
        Assert.AreEqual(51.35, state.Peek(paused, now).Position, .01);
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Windows/DesktopMusicCardWindow.Turntable.cs")));
        StringAssert.Contains(source, "_deck.UpdatePlayback(_seekConfirmation.Peek(_snapshot,");
    }

    [TestMethod]
    public void Bug527_CaptionAndTransportHaveSeparateSpaceAtEveryDeskScale()
    {
        foreach (var scale in new[] { .72, 1, 1.25, 1.65 })
        {
            var deck = DesktopCardLayoutPolicy.Resolve(
                AFMediaBar.Classes.Settings.DesktopCardStyle.Turntable, scale, lyricsVisible: true, hideArtwork: false);
            Assert.AreEqual(DesktopCardLayoutPolicy.DeckWidth, deck.BaseWidth);
            Assert.AreEqual(DesktopCardLayoutPolicy.DeckHeight, deck.BaseHeight);
            double seat = DesktopCardLayoutPolicy.PlatterRadius + DesktopCardLayoutPolicy.PlatterLip;
            Assert.IsTrue(DesktopCardLayoutPolicy.DeckStatusY + 10 < DesktopCardLayoutPolicy.SpindleY - seat);
            Assert.IsTrue(DesktopCardLayoutPolicy.SpindleY + seat <= DesktopCardLayoutPolicy.CreditY - 18);
            Assert.IsTrue(DesktopCardLayoutPolicy.CreditY + 18 < deck.BaseHeight);
            Assert.IsTrue(DesktopCardLayoutPolicy.FitToWorkArea(deck, 520, 330).WindowHeight <= 330.1);
        }
    }

    [TestMethod]
    public void Bug550_LongCreditsClearTheVerseWithoutMovingTheReadingLine()
    {
        Assert.AreEqual(DesktopCardLayoutPolicy.DeckHeight / 2, DesktopCardLayoutPolicy.SpindleY);
        foreach (double width in new[] { 22, 95, 201, 236, 374, DesktopCardLayoutPolicy.CreditWidth })
        {
            double left = DesktopCardLayoutPolicy.CreditLeft(width);
            Assert.IsTrue(left >= DesktopCardLayoutPolicy.CreditMargin);
            Assert.IsTrue(left + width <= DesktopCardLayoutPolicy.DeckWidth - DesktopCardLayoutPolicy.CreditMargin);
            if (width <= 200)
                Assert.AreEqual(DesktopCardLayoutPolicy.SpindleX, left + width / 2);
        }
    }

    [TestMethod]
    public void Bug551_LinesPassTheSpindleWithoutTouchingEachOtherOrTheInscription()
    {
        Assert.AreEqual(0d, DesktopCardLayoutPolicy.LyricOffset(0));
        for (int frame = 0; frame <= 100; frame++)
        {
            double previousBottom = 35;
            for (int i = -3; i <= 2; i++)
            {
                double row = i + frame / 100d;
                if (Math.Abs(row) >= DesktopCardLayoutPolicy.VerseFadeEnd) continue;
                double center = DesktopCardLayoutPolicy.SpindleY + DesktopCardLayoutPolicy.LyricOffset(row);
                double half = Math.Abs(row) < 1 ? 21 : 16;
                Assert.IsTrue(center - half >= previousBottom);
                previousBottom = center + half;
            }
            Assert.IsTrue(previousBottom < DesktopCardLayoutPolicy.CreditY - 18);
        }
    }

    [TestMethod]
    public void Bug552_ReversingTheArmCannotDropTheNeedleOntoTheCover()
    {
        var deck = CapsuleCardGesture.Pose(1);
        double inner = TurntableArm.Inner * DesktopCardLayoutPolicy.PlatterRadius / 150;
        double label = deck.Label;
        Assert.IsTrue(label >= deck.Radius * .82);
        for (int frame = 0; frame <= 200; frame++)
        {
            double t = frame / 200d;
            var pose = CapsuleCardGesture.Inspect(deck, t, true);
            Assert.IsTrue(pose.Label <= label && pose.Label > 0);
            Assert.IsTrue(pose.Travel <= pose.Arm && pose.Arm <= pose.Hardware);
            if (pose.Clearance < 1)
            {
                Assert.AreEqual(1d, pose.Travel);
                Assert.IsTrue(pose.Label + 5 < inner);
            }
            Assert.IsTrue(CapsuleCardGesture.Inspect(deck, t, false).Label < inner);
            label = pose.Label;
        }
    }

    [TestMethod]
    public void Bug552_AlbumKeepsItsHandoffOrientationAndLandsUpright()
    {
        foreach (double start in new[] { -725d, -90, 0, 18, 62, 205, 359, 934 })
        {
            var first = CapsuleCardGesture.SettleCover(start, 0);
            Assert.AreEqual(0, Math.IEEERemainder(first - start, 360), .0001);
            double distance = Math.Abs(first);
            for (int i = 1; i <= 100; i++)
            {
                var angle = Math.Abs(CapsuleCardGesture.SettleCover(start, i / 100d));
                Assert.IsTrue(angle <= distance);
                distance = angle;
            }
            Assert.AreEqual(0d, distance);
        }
    }

    [TestMethod]
    public void StylusFollowsOneArcAndStaysClearOfTheLabel()
    {
        double previous = TurntableArm.Rest;
        for (int i = 0; i <= 1000; i++)
        {
            var ratio = i / 1000d;
            var angle = TurntableArm.Angle(ratio);
            Assert.IsTrue(angle > previous);
            Assert.AreEqual(ratio, TurntableArm.Progress(angle), 1e-10);
            Assert.AreEqual(TurntableArm.Radius(ratio), TurntableArm.RadiusAt(angle), 1e-9);
            previous = angle;
        }
        Assert.IsTrue(TurntableArm.RadiusAt(TurntableArm.Rest) > 150);
        Assert.AreEqual(.02, TurntableArm.Delta(-Math.PI + .01, Math.PI - .01), 1e-10);
    }
}
