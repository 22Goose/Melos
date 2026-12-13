using System.Reflection;
using System.Windows.Interop;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 用本进程隐藏窗口验证酷我布局复用和客户区消息。/ Exercises KuWo layout reuse and pointer dispatch on private hidden windows.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class KuwoFooterWindowTests
{
    [STATestMethod]
    public void Bug074_DisabledHiddenWindowReusesOnlyItsOwnLayoutAndReceivesClientClick()
    {
        const int disabled = 0x08000000;
        HwndSource CreateHidden() => new(new HwndSourceParameters("Kuwo layout fixture", 80, 40)
        {
            WindowStyle = NativeMethods.WS_POPUP | disabled,
            ExtendedWindowStyle = NativeMethods.WS_EX_NOACTIVATE | 0x80
        });

        using var owner = CreateHidden();
        using var other = CreateHidden();
        Assert.IsFalse(NativeMethods.IsWindowVisible(owner.Handle));
        Assert.AreNotEqual(0, NativeMethods.GetWindowLong(owner.Handle, NativeMethods.GWL_STYLE) & disabled);

        var layout = new KuwoFooterClientLayout(owner.Handle, 960, 600, 960, 600, 1.0,
            new(480, 544), new(420, 544), new(540, 544), new(96, 544), 200, 760, 580);
        var cache = typeof(KuwoFooter).GetField("_cachedLayout", BindingFlags.NonPublic | BindingFlags.Static)!;
        var saved = cache.GetValue(null);
        var messages = new List<(int, nint, nint)>();
        nint Capture(nint hwnd, int message, nint buttons, nint point, ref bool handled)
        {
            if (message is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_LBUTTONUP)
            {
                messages.Add((message, buttons, point));
                handled = true;
            }
            return 0;
        }

        owner.AddHook(Capture);
        try
        {
            cache.SetValue(null, layout);
            Assert.IsNull(KuwoFooter.GetOrReadClientLayout(other.Handle));
            var cached = KuwoFooter.GetOrReadClientLayout(owner.Handle);
            Assert.AreSame(layout, cached);
            Assert.IsTrue(KuwoFooter.ClickClient(owner.Handle, cached!.Play));
            Assert.AreEqual(2, messages.Count);
            nint point = (544 << 16) | 480;
            Assert.AreEqual((NativeMethods.WM_LBUTTONDOWN, (nint)1, point), messages[0]);
            Assert.AreEqual((NativeMethods.WM_LBUTTONUP, (nint)0, point), messages[1]);
            Assert.IsFalse(NativeMethods.IsWindowVisible(owner.Handle));
        }
        finally
        {
            cache.SetValue(null, saved);
            owner.RemoveHook(Capture);
        }
    }
}
