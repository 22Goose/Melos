using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleMenuFocusTests
{
    [DataTestMethod]
    [DataRow(51, 51, false, true)]
    [DataRow(51, 51, true, true)]
    [DataRow(51, 52, true, false)]
    [DataRow(51, 52, false, false)]
    [DataRow(51, 0, true, true)]
    [DataRow(51, 0, false, false)]
    [DataRow(0, 0, true, false)]
    public void Bug329_OnlyTheActivatedPopupCanTakeKeyboardInput(
        int popup, int foreground, bool localFocus, bool allowed)
    {
        Assert.AreEqual(allowed, MainWindow.OwnsMenuActivation(popup, foreground, localFocus));
    }

    [TestMethod]
    public void Bug329_OnlyAnExplicitInvocationUsesTheSharedPopupFocusPath()
    {
        // Keep native keyboard and foreground changes out of the developer's desktop.
        // The isolated WPF replay covers real HWND focus and submenu navigation.
        var source = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Windows");
        var bar = File.ReadAllText(Path.Combine(source, "TaskbarWindow.xaml.cs"));
        var opening = bar.Split("private void Window_ContextMenuOpening(")[1].Split("private void DesktopCardMenuItem_Click(")[0];
        AssertOrder(opening, "_rightWheelPress == _mouseInputMonitor.LastRightButtonPressId",
            "return;", "e.Handled = true", "TrayMenuRequest.Capture(e.CursorLeft == -1)",
            "MediaControl.PointToScreen", "PlayerMenu.PlacementTarget = this",
            "OpenInputMenuAsync(PlayerMenu", "!HostUnavailable && MediaControl.IsVisible && CanPresentCapsule");
        Assert.IsFalse(opening.Contains("SetForegroundWindow(", StringComparison.Ordinal));

        var host = File.ReadAllText(Path.Combine(source, "MainWindow.xaml.cs"));
        var menu = host.Split("internal static void OpenTrayMenu(")[1].Split("private void RefreshTraySessionDiagnostics(")[0];
        AssertOrder(menu, "OpenInputMenuAsync(menu, request", "version == _menuRequest",
            "left == mouse.LastLeftButtonPressId", "right == mouse.LastRightButtonPressId",
            "request.IsCurrent(GetForegroundWindow())", "queue.IsHung", "Key.Escape", "Keyboard.PreviewKeyDownEvent",
            "input.PreProcessInput += CancelOnEscape", "owner.IsVisibleChanged += CancelOnHide",
            "Dispatcher.Yield(DispatcherPriority.Loaded)", "SettingsActivationGuard.CanActivateAsync", "!cancelled",
            "SettingsActivationGuard.Capture() == queue", "queue.Responsive", "finally",
            "input.PreProcessInput -= CancelOnEscape", "owner.IsVisibleChanged -= CancelOnHide", "ShowInputMenu(menu",
            "menu.IsOpen = true", "!current()", "handle = popup.Handle", "SetForegroundWindow(handle)",
            "OwnsMenuActivation(handle", "menu.IsOpen = false", "menu.Focus()",
            "!menu.IsKeyboardFocusWithin", "KeyDown += OnKeyDown", "menu.Closed += EndInvocation",
            "menu.Opened += EndInvocation", "FocusNavigationDirection.First", "returnKeyboardFocus is null",
            "ReferenceEquals(e.OriginalSource, root)", "e.Key == Key.Escape && !e.Handled && menu.IsOpen",
            "e.Handled = true", "menu.IsOpen = false", "returnKeyboardFocus()", "root.KeyDown -= OnKeyDown");
        Assert.IsFalse(menu.Contains("DispatcherPriority.Background", StringComparison.Ordinal));
    }

    private static void AssertOrder(string source, params string[] steps)
    {
        int offset = 0;
        foreach (var step in steps)
        {
            int index = source.IndexOf(step, offset, StringComparison.Ordinal);
            Assert.IsTrue(index >= 0, step);
            offset = index + step.Length;
        }
    }
}
