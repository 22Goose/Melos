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
        bool Pull(int x,int y) => GameCapsuleGesture.IsPull(origin,new(origin.X+x,origin.Y+y),edge,1.75);
        Assert.IsTrue(Pull(dx,dy));
        Assert.IsFalse(Pull(-dx,-dy));
        Assert.IsFalse(Pull(dy,dx));
        Assert.IsFalse(Pull(dx/2,dy/2));
        Assert.IsFalse(Pull(0,0));
    }

    [TestMethod]
    public void OverlayStaysInsideNegativeOriginDisplay()
    {
        var rect = new System.Windows.Rect(-2560,-300,2560,1440);
        Assert.AreEqual(new Pixel(-2545,-285),GameCapsuleGesture.Constrain(new(-3000,-440),rect,510,54,1.5));
        Assert.AreEqual(new Pixel(-525,1071),GameCapsuleGesture.Constrain(new(2000,1200),rect,510,54,1.5));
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
