using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleBackgroundAndLyricMotionTests
{
    [TestMethod]
    [DataRow(75, 60)]
    [DataRow(90, 60)]
    [DataRow(144, 60)]
    [DataRow(240, 60)]
    [DataRow(60, 45)]
    [DataRow(144, 30)]
    public void Bug684_LyricFramesKeepTheBudgetAcrossFractionalDisplayRates(int refresh, int rate)
    {
        var clock = new TaskbarFullPanelWindow.LyricFrameClock();
        long second = System.Diagnostics.Stopwatch.Frequency;
        int shown = 0, last = -1;
        for (int i = 0; i < 2 * refresh; i++)
        {
            long now = second * i / refresh;
            if (!clock.Take(now, rate)) continue;
            if (last >= 0)
                Assert.IsTrue(i - last <= (int)Math.Ceiling((double)refresh / rate));
            shown++;
            last = i;
        }
        Assert.AreEqual(rate * 2, shown);
        Assert.IsTrue(clock.Take(10 * second, rate));
        Assert.IsFalse(clock.Take(10 * second + 1, rate), "No catch-up burst after suspension.");
        Assert.IsTrue(clock.Take(11 * second, 45));
        Assert.IsTrue(clock.Take(11 * second + second / 60, 60), "A new glide must not inherit the sweep deadline.");
    }

    [TestMethod]
    [DataRow(50.0, 109.0)]
    [DataRow(-46.0, 15.0)]
    public void Bug684_ActiveBilingualPairFitsFromTheFirstFrame(double distance, double preview)
    {
        var start = TaskbarFullPanelWindow.FlatActiveRow(distance, 62, 45, preview, 31, 124);
        for (int i = 0; i <= 30; i++)
        {
            double remaining = 1 - TaskbarFullPanelWindow.FlatScrollProgress(i / 30d);
            double center = 62 + start.Offset * remaining;
            double half = 22.5 * (1 - (1 - start.Scale) * remaining);
            Assert.IsTrue(center - half >= -0.001 && center + half <= 124.001);
        }
        Assert.AreEqual((40.5, 1d), TaskbarFullPanelWindow.FlatActiveRow(40.5, 62, 27, 102.5, 20, 124));
    }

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
