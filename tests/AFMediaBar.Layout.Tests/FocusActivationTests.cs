using AFMediaBar.Classes.Models;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 验证专注页在后台加载完成后，只在外层窗口真正获得键盘焦点时接管按键。
/// Covers keyboard handoff when the Focus page finishes loading in the background.
/// </summary>
[TestClass]
public sealed class FocusActivationTests
{
    [TestMethod]
    public void KeepScreenOn_RequiresOptInAndVisibleActiveFullScreenPlayback()
    {
        for (int mask = 0; mask < 64; ++mask)
        {
            var song = MediaSnapshot.Disconnected with
            {
                IsPlaying = (mask & 16) != 0, IsConnected = (mask & 32) != 0
            };
            Assert.AreEqual(mask == 63, FocusLyricsWindow.ShouldKeepScreenOn(
                (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0, song), $"mask={mask}");
        }
        Assert.IsFalse(FocusLyricsWindow.ShouldKeepScreenOn(true, true, true, true, null));
    }

    [TestMethod]
    public void Bug310_KeyboardHandoffFollowsHostFocusAndLeavesReadyEscapeToThePage()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "AFMediaBar", "AFMediaBar.csproj")))
            root = root.Parent;
        Assert.IsNotNull(root);
        var host = File.ReadAllText(Path.Combine(root.FullName, "src", "AFMediaBar", "Views", "Windows", "FocusLyricsWindow.cs"));

        // Activated can arrive before WPF moves keyboard focus from the previous window.
        StringAssert.Contains(host, "override void OnGotKeyboardFocus(");
        StringAssert.Contains(host, "_delivery.CanTransferKeyboardFocus(IsActive, IsKeyboardFocused)");
        StringAssert.Contains(host, "e.Key == Key.Escape && !IsPageReady");
    }

    [TestMethod]
    public void Bug310_BackgroundReadyWaitsForTheActiveWindowToOwnKeyboardFocus()
    {
        var page = new FocusLyricsWindow.FocusStateDeliveryCoordinator();
        Assert.IsFalse(page.CanTransferKeyboardFocus(true, true), "The viewer has not started listening yet.");
        page.MarkPageReady();
        Assert.IsFalse(page.CanTransferKeyboardFocus(false, false), "The user switched to another app.");
        Assert.IsFalse(page.CanTransferKeyboardFocus(false, true), "The previous target can outlive activation.");
        Assert.IsFalse(page.CanTransferKeyboardFocus(true, false), "Never move focus away from a child or popup.");
        Assert.IsTrue(page.CanTransferKeyboardFocus(true, true));
    }

    [TestMethod]
    public void Bug310_SuspensionAndReloadBlockHandoffUntilTheViewerCanReceiveKeys()
    {
        var page = new FocusLyricsWindow.FocusStateDeliveryCoordinator();
        page.OnSuspensionChanged(true);
        page.MarkPageReady();
        Assert.IsFalse(page.CanTransferKeyboardFocus(true, true));
        page.OnSuspensionChanged(false);
        Assert.IsTrue(page.CanTransferKeyboardFocus(true, true));

        page.BeginNavigation(4);
        Assert.IsFalse(page.CanTransferKeyboardFocus(true, true));
        page.CompleteNavigation(4);
        Assert.IsFalse(page.CanTransferKeyboardFocus(true, true));
        page.MarkPageReady();
        Assert.IsTrue(page.CanTransferKeyboardFocus(true, true));
    }
}
