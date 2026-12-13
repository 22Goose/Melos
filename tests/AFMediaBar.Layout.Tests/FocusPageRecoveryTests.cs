using System.Windows.Controls;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 验证专注歌词重载、挂起及加载失败时的状态与语言同步。
/// Verifies state and language synchronization across Focus reloads, suspension and initialization failures.
/// </summary>
[TestClass]
public sealed class FocusPageRecoveryTests
{
    [TestMethod]
    public void Bug161_WebViewNavigationStartsANewHandshakeOnlyForAllowedPages()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "AFMediaBar", "AFMediaBar.csproj")))
            root = root.Parent;
        Assert.IsNotNull(root);
        var host = File.ReadAllText(Path.Combine(root.FullName, "src", "AFMediaBar", "Views", "Windows", "FocusLyricsWindow.cs"));
        int start = host.IndexOf("private void OnNavigationStarting(", StringComparison.Ordinal);
        int end = host.IndexOf("private void OnNavigationCompleted(", StringComparison.Ordinal);
        Assert.IsTrue(start >= 0 && end > start);
        var handler = host[start..end];
        int reject = handler.IndexOf("e.Cancel = true;", StringComparison.Ordinal);
        int reset = handler.IndexOf("_delivery.BeginNavigation(e.NavigationId)", StringComparison.Ordinal);
        Assert.IsTrue(reject >= 0 && reset > reject, "Rejected links must leave the current page ready.");
        StringAssert.Contains(handler, "_stateAckRetryTimer.Stop()");
        StringAssert.Contains(host, "_core.NavigationStarting += OnNavigationStarting");
        StringAssert.Contains(host, "_core.NavigationStarting -= OnNavigationStarting");
        StringAssert.Contains(host, "_delivery.CompleteNavigation(e.NavigationId)");
        StringAssert.Contains(host, "case \"initializationFailed\" when !IsPageReady:");
    }

    [TestMethod]
    public void Bug161_ReloadDropsTheOldHandshakeUntilTheNewViewerIsReady()
    {
        var delivery = new FocusLyricsWindow.FocusStateDeliveryCoordinator();
        delivery.MarkPageReady();
        var old = delivery.RecordStateSent(requiresAck: true);
        delivery.BeginNavigation(7);

        Assert.IsFalse(delivery.IsPageReady);
        Assert.IsFalse(delivery.MarkStateRequested());
        Assert.IsFalse(delivery.IsPageReady);
        Assert.IsFalse(delivery.HasPendingAck);
        Assert.AreEqual(FocusLyricsWindow.FocusRetryDecision.StopTimer, delivery.OnRetryTimerTick());
        Assert.IsTrue(delivery.CompleteNavigation(7));
        Assert.IsFalse(delivery.IsPageReady, "The HTML can load successfully even when viewer.js fails.");

        Assert.IsTrue(delivery.MarkPageReady());
        Assert.IsTrue(delivery.ShouldForceFullState);
        var current = delivery.RecordStateSent(requiresAck: true);
        Assert.IsTrue(current.StateSeq > old.StateSeq);
        Assert.IsFalse(delivery.RecordStateAck(old.StateSeq));
        Assert.IsTrue(delivery.RecordStateAck(current.StateSeq));
    }

    [TestMethod]
    public void Bug161_MinimizedReloadWaitsForRestoreAndIgnoresSupersededNavigation()
    {
        var delivery = new FocusLyricsWindow.FocusStateDeliveryCoordinator();
        delivery.MarkPageReady();
        delivery.OnSuspensionChanged(true);
        delivery.BeginNavigation(8);
        delivery.BeginNavigation(9);
        Assert.IsFalse(delivery.CompleteNavigation(8));
        Assert.IsTrue(delivery.IsNavigating);

        // WebView2 can deliver the script's ready message before NavigationCompleted.
        Assert.IsFalse(delivery.MarkPageReady());
        Assert.IsTrue(delivery.CompleteNavigation(9));
        Assert.IsFalse(delivery.IsNavigating);
        Assert.IsTrue(delivery.IsPageReady);
        Assert.IsTrue(delivery.OnSuspensionChanged(false).PublishFullStateNow);
        Assert.IsTrue(delivery.ShouldForceFullState);
    }

    [STATestMethod]
    public void Bug162_FocusErrorMessageAndActionsFollowLanguageChangesInPlace()
    {
        string[] keys = ["Focus.StageInitializationFailed", "Focus.Unavailable", "Focus.WebView2Missing", "Focus.WebView2TooOld"];
        foreach (string key in keys)
        {
            bool offerDownload = key is "Focus.WebView2Missing" or "Focus.WebView2TooOld";
            var panel = FocusLyricsWindow.BuildErrorPanel(key, offerDownload, out var close);
            var message = panel.Children.OfType<TextBlock>().Single();
            var download = panel.Children.OfType<Button>().SingleOrDefault(button => button != close);
            Assert.AreEqual(offerDownload, download is not null);

            foreach (var language in Enum.GetValues<LocalizationLanguage>())
            {
                foreach (string resource in new[] { key, "Settings.Window.Close", "Focus.WebView2Download" })
                    panel.Resources[LocalizationService.ResourceKeyPrefix + resource] = Translations.Get(resource, language);

                Assert.AreEqual(Translations.Get(key, language), message.Text);
                Assert.AreEqual(Translations.Get("Settings.Window.Close", language), close.Content);
                if (download is not null)
                    Assert.AreEqual(Translations.Get("Focus.WebView2Download", language), download.Content);
            }
        }
    }
}
