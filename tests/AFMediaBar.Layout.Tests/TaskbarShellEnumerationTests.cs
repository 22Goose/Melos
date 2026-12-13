using System.Runtime.InteropServices;
using System.Windows.Interop;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class TaskbarShellEnumerationTests
{
    [STATestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(6)]
    [DataRow(7)]
    public void ShellFallbackIncludesVisibleNestedButtonsAndSkipsRedundantStartOnlyWithXamlHits(int depth)
    {
        // BUG-212. Use private process-local window classes, never real Explorer windows.
        const string bridge = "Windows.UI.Composition.DesktopWindowContentBridge";
        var module = NativeMethods.GetModuleHandle(null);
        var procedure = NativeLibrary.GetExport(NativeMethods.GetModuleHandle("user32.dll"), "DefWindowProcW");
        var registered = new List<string>();
        try
        {
            foreach (var name in new[] { "Start", "TrayButton", "TrayNotifyWnd", bridge })
            {
                var wc = new WindowClass { Procedure = procedure, Instance = module, ClassName = name };
                Assert.AreNotEqual(0, (int)RegisterClassW(ref wc), name);
                registered.Add(name);
            }

            using var root = new HwndSource(new HwndSourceParameters("Private taskbar")
            {
                WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080,
                PositionX = -24000, PositionY = -24000, Width = 1600, Height = 60
            });
            Assert.IsTrue(NativeMethods.GetWindowRect(root.Handle, out var bounds));
            var start = Child(root.Handle, "Start", 0);
            var host = Child(root.Handle, "STATIC", 100, width: 1400);
            var button = Child(host, "TrayButton", 120);
            var notify = Child(host, "TrayNotifyWnd", 1240);
            Child(root.Handle, "TrayButton", 60, visible: false);
            Child(root.Handle, "BUTTON", 650);
            var ranges = new List<TaskbarPrimaryRange>();
            Check(2, start, button, notify);
            // BUG-005. Secondary taskbars nest the XAML bridge. Only search the first six levels.
            nint parent = root.Handle;
            for (int level = 1; level < depth; level++)
                parent = Child(parent, "STATIC", 0, width: 1400);
            Child(parent, bridge, 390);
            Check(0, start, button, notify);
            if (depth <= 6)
                Check(2, button, notify);
            else
                Check(2, start, button, notify);

            nint Child(nint parent, string name, int x, int width = 48, bool visible = true)
            {
                var child = CreateWindowExW(0, name, "", visible ? 0x50000000u : 0x40000000u,
                    x, 0, width, 60, parent, 0, module, 0);
                Assert.AreNotEqual(nint.Zero, child, name);
                return child; // Destroyed by the parent HwndSource.
            }

            void Check(int automationHits, params nint[] expected)
            {
                ranges.Clear();
                TaskbarOccupiedAreaProbe.AddShellFallbackRanges(root.Handle, bounds,
                    LayoutOrientation.Horizontal, ranges, automationHits);
                var expectedRanges = expected.Select(hwnd =>
                {
                    Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var rect));
                    return new TaskbarPrimaryRange(rect.Left - bounds.Left, rect.Right - bounds.Left);
                }).ToArray();
                CollectionAssert.AreEquivalent(expectedRanges, ranges);
            }
        }
        finally
        {
            foreach (var name in registered) UnregisterClassW(name, module);
        }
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
