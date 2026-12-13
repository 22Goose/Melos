using System.Runtime.InteropServices;
using System.Windows.Interop;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 核验 Win10 天气、搜索框和真实任务按钮的占位，保留任务带的空白部分。
/// Verifies Win10 weather, search and button bounds while keeping unused task-list space available.
/// </summary>
[TestClass, DoNotParallelize]
public sealed class WeatherTaskbarTests
{
    [TestMethod]
    public void Bug313_WeatherAndSearchLayoutChangesInvalidateOccupancy()
    {
        Assert.IsTrue(TaskbarHostMessagePolicy.IsLayoutChildClass("DynamicContent2"));
        Assert.IsTrue(TaskbarHostMessagePolicy.IsLayoutChildClass("TrayDummySearchControl"));
        Assert.IsFalse(TaskbarHostMessagePolicy.IsLayoutChildClass("DynamicContent1"));
        Assert.IsFalse(TaskbarHostMessagePolicy.IsLayoutChildClass("DynamicContent20"));
    }

    [STATestMethod]
    public void Bug313_OnlyVisibleDirectShellItemsReserveSpaceAndTheEmptyTaskBandRemainsUsable()
    {
        // Private classes and a non-activating offscreen window. No Explorer or desktop settings are touched.
        var module = NativeMethods.GetModuleHandle(null);
        var procedure = NativeLibrary.GetExport(NativeMethods.GetModuleHandle("user32.dll"), "DefWindowProcW");
        var registered = new List<string>();
        try
        {
            foreach (var name in new[] { "DynamicContent2", "TrayDummySearchControl", "DynamicContent1", "MSTaskListWClass" })
            {
                var wc = new WindowClass { Procedure = procedure, Instance = module, ClassName = name };
                Assert.AreNotEqual(0, (int)RegisterClassW(ref wc), name);
                registered.Add(name);
            }

            // Windows 10 22H2, 96 DPI. The 344px search box exceeds the generic UIA size cap.
            var wide = Collect(1440, 392, 488, 1051, 1151, 1251);
            CollectionAssert.AreEquivalent(new TaskbarPrimaryRange[] { new(48, 392), new(1151, 1251) }, wide);
            var range = Select(1440, 392, 488, 834, 1251, wide);
            Assert.AreEqual(new TaskbarPrimaryRange(840, 1145), range);
            Assert.AreEqual(860, TaskbarBarPlacementCalculator.Calculate(
                1440, 285, 40, 36, range, TaskbarBarPosition.End, 0, 0, 1, 6).Primary);

            var small = Collect(1024, 368, 464, 739, 757, 835);
            var slit = Select(1024, 368, 464, 737, 835, small);
            Assert.AreEqual(new TaskbarPrimaryRange(743, 751), slit);
            var metrics = new TaskbarRestMetrics(28, 32, 24);
            var layout = TaskbarRestLayoutPolicy.ArrangeIcons(
                [TaskbarRestComponent.Artwork, TaskbarRestComponent.MediaControls], metrics.WidthOf, slit.Length, 6);
            Assert.IsTrue(layout.IsEmpty);
            Assert.AreEqual(TaskbarHostVisibility.Collapsed, TaskbarHostVisibilityPolicy.ResolveForPlacement(
                default, layout.IsEmpty, hasSafeLayout: true, nativePlacementVerified: true, hostUnavailable: false, capsuleEnabled: true));

            List<TaskbarPrimaryRange> Collect(int width, int searchEnd, int taskStart, int taskEnd, int weatherStart, int trayStart)
            {
                using var root = new HwndSource(new HwndSourceParameters("Private weather test")
                {
                    WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080,
                    PositionX = -24000, PositionY = -24000, Width = width, Height = 40
                });
                Assert.IsTrue(NativeMethods.GetWindowRect(root.Handle, out var bounds));
                var band = Child(root.Handle, "MSTaskListWClass", taskStart, taskEnd - taskStart);
                Child(root.Handle, "TrayDummySearchControl", 48, searchEnd - 48);
                Child(root.Handle, "DynamicContent2", weatherStart, trayStart - weatherStart);
                Child(root.Handle, "DynamicContent2", taskStart, 80, visible: false);
                Child(root.Handle, "DynamicContent1", taskStart + 100, 60);
                Child(band, "DynamicContent2", 60, 48);
                Child(band, "TrayDummySearchControl", 120, 48);
                var occupied = new List<TaskbarPrimaryRange>();
                TaskbarOccupiedAreaProbe.AddShellFallbackRanges(root.Handle, bounds, LayoutOrientation.Horizontal, occupied, 7);
                return occupied;
            }

            nint Child(nint parent, string name, int left, int width, bool visible = true)
            {
                var child = CreateWindowExW(0, name, "", visible ? 0x50000000u : 0x40000000u,
                    left, 0, width, 40, parent, 0, module, 0);
                Assert.AreNotEqual(nint.Zero, child, name);
                return child;
            }
        }
        finally
        {
            foreach (var name in registered) UnregisterClassW(name, module);
        }
    }

    private static TaskbarPrimaryRange Select(int width, int searchEnd, int taskStart, int lastButtonEnd,
        int trayStart, List<TaskbarPrimaryRange> shell)
    {
        shell.Add(new(0, 48));
        shell.Add(new(searchEnd, taskStart));
        shell.Add(new(trayStart, width));
        // Adjacent app buttons have the same union as this occupied run. The parent may extend much farther.
        Assert.IsTrue(TaskbarOccupiedAreaProbe.TryCalculateSafeRanges(width,
            [new(taskStart + 3, lastButtonEnd)], shell, 6, 6, out var safe));
        return safe.Single();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public string ClassName;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern ushort RegisterClassW(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool UnregisterClassW(string name, nint instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint extendedStyle, string name, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
}
