using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleBackgroundAndLyricMotionTests
{
    [TestMethod]
    [DataRow(40.0)]
    [DataRow(50.6)]
    [DataRow(-46.0)]
    public void Bug638_FlatLyricsGlideOneRowWithoutOvershootOrAClippedIncomingTranslation(double pitch)
    {
        double previous = 0, opacity = 0;
        for (int frame = 0; frame <= 80; frame++)
        {
            double t = frame / 80d;
            double progress = TaskbarFullPanelWindow.FlatScrollProgress(t);
            Assert.IsTrue(progress >= previous && progress <= 1);
            Assert.IsTrue(progress - previous < .025);
            double distance = pitch * (1 - progress);
            var entry = TaskbarFullPanelWindow.FlatRowEntry(distance);
            Assert.IsTrue(Math.Abs(entry.Offset) <= 4 && entry.Offset * pitch >= 0);
            Assert.IsTrue(entry.Opacity >= opacity && entry.Opacity <= 1);
            if (Math.Abs(distance) >= 10) Assert.AreEqual(0, entry.Opacity);
            previous = progress;
            opacity = entry.Opacity;
        }
        Assert.AreEqual(1, previous);
        Assert.AreEqual(1, opacity);
        Assert.AreEqual(0, TaskbarFullPanelWindow.FlatScrollProgress(-1));
        Assert.AreEqual(1, TaskbarFullPanelWindow.FlatScrollProgress(1.1));
    }

    [TestMethod]
    public void CapsuleBackgroundModeDefaultsToTransparentAndNormalizesInvalidValues()
    {
        var defaults = TaskbarExperienceSettings.Default;
        Assert.AreEqual(CapsuleBackgroundMode.Transparent, defaults.CapsuleBackgroundMode);

        var albumMode = (defaults with { CapsuleBackgroundMode = CapsuleBackgroundMode.AlbumColor }).Normalize();
        Assert.AreEqual(CapsuleBackgroundMode.AlbumColor, albumMode.CapsuleBackgroundMode);

        var invalid = (defaults with { CapsuleBackgroundMode = (CapsuleBackgroundMode)999 }).Normalize();
        Assert.AreEqual(CapsuleBackgroundMode.Transparent, invalid.CapsuleBackgroundMode);
    }

    [TestMethod]
    public void LyricSpringProgressHitsExactEndpointsWithControlledBuoyantOvershoot()
    {
        Assert.AreEqual(0.0, TaskbarFullPanelWindow.EvaluateLyricSpringProgress(0.0), 1e-9);
        Assert.AreEqual(0.0, TaskbarFullPanelWindow.EvaluateLyricSpringProgress(-0.2), 1e-9);
        Assert.AreEqual(1.0, TaskbarFullPanelWindow.EvaluateLyricSpringProgress(1.0), 1e-9);
        Assert.AreEqual(1.0, TaskbarFullPanelWindow.EvaluateLyricSpringProgress(1.4), 1e-9);

        double peak = 0.0;
        for (int i = 1; i < 100; i++)
        {
            double value = TaskbarFullPanelWindow.EvaluateLyricSpringProgress(i / 100.0);
            Assert.IsTrue(double.IsFinite(value), $"Non-finite spring value at step {i}");
            Assert.IsTrue(value >= 0.0, $"Spring value went negative ({value}) at step {i}");
            if (value > peak) peak = value;
        }

        // Light underdamped spring settles smoothly with a gentle, controlled overshoot (1% - 6%).
        Assert.IsTrue(peak > 1.005 && peak < 1.07, $"Expected gentle buoyant overshoot in (1.005, 1.07), got {peak:F4}");
    }
}
