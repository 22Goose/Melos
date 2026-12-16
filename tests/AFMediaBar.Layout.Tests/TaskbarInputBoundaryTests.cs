using System.Runtime.InteropServices;
using System.Windows.Interop;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class TaskbarInputBoundaryTests
{
    [STATestMethod]
    public void Bug116_PlayingWithRimOffDoesNotExpandTheCapsule()
    {
        var previous = SettingsManager.Current;
        try
        {
            foreach (var mode in new[] { CapsuleMotionMode.Quiet, CapsuleMotionMode.KineticStage })
            {
                SettingsManager.Replace(new AppSettings
                {
                    TaskbarExperience = TaskbarExperienceSettings.Default with
                    {
                        CapsuleRimLightEnabled = false,
                        CapsuleMotionMode = mode
                    }
                });
                var control = new TaskBarMediaControl();
                control.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
                control.UpdateSongInfo(MediaSnapshot.Disconnected with
                {
                    IsConnected = true,
                    IsPlaying = true,
                    Title = "Playing",
                    SourceId = "Music.exe",
                    Duration = 240,
                    TimelineUpdatedAt = DateTimeOffset.UtcNow
                });
                Assert.IsFalse(control.NeedsExteriorRimLightRegion, mode.ToString());
            }
        }
        finally
        {
            SettingsManager.Replace(previous);
        }
    }

    [STATestMethod]
    public void Bug116_SuspensionRejectsLateFramesUntilFreshPlacementIsConfirmed()
    {
        // Hidden process-local HWNDs only. Do not attach to Explorer or acquire mouse capture.
        using var parent = new HwndSource(new HwndSourceParameters("Test parent", 800, 48) { WindowStyle = WS_POPUP });
        using var child = new HwndSource(new HwndSourceParameters("Test host", 800, 48) { WindowStyle = WS_POPUP });
        var dock = new TaskbarDockService(new DisplayMonitorService());
        Assert.IsTrue(dock.DockAndPump(child.Handle, parent.Handle));
        var body = new RECT { Left = 20, Top = 2, Right = 200, Bottom = 46 };
        var region = CreateRectRgn(0, 0, 0, 0);
        Assert.AreNotEqual(IntPtr.Zero, region);
        try
        {
            Apply(suspended: false, safe: true, verified: true, rim: true);
            Assert.IsTrue(PtInRegion(region, 5, 20), "An active light gets its 10 DIP paint margin at 150%.");
            Assert.IsFalse(PtInRegion(region, 4, 20));
            Apply(suspended: true, safe: true, verified: true, rim: true);
            Assert.IsFalse(PtInRegion(region, 40, 20), "An obsolete frame must leave the host empty.");
            Apply(suspended: false, safe: true, verified: false, rim: true);
            Assert.IsFalse(PtInRegion(region, 40, 20));
            Apply(suspended: false, safe: false, verified: true, rim: true);
            Assert.IsFalse(PtInRegion(region, 40, 20));
            Apply(suspended: false, safe: true, verified: true, rim: false);
            Assert.IsFalse(PtInRegion(region, 19, 20));
            Assert.IsTrue(PtInRegion(region, 20, 20));
            Assert.IsFalse(PtInRegion(region, 200, 20));
            Assert.IsFalse(PtInRegion(region, 400, 20));
            // BUG-128: even an otherwise valid, visible parent must not retain the old hit area.
            Apply(suspended: false, safe: true, verified: true, rim: true, enabled: false);
            Assert.IsFalse(PtInRegion(region, 40, 20));
        }
        finally
        {
            DeleteObject(region);
        }

        void Apply(bool suspended, bool safe, bool verified, bool rim, bool enabled = true)
        {
            bool canPresent = TaskbarHostVisibilityPolicy.ResolveForPlacement(
                default, false, safe, verified, suspended, enabled) == TaskbarHostVisibility.Visible;
            var bounds = TaskbarWindow.ResolveCapsulePaintBounds(body, canPresent, rim, 1.5);
            Assert.IsTrue(dock.ApplyInputRegion(child.Handle, [bounds]));
            Assert.AreEqual(canPresent ? 2 : 1, GetWindowRgn(child.Handle, region));
        }
    }

    [STATestMethod]
    public void Bug449_CanvasDragOriginAndPhysicalInputRegionAgreeAcrossScaleChanges()
    {
        using var child = new HwndSource(new HwndSourceParameters("Hidden DPI test", 2048, 2048) { WindowStyle = WS_POPUP });
        var dock = new TaskbarDockService(new DisplayMonitorService());
        var control = new System.Windows.Controls.Border();
        Assert.IsFalse(TaskbarWindow.TryGetDragOrigin(control, false, (1, 1), out _));
        var region = CreateRectRgn(0, 0, 0, 0);
        Assert.AreNotEqual(IntPtr.Zero, region);
        try
        {
            double[] scales = [1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 3];
            foreach (double monitor in scales)
            foreach (bool vertical in new[] { false, true })
            {
                int span = (int)Math.Round(252 * monitor), cross = (int)Math.Round(36 * monitor);
                var body = new RECT { Left = vertical ? 7 : 601, Top = vertical ? 601 : 7 };
                body.Right = body.Left + (vertical ? cross : span);
                body.Bottom = body.Top + (vertical ? span : cross);
                Assert.IsTrue(dock.ApplyInputRegion(child.Handle,
                    [TaskbarWindow.ResolveCapsulePaintBounds(body, true, false, monitor)]));
                Assert.AreEqual(2, GetWindowRgn(child.Handle, region));
                Assert.IsTrue(PtInRegion(region, body.Left, body.Top));
                Assert.IsTrue(PtInRegion(region, body.Right - 1, body.Bottom - 1));
                Assert.IsFalse(PtInRegion(region, body.Left - 1, body.Top));
                Assert.IsFalse(PtInRegion(region, body.Right, body.Bottom - 1));
                foreach (double canvas in scales)
                {
                    var dpi = vertical ? (monitor, canvas) : (canvas, monitor);
                    System.Windows.Controls.Canvas.SetLeft(control, body.Left / dpi.Item1);
                    System.Windows.Controls.Canvas.SetTop(control, body.Top / dpi.Item2);
                    Assert.IsTrue(TaskbarWindow.TryGetDragOrigin(control, vertical, dpi, out int actual));
                    Assert.AreEqual(601, actual, $"vertical={vertical}, canvas={canvas}, monitor={monitor}");
                }
            }
        }
        finally { DeleteObject(region); }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint window, nint region);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PtInRegion(nint region, int x, int y);
}
