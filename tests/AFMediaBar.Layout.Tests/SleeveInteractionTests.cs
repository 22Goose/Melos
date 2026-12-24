using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using AFMediaBar.Classes.Services;
using Pixel = System.Drawing.Point;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class SleeveInteractionTests
{
    [TestMethod]
    public void ExistingProfilesStayPassThroughByDefault()
    {
        var settings = TaskbarExperienceSettings.Default;
        Assert.IsFalse(settings.FullscreenCapsuleEnabled);
        Assert.IsFalse(settings.FullscreenCapsuleClickable);
        Assert.IsFalse(settings.TaskbarCornerEnabled);
        var opts = (settings with { FullscreenCapsuleClickable = true, TaskbarCornerEnabled = true }).Normalize();
        Assert.IsTrue(opts.FullscreenCapsuleClickable && opts.TaskbarCornerEnabled);
        Assert.IsFalse(opts.FullscreenCapsuleEnabled);
        Assert.IsTrue((settings with { FullscreenCapsuleEnabled=true }).Normalize().FullscreenCapsuleEnabled);
    }

    [TestMethod]
    [DataRow(TaskbarEdge.Bottom,1,-10)]
    [DataRow(TaskbarEdge.Top,1,10)]
    [DataRow(TaskbarEdge.Left,10,1)]
    [DataRow(TaskbarEdge.Right,-10,1)]
    public void PullOnlyWinsOnTheInwardAxis(TaskbarEdge edge,int dx,int dy)
    {
        var origin = new Pixel(-300,600);
        bool Pull(int x,int y) => GameCapsuleGesture.ResolvePress(origin,new(origin.X+x,origin.Y+y),edge,1.75,0)
            == GameCapsuleGesture.PressIntent.Lift;
        Assert.IsTrue(Pull(dx,dy));
        Assert.IsFalse(Pull(-dx,-dy));
        Assert.IsFalse(Pull(dy,dx));
        Assert.IsFalse(Pull(dx/2,dy/2));
        Assert.IsFalse(Pull(0,0));
    }

    [TestMethod]
    [TestCategory("BUG-700")]
    [DataRow(TaskbarEdge.Bottom, 0, -1)]
    [DataRow(TaskbarEdge.Top, 0, 1)]
    [DataRow(TaskbarEdge.Left, 1, 0)]
    [DataRow(TaskbarEdge.Right, -1, 0)]
    public void Bug700_EarlyDiagonalAndLateJitterDoNotStealPickup(TaskbarEdge edge, int x, int y)
    {
        var origin = new Pixel(-1100, 800);
        foreach (double dpi in new[] { 1, 1.25, 1.75, 2 })
        {
            GameCapsuleGesture.PressIntent Motion(int along, int inward, long ms) =>
                GameCapsuleGesture.ResolvePress(origin, new Pixel(
                    origin.X + (int)Math.Round((x * inward + y * along) * dpi),
                    origin.Y + (int)Math.Round((y * inward + x * along) * dpi)), edge, dpi, ms);
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Wait, Motion(0, 0, 349));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Wait, Motion(5, 3, 32));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Lift, Motion(6, 6, 34));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Release, Motion(4, 0, 30));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Release, Motion(16, 2, 290));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Release, Motion(0, -12, 80));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Wait, Motion(6, 0, 180));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Lift, Motion(6, 4, 190));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Lift, Motion(6, 0, 350));
            Assert.AreEqual(GameCapsuleGesture.PressIntent.Lift, Motion(35, 22, 399));
        }
    }

    [TestMethod]
    public void OverlayStaysInsideNegativeOriginDisplay()
    {
        var rect = new System.Windows.Rect(-2560,-300,2560,1440);
        Assert.AreEqual(new Pixel(-2545,-285),GameCapsuleGesture.Constrain(new(-3000,-440),rect,510,54,1.5));
        Assert.AreEqual(new Pixel(-525,1071),GameCapsuleGesture.Constrain(new(2000,1200),rect,510,54,1.5));
    }

    [TestMethod]
    [TestCategory("BUG-696")]
    public void Bug696_FullscreenCornerSurvivesSettingsRoundTripAndMonitorChanges()
    {
        var old = TaskbarExperienceSettings.Default;
        var screen = new System.Windows.Rect(-2560, -300, 2560, 1440);
        Assert.IsNull(old.FullscreenPosition);
        Assert.AreEqual(new Pixel(-1535, 1020), GameCapsuleGesture.Restore(null, screen, 510, 54, 1.5));
        var corner = GameCapsuleGesture.Remember(new(-2545, 1071), screen, 510, 54, 1.5, null);
        Assert.AreEqual(new FullscreenCapsulePosition(0, 1), corner);
        var json = System.Text.Json.JsonSerializer.Serialize(old with { FullscreenPosition = corner });
        var saved = System.Text.Json.JsonSerializer.Deserialize<TaskbarExperienceSettings>(json).Normalize();
        Assert.AreEqual(new Pixel(20, 984), GameCapsuleGesture.Restore(saved.FullscreenPosition,
            new(0, 0, 1920, 1080), 772, 76, 2));
        var other = new System.Windows.Rect(1920, 0, 1280, 800);
        Assert.AreEqual(new Pixel(2663, 738), GameCapsuleGesture.Restore(new(1, 1), other, 525, 50, 1.25));
        var start = new Pixel(2222, 425);
        var ratio = GameCapsuleGesture.Remember(start, other, 525, 50, 1.25, null);
        Assert.AreEqual(start, GameCapsuleGesture.Restore(ratio, other, 525, 50, 1.25));
        var narrow = new System.Windows.Rect(0, 0, 480, 1000);
        var retained = GameCapsuleGesture.Remember(new(20, 500), narrow, 440, 80, 2, corner);
        Assert.AreEqual(0d, retained.X);
        Assert.AreEqual(new Pixel(20, 500), GameCapsuleGesture.Restore(retained, narrow, 440, 80, 2));
        Assert.IsNull((old with { FullscreenPosition = new(double.NaN, 1) }).Normalize().FullscreenPosition);
        Assert.IsNull((old with { FullscreenPosition = new(1, -1) }).Normalize().FullscreenPosition);
    }

    [TestMethod]
    public void RailProjectsOrthogonallyClampingBothEnds()
    {
        Assert.AreEqual(0,SleeveCue.Ratio(new(300,0)),1e-9);
        Assert.AreEqual(.5,SleeveCue.Ratio(new(225,156.5)),1e-9);
        Assert.AreEqual(1,SleeveCue.Ratio(new(100,291)),1e-9);
    }

    [TestMethod]
    public void RimSelectsRelativeToPressAndAllowsUndoWithoutSeeking()
    {
        LyricLine[] lines = [new(4,7,"一"),new(7,19,"二"),new(19,23,"三")];
        const double step = Math.PI/3;
        Assert.IsNull(SleeveCue.SelectLine(lines,10,.2*step,25));
        Assert.AreEqual(19d,SleeveCue.SelectLine(lines,10,step,25));
        Assert.AreEqual(4d,SleeveCue.SelectLine(lines,10,-step,25));
        Assert.IsNull(SleeveCue.SelectLine(lines,10,0,25));
        Assert.IsNull(SleeveCue.SelectLine(lines,1,-step,25));
        Assert.IsNull(SleeveCue.SelectLine(lines,22,step,25));
        Assert.AreEqual(4d,SleeveCue.SelectLine(lines,1,step,25));
    }
}
