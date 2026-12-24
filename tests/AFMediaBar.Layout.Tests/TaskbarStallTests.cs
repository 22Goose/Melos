using System.Reflection;
using System.Windows.Media;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Wpf.Ui.Appearance;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class TaskbarStallTests
{
    [STATestMethod]
    public void Bug459_ChangingOnlyTheAlbumAccentDoesNotPublishAnIcon()
    {
        using var service = new AppIconService();
        var theme = typeof(AppIconService).GetMethod("OnApplicationThemeChanged",
            BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action<ApplicationTheme, Color>>(service);
        int changes = 0;
        service.IconChanged += () => changes++;
        theme(ApplicationTheme.Light, Colors.Red);
        changes = 0;
        theme(ApplicationTheme.Light, Colors.Blue);
        theme(ApplicationTheme.Light, Colors.Green);
        Assert.AreEqual(0, changes);
        theme(ApplicationTheme.Dark, Colors.Green);
        Assert.AreEqual(1, changes, "The dark window needs the light icon.");
        theme(ApplicationTheme.Dark, Colors.Blue);
        Assert.AreEqual(1, changes, "An accent change must not republish the icon.");

        // High contrast may share either monochrome icon, depending on the desktop palette.
        int expected = AppIconPolicy.IsDark(System.Windows.SystemColors.WindowColor) ? 1 : 2;
        theme(ApplicationTheme.HighContrast, Colors.Green);
        Assert.AreEqual(expected, changes);
        theme(ApplicationTheme.HighContrast, Colors.Red);
        Assert.AreEqual(expected, changes, "High-contrast accent changes must also be ignored.");
        theme(ApplicationTheme.Light, Colors.Red);
        Assert.AreEqual(2, changes);
    }

    [TestMethod]
    public void Bug459_SlowCaptureNeverHoldsTheReaderAndShutdownDiscardsInflightData()
    {
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int owner = -1, teardown = -1, samples = 0;
        using var pump = new AudioCapturePump((slot, frame) =>
        {
            owner = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref samples);
            entered.Set();
            resume.Wait(TimeSpan.FromSeconds(5));
            frame.Available = true;
            frame.Bands[0] = 1;
        }, () => { teardown = Environment.CurrentManagedThreadId; released.Set(); }, 3000);

        float[] bands = [1];
        try
        {
            Assert.IsFalse(pump.Read(1, bands, out _));
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(2)));
            Assert.AreNotEqual(Environment.CurrentManagedThreadId, owner);
            for (int i = 0; i < 300; i++) Assert.IsFalse(pump.Read(1, bands, out _));
            pump.Reset();
            pump.Dispose();
            Assert.AreEqual(0f, bands[0]);
            Assert.IsFalse(released.IsSet);
        }
        finally { resume.Set(); }
        Assert.IsTrue(released.Wait(TimeSpan.FromSeconds(2)));
        Assert.AreEqual(1, samples);
        Assert.AreEqual(owner, teardown);
        Assert.IsFalse(pump.Read(1, bands, out _));
    }

    [TestMethod]
    [TestCategory("BUG-661")]
    public void Bug459_IndependentBandCountsSurviveResetAndIdleRelease()
    {
        // Dispose returns before the worker's final release. Count notifications without
        // closing a wait handle under that worker or coalescing reset and idle signals.
        int releases = 0;
        using var pump = new AudioCapturePump((slot, frame) =>
        {
            frame.Available = true;
            Array.Fill(frame.Bands, (float)slot);
        }, () => Interlocked.Increment(ref releases), 120);
        float[] small = new float[4], large = new float[24];
        bool ReadBoth()
        {
            bool a = pump.Read(4, small, out _);
            bool b = pump.Read(24, large, out _);
            return a && b;
        }
        Assert.IsTrue(SpinWait.SpinUntil(ReadBoth, 2000));
        Assert.IsTrue(small.All(x => x == 4) && large.All(x => x == 24));
        pump.Reset();
        Assert.IsFalse(ReadBoth());
        Assert.IsTrue(SpinWait.SpinUntil(ReadBoth, 2000));
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref releases) >= 2, 4000),
            "Both reset and idle must release the active capture.");
        Assert.IsFalse(ReadBoth());
        Assert.IsTrue(SpinWait.SpinUntil(ReadBoth, 2000));
        pump.Dispose();
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref releases) >= 3, 2000),
            "The reactivated capture must also release on shutdown.");
        Assert.IsFalse(ReadBoth());
    }

    [TestMethod]
    public void Bug459_StableClipContainsEveryFrameAndYieldsToShrinkingSafeSpace()
    {
        foreach (var position in Enum.GetValues<TaskbarBarPosition>())
        foreach (double scale in new double[] { 1, 1.25, 1.5, 1.75, 2 })
        foreach (int padding in new[] { -30, 0, 160 })
        foreach (var (start, end) in new[] { (120, 290), (290, 120) })
        {
            var motion = new CapsuleResizeCoordinator();
            motion.Reset(start);
            motion.Request(end, 0, force: true);
            var range = new TaskbarPrimaryRange(75, 730);
            int Left(int width) => TaskbarBarPlacementCalculator.Calculate(
                800, width, 60, 36, range, position, padding, 0, scale, 3).Primary;
            for (int i = 0; i < 200 && motion.IsAnimating; i++)
            {
                int body = (int)Math.Round(motion.Value * scale);
                int clip = (int)Math.Round(motion.PaintLength * scale);
                Assert.AreEqual((int)Math.Round(290 * scale), clip);
                Assert.IsTrue(Left(clip) <= Left(body) && Left(clip) + clip >= Left(body) + body);
                Assert.IsTrue(Left(clip) >= range.Start && Left(clip) + clip <= range.End);
                motion.Advance(8);
            }
            Assert.AreEqual((double)end, motion.PaintLength);
            motion.Request(320, 2200, force: true);
            motion.RestrictMaximum(100);
            Assert.IsTrue(motion.PaintLength <= 100);
            motion.SetInteraction(true, 2210);
            Assert.AreEqual(motion.Value, motion.PaintLength);
        }
    }
}
