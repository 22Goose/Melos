using System.Text.Json;
using System.Windows;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleGuideTests
{
    [TestMethod]
    public void LiftRespectsHoldThresholdAndReleasesBeforeTheNextChapter()
    {
        var before = CapsuleGuideTimeline.Sample(420 + CapsuleCardGesture.HoldMs, 0, false);
        Assert.AreEqual(1d, before.Pressure);
        Assert.AreEqual(0d, before.Travel);
        var landed = CapsuleGuideTimeline.Sample(2600, 0, false);
        Assert.AreEqual(1d, landed.Travel);
        Assert.AreEqual(0d, landed.Pressure);
        Assert.AreEqual(CapsuleLesson.Lift, landed.Lesson);
        var waiting = CapsuleGuideTimeline.Sample(5300, 0, false);
        Assert.AreEqual(CapsuleLesson.Focus, waiting.Lesson);
        Assert.AreEqual(1d, waiting.Travel);
        Assert.AreEqual(1d, waiting.Pressure);
        Assert.AreEqual(0d, waiting.Reveal);
    }

    [TestMethod]
    public void HoldRelaxesBeforeLiftAndAlbumKeepsTurningAcrossTheHandoff()
    {
        var squeeze = CapsuleGuideTimeline.Sample(765, 0, false);
        var carry = CapsuleGuideTimeline.Sample(1000, 0, false);
        Assert.IsTrue(squeeze.Squeeze > carry.Squeeze && carry.Squeeze > 0);
        Assert.AreEqual(0d, carry.Travel);
        Assert.AreEqual(0d, CapsuleGuideTimeline.Sample(2600, 0, false).Squeeze);
        var before = CapsuleGuideTimeline.Sample(CapsuleGuideTimeline.LiftMs - 1, 0, false);
        var after = CapsuleGuideTimeline.Sample(CapsuleGuideTimeline.LiftMs, 0, false);
        Assert.IsTrue(after.Angle > before.Angle && after.Angle - before.Angle < 1);
        Assert.AreEqual(1d, before.Travel);
        Assert.AreEqual(0d, after.Travel);
        Assert.AreEqual(1d, CapsuleGuideTimeline.Sample(6100, 0, false).Reveal);
    }

    [TestMethod]
    public void FlickAcceleratesUntilReleaseThenFliesHandsFree()
    {
        double start = CapsuleGuideTimeline.LiftMs + CapsuleGuideTimeline.FocusMs;
        CapsuleGuideFrame Sample(double t) => CapsuleGuideTimeline.Sample(start + t, 1, false);
        Assert.IsTrue(Sample(1040).Travel - Sample(940).Travel > Sample(940).Travel - Sample(840).Travel);
        Assert.AreEqual(0d, Sample(1040).Reveal);
        Assert.AreEqual(0d, Sample(1300).Pressure);
        Assert.IsTrue(Sample(1300).Reveal is > 0 and < 1);
        Assert.AreEqual(1d, Sample(1850).Reveal);
    }

    [TestMethod]
    public void OnlyHorizontalDisplaysWithRealOverlapGetAnExtraLesson()
    {
        var here = new Rect(-1920, 0, 1920, 1080);
        var above = new MonitorUtil.MonitorInfo { monitorArea = new(-1920,-1080,1920,1080) };
        var left = new MonitorUtil.MonitorInfo { monitorArea = new(-3840,-900,1920,1080) };
        var right = new MonitorUtil.MonitorInfo { monitorArea = new(0,300,1280,800) };
        Assert.AreEqual(0, CapsuleGuideTimeline.Neighbor(here, [above]));
        Assert.AreEqual(-1, CapsuleGuideTimeline.Neighbor(here, [above,left]));
        Assert.AreEqual(1, CapsuleGuideTimeline.Neighbor(here, [left,right]));
        Assert.AreEqual(CapsuleLesson.Throw, CapsuleGuideTimeline.Sample(7500, -1, false).Lesson);
        Assert.AreEqual(CapsuleLesson.Dock, CapsuleGuideTimeline.Sample(7500, 0, false).Lesson);
    }

    [TestMethod]
    public void EveryRouteEndsWithDockAndStopsEvenAfterAStall()
    {
        foreach (int side in new[] {-1,0,1})
        {
            var prev = CapsuleGuideTimeline.Sample(0,side,false);
            for (int t = 0; t < CapsuleGuideTimeline.Duration(side); t += 16)
            {
                var f = CapsuleGuideTimeline.Sample(t,side,false);
                Assert.IsTrue(f.Index >= prev.Index && (f.Index > prev.Index || f.Travel >= prev.Travel));
                Assert.IsTrue(f.Opacity is >= 0 and <= 1 && f.Fraction is >= 0 and <= 1);
                prev = f;
            }
            var done = CapsuleGuideTimeline.Sample(60000,side,false);
            Assert.AreEqual(CapsuleLesson.Dock,done.Lesson);
            Assert.AreEqual(0d,done.Opacity);
            Assert.AreEqual(1d,done.Travel);
        }
    }

    [TestMethod]
    public void ReducedMotionDoesNotAnimateBetweenInstructions()
    {
        Assert.AreEqual(CapsuleGuideTimeline.Sample(30,0,true), CapsuleGuideTimeline.Sample(3000,0,true));
        Assert.AreNotEqual(CapsuleGuideTimeline.Sample(3000,0,true), CapsuleGuideTimeline.Sample(6000,0,true));
    }

    [TestMethod]
    public void UpgradingFromAnOlderProfileTeachesOnceWithoutAffectingUpdateReminders()
    {
        var prior = UpdateSettings.Default with { LastSeenVersion = "2.0.10", AutoCheckEnabled = false };
        string old = JsonSerializer.Serialize(prior);
        Assert.IsFalse(old.Contains("CapsulePullGuideSeen", StringComparison.Ordinal));
        var loaded = JsonSerializer.Deserialize<UpdateSettings>(old)!;
        Assert.IsFalse(loaded.CapsulePullGuideSeen);
        var next = loaded with { CapsulePullGuideSeen = true };
        var saved = JsonSerializer.Deserialize<UpdateSettings>(JsonSerializer.Serialize(next))!.Normalize();
        Assert.IsTrue(saved.CapsulePullGuideSeen);
        Assert.AreEqual("2.0.10", saved.LastSeenVersion);
        Assert.IsFalse(saved.AutoCheckEnabled);
    }
}
