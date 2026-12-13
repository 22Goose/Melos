using System.Windows;
using System.Xml.Linq;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Views.Windows;
using Wpf.Ui.Controls;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>托盘菜单的定位、激活与键盘取消边界。 / Placement, activation and keyboard dismissal of the tray menu.</summary>
[TestClass]
public sealed class TrayMenuFocusTests
{
    private static readonly TrayIconBounds SecondaryIcon = new(-572, 708, -548, 732);

    [TestMethod]
    public void Bug379_ConnectionReloadAndUpdateHaveDistinctMenuCues()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Windows");
        static string? Icon(XDocument tree, string key) =>
            tree.Descendants().Single(e => (string?)e.Attribute("Header") == "{DynamicResource Loc." + key + "}")
                .Attribute("Icon")?.Value;
        foreach (string name in new[] { "MainWindow", "TaskbarWindow", "DynamicIslandWindow" })
        {
            var tree = XDocument.Load(Path.Combine(folder, name + ".xaml"));
            string size = name == "TaskbarWindow" ? ", FontSize=15" : "";
            Assert.AreEqual("{ui:SymbolIcon PlugConnected24" + size + "}", Icon(tree, "Common.ReconnectSmtc"), name);
            if (name != "DynamicIslandWindow")
                Assert.AreEqual("{ui:SymbolIcon ArrowSync24" + size + "}", Icon(tree, "Common.ReloadTaskbarHost"), name);
        }

        Assert.AreEqual(SymbolRegular.ArrowCircleUp24, MainWindow.TrayUpdateSymbol(UpdatePhase.Idle));
        Assert.AreEqual(SymbolRegular.ArrowDownload24, MainWindow.TrayUpdateSymbol(UpdatePhase.Available));
        Assert.AreEqual(SymbolRegular.Warning24, MainWindow.TrayUpdateSymbol(UpdatePhase.Failed));
        Assert.AreEqual(SymbolRegular.ArrowClockwise24, MainWindow.TrayUpdateSymbol(UpdatePhase.Ready));
    }

    [TestMethod]
    public void Bug322_KeyboardAnchorsToTheCurrentIconWithoutFollowingThePointer()
    {
        var keyboard = new TrayMenuRequest(true, new Point(402, 201), 0);
        Assert.AreEqual(new Point(-560, 720), keyboard.ResolveAnchor(SecondaryIcon));
        Assert.AreEqual(new Point(400, 200), keyboard.ResolveAnchor(new TrayIconBounds(388, 188, 412, 212)));
        Assert.IsNull(keyboard.ResolveAnchor(null));
        Assert.IsNull(keyboard.ResolveAnchor(new TrayIconBounds(350, 250, 340, 240)));
    }

    [TestMethod]
    public void Bug322_TheClickPositionSurvivesDispatchAndMissingBounds()
    {
        // The notification tile includes padding outside the icon's own bitmap.
        foreach (var point in new[] { new Point(-557, 725), new Point(-575, 708) })
        {
            var click = new TrayMenuRequest(false, point, 0);
            Assert.AreEqual(point, click.ResolveAnchor(SecondaryIcon));
            Assert.AreEqual(point, click.ResolveAnchor(null));
        }

        // WM_CONTEXTMENU via Shell v4 need not provide the keyboard sentinel.
        var distant = new TrayMenuRequest(false, new Point(1000, 200), 0);
        Assert.AreEqual(new Point(-560, 720), distant.ResolveAnchor(SecondaryIcon));
        Assert.AreEqual(new Point(-560, 720), (distant with { Pointer = null }).ResolveAnchor(SecondaryIcon));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug322_QueuedInputCannotReactivateOverADifferentForegroundWindow(bool keyboard)
    {
        var request = new TrayMenuRequest(keyboard, null, 51);
        Assert.IsTrue(request.IsCurrent(51));
        Assert.IsTrue(request.IsCurrent(0));
        Assert.IsFalse(request.IsCurrent(52));
    }

    [TestMethod]
    public void Bug322_ActivationBelongsToThePopupAndOnlyKeyboardEscapeReturnsToTheIcon()
    {
        // A foreground test in CI would steal input. The detached WPF replay
        // exercises the actual menu. Keep its native activation boundaries here.
        var source = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar");
        var host = File.ReadAllText(Path.Combine(source, "Views/Windows/MainWindow.xaml.cs"));
        var open = host.Split("internal static void OpenTrayMenu(")[1].Split("private void RefreshTraySessionDiagnostics(")[0];
        string[] steps =
        [
            "request.IsCurrent(GetForegroundWindow())",
            "menu.PreviewGotKeyboardFocus += DeferOpeningFocus",
            "menu.IsOpen = true",
            "PresentationSource.FromVisual(menu) is not HwndSource popup",
            "handle = popup.Handle",
            "SetForegroundWindow(handle)",
            "finally",
            "menu.PreviewGotKeyboardFocus -= DeferOpeningFocus",
            "menu.Focus()",
            "!request.FromKeyboard",
            "FocusNavigationDirection.First",
            "handledEventsToo: true",
            "e.Key == Key.Escape && e.Handled && !menu.IsOpen && GetForegroundWindow() == handle",
            "returnKeyboardFocus()"
        ];
        var position = 0;
        foreach (var step in steps)
        {
            int match = open.IndexOf(step, position, StringComparison.Ordinal);
            Assert.IsTrue(match >= 0, step);
            position = match + step.Length;
        }
        Assert.AreEqual(2, open.Split("SetForegroundWindow(").Length);
        StringAssert.Contains(open, "menu.Opened += EndInvocation");
        StringAssert.Contains(open, "menu.Closed += EndInvocation");
        StringAssert.Contains(open, "menu.RemoveHandler(Keyboard.KeyDownEvent");
        StringAssert.Contains(host, "_trayIconService.ReturnKeyboardFocus");

        var viewModel = File.ReadAllText(Path.Combine(source, "ViewModels/Windows/AudioControlViewModel.cs"));
        Assert.AreEqual(3, viewModel.Split("TrayMenuRequest.Capture(fromKeyboard)").Length);
        Assert.AreEqual(3, viewModel.Split("TrayContextMenuRequested?.Invoke(request)").Length);
    }
}
