using System.Runtime.InteropServices;
using Accessibility;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>网易云最小化时的弹窗与滑轨扫描。/ Scan the minimized NetEase modal and rail together.</summary>
[TestClass]
public sealed class NetEaseProgressScanTests
{
    [STATestMethod]
    public void Bug608_PromotionBlocksEvenBeforeTheRailLoadsAndInEitherTraversalOrder()
    {
        var rail = new Node { Role = 51, Label = "播放进度调节", Bounds = (0, 990, 1650, 6) };
        var promotion = Dialog("去体验");
        foreach (var children in new[] { new[] { promotion }, new[] { rail, promotion }, new[] { promotion, rail } })
        {
            var blocked = Scan(children);
            Assert.IsTrue(blocked.PromotionBlocked);
            Assert.AreEqual(0, blocked.Width);
        }

        foreach (var children in new[] { new[] { rail }, new[] { Dialog("登录"), rail } })
        {
            var found = Scan(children);
            Assert.IsFalse(found.PromotionBlocked);
            Assert.AreEqual(1650, found.Width);
        }
    }

    private static Node Dialog(string action) => new(new Node { Role = 43, Label = action },
        new Node { Role = 43, Label = "close", Bounds = (1164, 122, 24, 24) })
        { Role = 18, State = 0x100000, Bounds = (425, 100, 800, 800) };

    private static NetEaseProgress.BarTarget Scan(Node[] children)
    {
        var document = new Node(children) { Role = 15, Bounds = (0, 0, 1650, 1000) };
        var client = new NativeMethods.RECT { Right = 1650, Bottom = 1000 };
        var acquired = new List<IAccessible>();
        try
        {
            Assert.IsTrue(NetEaseProgress.TryFindBarInDocument(document, 1, true,
                (0, 0), client, acquired, out var bar));
            return bar;
        }
        finally
        {
            NetEaseClientFavorite.ReleaseAccessibles(acquired);
        }
    }

    /// <summary>提供扫描所需的 MSAA 成员。/ Expose the MSAA members used by the scan.</summary>
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Node(params Node[] children) : IAccessible
    {
        public int State { get; init; }
        public int Role { get; init; }
        public string Label { get; init; } = "";
        public (int X, int Y, int Width, int Height) Bounds { get; init; }
        public int ChildrenRead { get; private set; }
        public int accChildCount { get { ChildrenRead++; return children.Length; } }
        public object get_accChild(object index) => children[(int)index - 1];
        public object get_accRole(object child) => Role;
        public string get_accName(object child) => Label;
        public object get_accState(object child) => State;
        public object accFocus => throw new NotSupportedException();
        public object accParent => throw new NotSupportedException();
        public object accSelection => throw new NotSupportedException();
        public string get_accDefaultAction(object child) => throw new NotSupportedException();
        public string get_accDescription(object child) => throw new NotSupportedException();
        public string get_accHelp(object child) => throw new NotSupportedException();
        public int get_accHelpTopic(out string file, object child) => throw new NotSupportedException();
        public string get_accKeyboardShortcut(object child) => throw new NotSupportedException();
        public string get_accValue(object child) => throw new NotSupportedException();
        public void set_accName(object child, string value) => throw new NotSupportedException();
        public void set_accValue(object child, string value) => throw new NotSupportedException();
        public void accSelect(int flags, object child) => throw new NotSupportedException();
        public void accDoDefaultAction(object child) => throw new NotSupportedException();
        public object accNavigate(int direction, object start) => throw new NotSupportedException();
        public object accHitTest(int x, int y) => throw new NotSupportedException();
        public void accLocation(out int left, out int top, out int width, out int height, object child)
            => (left, top, width, height) = Bounds;
    }
}
