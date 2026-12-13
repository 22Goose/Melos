using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ThemeMode = WindowsThemeDetector.ThemeMode;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Services.ScreenBackgroundSampler;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证任务栏被覆盖时的自动字色。 / Keep automatic taskbar ink stable while another window covers it.</summary>
[TestClass]
public sealed class TaskbarForegroundSamplingTests
{
    private static readonly TaskbarSurface Bar = new(10, 20);
    private static readonly Int32Rect Bounds = new(388, 730, 393, 36);

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void Bug437_CoveredAtStartupUsesTheHostThemeUntilTheFirstValidSample(bool darkTaskbar, bool darkApp)
    {
        bool allowed = CanSample(Bounds, Bar, p => p.X == 584 ? 99 : Bar.Host, (_, _) => 100);
        Assert.IsFalse(allowed);
        Color[] obstruction = [darkTaskbar ? Colors.White : Colors.Black];
        var blocked = PlayerForegroundPolicy.Resolve(allowed ? obstruction : []);
        Assert.IsNull(blocked);
        var bar = PlayerForegroundPolicy.ResolveForHost(WindowMode.Taskbar, darkApp, darkTaskbar,
            PlayerForegroundMode.Automatic, false, blocked);
        var island = PlayerForegroundPolicy.ResolveForHost(WindowMode.DynamicIsland, darkApp, darkTaskbar,
            PlayerForegroundMode.Automatic, false, blocked);
        Assert.AreEqual(new PlayerForegroundPresentation(false, darkTaskbar, false), bar);
        Assert.AreEqual(new PlayerForegroundPresentation(false, darkApp, false), island);

        // Once a genuine sample arrives it wins, even when it contradicts the system's default.
        var measured = PlayerForegroundPolicy.Resolve(obstruction);
        var sampled = PlayerForegroundPolicy.ResolveForHost(WindowMode.Taskbar, darkApp, darkTaskbar,
            PlayerForegroundMode.Automatic, false, measured);
        Assert.AreEqual(!darkTaskbar, sampled.UsesLightText);
    }

    [TestMethod]
    [DataRow(true, PlayerForegroundMode.DarkText)]
    [DataRow(false, PlayerForegroundMode.LightText)]
    public void Bug437_TaskbarFallbackKeepsForcedAndSystemColors(bool darkTaskbar, PlayerForegroundMode forced)
    {
        var manual = PlayerForegroundPolicy.ResolveForHost(WindowMode.Taskbar, !darkTaskbar, darkTaskbar,
            forced, false, null);
        Assert.AreEqual(new PlayerForegroundPresentation(false, !darkTaskbar, false), manual);
        var highContrast = PlayerForegroundPolicy.ResolveForHost(WindowMode.Taskbar, !darkTaskbar, darkTaskbar,
            forced, true, null);
        Assert.AreEqual(new PlayerForegroundPresentation(true, !darkTaskbar, false), highContrast);
    }

    [TestMethod]
    [DataRow(17763, ThemeMode.Unknown, ThemeMode.Dark)]
    [DataRow(18281, ThemeMode.Unknown, ThemeMode.Dark)]
    [DataRow(18282, ThemeMode.Unknown, ThemeMode.Unknown)]
    [DataRow(19045, ThemeMode.Unknown, ThemeMode.Unknown)]
    [DataRow(26100, ThemeMode.Unknown, ThemeMode.Unknown)]
    [DataRow(17763, ThemeMode.Light, ThemeMode.Light)]
    [DataRow(19045, ThemeMode.Light, ThemeMode.Light)]
    [DataRow(26100, ThemeMode.Dark, ThemeMode.Dark)]
    public void Bug440_UseDarkOnlyWhenTheLegacyTaskbarHasNoThemePreference(
        int build, ThemeMode preference, ThemeMode expected)
    {
        var theme = WindowsThemeDetector.ResolveTaskbarTheme(build, preference);
        Assert.AreEqual(expected, theme);
        if (expected == ThemeMode.Unknown) return;

        var ink = PlayerForegroundPolicy.ResolveForHost(WindowMode.Taskbar, false, theme == ThemeMode.Dark,
            PlayerForegroundMode.Automatic, false, null);
        Assert.AreEqual(expected == ThemeMode.Dark, ink.UsesLightText);
    }

    [STATestMethod]
    public void Bug438_OnlyChangedTaskbarColorsInvalidateAnObscuredHost()
    {
        var decisions = new List<PlayerForegroundDecision?>();
        int requested = 0, repainted = 0;
        var ui = Dispatcher.CurrentDispatcher;
        using var session = new AdaptiveForegroundSamplingSession(new ScreenBackgroundSampler(), ui,
            () => { requested++; return null; }, decisions.Add);
        using var coordinator = new ApplicationThemeCoordinator(ui,
            (_, _, _) => Assert.Fail("A shell-only change must not publish application resources."))
        {
            TaskbarThemeChanged = () => session.ResetForThemeChange(() => repainted++)
        };

        // Start from a deterministic mode, regardless of the machine running the test.
        coordinator.ObserveTaskbarTheme(ThemeMode.Dark, false);
        int generation = requested;
        decisions.Clear();
        repainted = 0;
        var sample = PlayerForegroundPolicy.Resolve([Colors.Black]);
        session.ApplyIfCurrent(generation, sample);
        session.ApplyIfCurrent(generation, null);
        coordinator.ObserveTaskbarTheme(ThemeMode.Unknown, false);
        coordinator.ObserveTaskbarTheme(ThemeMode.Dark, false);
        Assert.AreEqual(generation, requested);
        Assert.AreEqual(1, decisions.Count);
        Assert.AreEqual(sample, decisions[0]);

        coordinator.ObserveTaskbarTheme(ThemeMode.Light, false);
        Assert.AreEqual(generation + 1, requested);
        Assert.AreEqual(2, decisions.Count);
        Assert.IsNull(decisions[^1]);
        Assert.AreEqual(0, repainted);
        session.ApplyIfCurrent(generation, sample);
        session.ApplyIfCurrent(generation + 1, null);
        Assert.AreEqual(2, decisions.Count, "Neither stale nor covered pixels may restore the old ink.");
        coordinator.ObserveTaskbarTheme(ThemeMode.Dark, false);
        Assert.AreEqual(1, repainted, "A host with no sample still needs the updated theme.");
        session.ApplyIfCurrent(generation + 2, sample);
        Assert.AreEqual(sample, decisions[^1], "An identical sample is new in this generation.");

        coordinator.ObserveTaskbarTheme(ThemeMode.Dark, true);
        coordinator.ObserveTaskbarTheme(ThemeMode.Dark, true);
        coordinator.ObserveTaskbarTheme(ThemeMode.Dark, false);
        Assert.AreEqual(generation + 4, requested);
        Assert.AreEqual(2, repainted);
        coordinator.Dispose();
        coordinator.ObserveTaskbarTheme(ThemeMode.Light, false);
        Assert.AreEqual(generation + 4, requested);
    }

    [TestMethod]
    public void Bug303_FocusCannotReplaceTheDarkTaskbarWithItsBrightBackdrop()
    {
        // Median RGBs from the same 11 x 5 grid on the Windows 10 1809 guest, before, during and after Focus.
        var before = PlayerForegroundPolicy.Resolve([Color.FromRgb(0x0A, 0x0C, 0x11)]);
        Color[] stage = [Color.FromRgb(0x40, 0x90, 0xA9)];
        Assert.AreEqual(true, before?.UsesLightText);
        Assert.AreEqual(false, PlayerForegroundPolicy.Resolve(stage, before)?.UsesLightText);

        // The foreground WebView child belongs to a different root, even though Focus is part of Melos.
        bool uncovered = CanSample(Bounds, Bar, _ => 30, (hit, flag) =>
        {
            Assert.AreEqual((nint)30, hit);
            Assert.AreEqual(NativeMethods.GA_ROOT, flag);
            return 31;
        });
        Assert.IsFalse(uncovered);
        Assert.IsNull(PlayerForegroundPolicy.Resolve(uncovered ? stage : [], before));
        Assert.IsTrue(CanSample(Bounds, Bar, _ => Bar.Host, (_, _) => throw new AssertFailedException()));
        Assert.AreEqual(true, PlayerForegroundPolicy.Resolve([Color.FromRgb(0x08, 0x0D, 0x12)], before)?.UsesLightText);
    }

    [TestMethod]
    public void Bug303_CentreAndSideChecksAllowTheHostAndTrayButRejectCoverAndUnknownHits()
    {
        var points = new List<(int X, int Y)>();
        Assert.IsTrue(CanSample(Bounds, Bar, point =>
        {
            points.Add((point.X, point.Y));
            return point.X switch { 584 => Bar.Host, 486 => Bar.Tray, _ => 45 };
        }, (_, _) => Bar.Tray));
        CollectionAssert.AreEquivalent(new[] { (486, 748), (584, 748), (682, 748) }, points);

        foreach (var x in new[] { 486, 584, 682 })
        {
            Assert.IsFalse(CanSample(Bounds, Bar, p => p.X == x ? 99 : Bar.Host, (_, _) => 100));
            Assert.IsFalse(CanSample(Bounds, Bar, p => p.X == x ? 0 : Bar.Host, (_, _) => Bar.Tray));
        }
        Assert.IsFalse(CanSample(Bounds, new TaskbarSurface(0, Bar.Tray), _ => 0, (_, _) => 0));
        Assert.IsFalse(CanSample(Bounds, new TaskbarSurface(Bar.Host, 0), _ => 0, (_, _) => 0));
    }

    [TestMethod]
    public void Bug303_ThinExposedStripsOnSecondaryDisplaysUseTheirOwnTaskbar()
    {
        var strip = new Int32Rect(-1918, -400, 2, 220);
        var other = new TaskbarSurface(11, 21);
        var points = new List<(int X, int Y)>();
        Assert.IsTrue(CanSample(strip, other, point =>
        {
            points.Add((point.X, point.Y));
            return 70;
        }, (_, _) => other.Tray));
        CollectionAssert.AreEquivalent(new[] { (-1917, -345), (-1917, -290), (-1917, -235) }, points);
        Assert.IsFalse(CanSample(strip, other, _ => 70, (_, _) => Bar.Tray));
        Assert.IsTrue(CanSample(new(-1200, -80, 190, 2), other, _ => 60, (_, _) => other.Host));
        Assert.IsFalse(CanSample(new(-1200, -80, 190, 2), other, _ => 60, (_, _) => 0));
    }

    [TestMethod]
    public void Bug303_RecreatedHostsChangeTheSamplingRegionAndDesktopWindowsSkipHitTesting()
    {
        var region = new AdaptiveForegroundSamplingSession.Region(Bounds, Taskbar: Bar);
        Assert.AreNotEqual(region, region with { Taskbar = new TaskbarSurface(11, Bar.Tray) });
        Assert.AreNotEqual(region, region with { Taskbar = new TaskbarSurface(Bar.Host, 21) });

        var island = new AdaptiveForegroundSamplingSession.Region(Bounds);
        Assert.IsTrue(CanSample(island.Bounds, island.Taskbar,
            _ => throw new AssertFailedException(), (_, _) => throw new AssertFailedException()));
    }
}
