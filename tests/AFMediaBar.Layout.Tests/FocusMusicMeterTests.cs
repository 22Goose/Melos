using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证星尘的节拍、段落和停播处理。 / Checks stardust transients, sustained lifts and playback boundaries.</summary>
[TestClass]
public sealed class FocusMusicMeterTests
{
    private static readonly MusicBandSample Verse = new(.05, .009, .04, .003);
    private static readonly MusicBandSample Kick = new(.18, .16, .035, .005);

    [TestMethod]
    public void KicksDriveMotionWithoutTurningOneBeatIntoAChorus()
    {
        var meter = new FocusMusicMeter();
        for (int i = 0; i < 90; i++) meter.Advance(1, i * 33, true, Verse);
        var hit = meter.Advance(1, 90 * 33, true, Kick);
        Assert.IsTrue(hit.Kick > .65 && hit.Lift < .1);
        for (int i = 91; i < 120; i++) meter.Advance(1, i * 33, true, Verse);
        var bright = meter.Advance(1, 120 * 33, true, new(.12, .004, .01, .105));
        Assert.IsTrue(bright.Spark > .75 && bright.Kick < .1 && bright.Lift < .1);
    }

    [TestMethod]
    public void SustainedLiftIsRelativeAndDoesNotFollowTheNextTrackOrResume()
    {
        var meter = new FocusMusicMeter();
        for (int i = 0; i < 125; i++) meter.Advance(1, i * 33, true, Verse);
        for (int i = 125; i < 240; i++) meter.Advance(1, i * 33, true, Kick);
        var peak = meter.Advance(1, 240 * 33, true, Kick);
        Assert.IsTrue(peak.Lift > .85);
        Assert.AreEqual(default(FocusPulse), meter.Advance(2, 241 * 33, false, default));
        Assert.AreEqual(0d, meter.Advance(2, 242 * 33, true, Kick).Lift);
        Assert.AreEqual(default(FocusPulse), meter.Advance(2, 12000, true, default));
    }

    [TestMethod]
    public void ASoftOpeningDoesNotBoostTheWholeVerse()
    {
        var meter = new FocusMusicMeter();
        meter.Advance(1, 0, true, new(.001, 0, 0, 0));
        for (int i = 1; i < 220; i++)
            Assert.IsTrue(meter.Advance(1, i * 33, true, Verse).Lift < .02);
    }

    [TestMethod]
    public void MissingOrInvalidInputReturnsToNeutral()
    {
        var meter = new FocusMusicMeter();
        meter.Advance(1, 0, true, Kick);
        for (int i = 1; i < 70; i++) meter.Advance(1, i * 33, false, default);
        Assert.AreEqual(default(FocusPulse), meter.Advance(1, 70 * 33, true, new(double.NaN, -1, double.NaN, double.PositiveInfinity)));
    }
}
