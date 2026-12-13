using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>只由用户选择网页会话。 / Only the user's selection can activate a browser session.</summary>
[TestClass]
[DoNotParallelize]
public sealed class WebGuideTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Shell<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Set(object owner, string name, object? value) =>
        owner.GetType().GetField(name, Members)!.SetValue(owner, value);
    private static void Invoke(object owner, string name, params object?[] args) =>
        owner.GetType().GetMethod(name, Members)!.Invoke(owner, args);
    private static object? Read(object owner, string name) => owner.GetType().GetField(name, Members)!.GetValue(owner);
    private static void Apply(TaskbarFullPanelWindow panel, params MediaSessionOption[] sessions) =>
        Invoke(panel, "ApplyConnectionSessions", (object)sessions);
    private static Button[] Chips(TaskbarFullPanelWindow panel) =>
        panel.ConnectionChipsPanel.Children.OfType<Button>().ToArray();
    private static readonly MediaSessionOption Tab = new("tab", "chrome.exe", "Chrome", false, false, "Song", IsBrowser: true);

    [TestMethod]
    public void Bug394_WebOptInDoesNotBypassAllowListOrPromoteMusicApps()
    {
        var edge = Tab with { Key = "other", SourceId = "msedge.exe" };
        var pending = Tab with { Key = "pending", TrackTitle = "" };
        MediaSessionOption[] options = [Tab, edge, pending, Tab with { Key = "" }, Tab with { IsSelected = true },
            Tab with { SourceId = "YouTubeMusic.Web" }, Tab with { SourceId = "AIMP.exe" }];
        var allowed = new SmtcSourceFilterSettings(true, [Tab.SourceId], true);
        CollectionAssert.AreEqual(new[] { Tab, pending }, ConnectionPanelStatePolicy.GuideChoices("web", options, allowed).ToArray());
        Assert.AreEqual(0, ConnectionPanelStatePolicy.GuideChoices("web", options, allowed with { AllowOtherMediaSources = false }).Count);
        Assert.AreEqual("Panel.Connect.WebAllowList", ConnectionPanelStatePolicy.WebGuideKey(new(true, ["AIMP.exe"], true), options, []));
        Assert.AreEqual(ConnectionPanelState.NoPlayerDetected,
            ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, [], [Tab], false).State);
        Assert.IsTrue(MediaSourceKindPolicy.IsExcludedFromAutomaticSelection(Tab.SourceId, null, true));
    }

    // Detached guide controls only. No window, system catalog, audio devices or real player.
    private static TaskbarFullPanelWindow Guide(MediaSessionService media, bool picker)
    {
        Set(media, "_selection", Shell<MediaSessionSelectionService>());
        Set(media, "_lastDiscoveredSources", Array.Empty<MediaSourceDescriptor>());
        var panel = Shell<TaskbarFullPanelWindow>();
        typeof(FrameworkElement).GetConstructor(Type.EmptyTypes)!.Invoke(panel, null);
        Set(panel, "_mediaSessionService", media);
        Set(panel, "_snapshot", MediaSnapshot.Disconnected);
        Set(panel, "_cachedDiagnostics", Array.Empty<UnconnectedPlayerDiagnostic>());
        Set(panel, "_choosingOtherPlayer", picker);
        Set(panel, "_selectedManualGuideId", "web");
        Set(panel, "_activeColorField", PanelColorFieldPolicy.BuildFromColor(Colors.Gray, null, false, false));
        panel.Resources["HiFiConnectChipButton"] = new Style(typeof(Button));
        panel.HeroDeck = new Grid();
        panel.SourceFollowStrip = new Border { Visibility = Visibility.Collapsed };
        panel.ConnectionGuideOverlay = new Border();
        panel.ConnectionGuideScroll = new ScrollViewer();
        panel.ConnectionChipsPanel = new WrapPanel();
        panel.ConnectionPrimaryActionButton = new Button();
        panel.ConnectionRestoreAutoFollowButton = new Button { Content = Translations.Get("Panel.Connect.RestoreAutoFollow") };
        panel.ConnectionAllowListButton = new Button();
        panel.ConnectionCopyFlagsButton = new Button();
        panel.ConnectionShowStepsButton = new Button();
        panel.ConnectionOtherPlayersButton = new Button();
        panel.ConnectionOpenMusicAppButton = new Button();
        panel.ConnectionBackToPlayerButton = new Button();
        panel.ConnectionStatusText = new TextBlock();
        panel.ConnectionBodyText = new TextBlock();
        panel.ConnectionHeadlineText = new TextBlock();
        return panel;
    }

    [STATestMethod]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow(false, true)]
    public void Bug394_ReadyWebGuideOffersBrowserInsteadOfAnotherReconnect(bool picker, bool playing)
    {
        var original = SettingsManager.Current.SmtcSourceFilter;
        try
        {
            SettingsManager.SetSmtcSourceFilterSettings(new(false, [], true));
            var media = Shell<MediaSessionService>();
            var panel = Guide(media, picker);
            Set(panel, "_connectionStatusKey", "Panel.Connect.Status.StillWaiting");
            if (picker)
                Set(panel, "_cachedDiagnostics", RunningPlayerDiagnosticPolicy.Evaluate(["AIMP"], ["AIMP"], [], [], SettingsManager.Current.SmtcSourceFilter));
            Apply(panel, Tab with { IsPlaying = playing });
            Assert.AreEqual(Visibility.Collapsed, panel.ConnectionPrimaryActionButton.Visibility,
                $"{panel.ConnectionBodyText.Text} / {panel.ConnectionPrimaryActionButton.Content} / {string.Join(", ", Chips(panel).Select(b => b.CommandParameter))}");
            Assert.AreEqual(Visibility.Collapsed, panel.ConnectionCopyFlagsButton.Visibility);
            Assert.AreEqual(Visibility.Collapsed, panel.ConnectionStatusText.Visibility);
            Assert.AreEqual(Translations.Get("Panel.Connect.WebReady"), panel.ConnectionBodyText.Text);
            var chip = Chips(panel).Single();
            Assert.AreEqual(Tab.Key, chip.CommandParameter);
            Assert.AreEqual("Chrome · Song", AutomationProperties.GetName(chip));
            Assert.IsFalse(media.HasManualSelection);
        }
        finally { SettingsManager.SetSmtcSourceFilterSettings(original); }
    }

    [STATestMethod]
    public void Bug394_PinnedTabKeepsPlayingWhileTheUserChoosesAnotherOne()
    {
        var original = SettingsManager.Current.SmtcSourceFilter;
        try
        {
            SettingsManager.SetSmtcSourceFilterSettings(new(false, [], true));
            var media = Shell<MediaSessionService>();
            var panel = Guide(media, true);
            var pinned = Tab with { IsPlaying = true, IsSelected = true, TrackTitle = "Current" };
            Set(media, "_selectedProviderKey", pinned.Key);
            Set(panel, "_forceGuideOpen", true);
            Set(panel, "_snapshot", MediaSnapshot.Disconnected with
                { SourceId = pinned.SourceId, Title = pinned.TrackTitle, IsConnected = true, IsPlaying = true });
            Apply(panel, pinned, Tab with { Key = "second", DisplayName = "Chrome (2)" });
            Assert.AreEqual("second", Chips(panel).Single().CommandParameter);
            Assert.AreEqual(pinned.Key, Read(media, "_selectedProviderKey"));
            Assert.AreEqual(Visibility.Visible, panel.ConnectionRestoreAutoFollowButton.Visibility);
            Assert.AreEqual(Visibility.Collapsed, panel.ConnectionPrimaryActionButton.Visibility);
            Assert.AreEqual(Visibility.Visible, panel.ConnectionBackToPlayerButton.Visibility);
        }
        finally { SettingsManager.SetSmtcSourceFilterSettings(original); }
    }

    [STATestMethod]
    [DataRow("allow")]
    [DataRow("retry")]
    [DataRow("blocked")]
    [DataRow("ready")]
    public void Bug397_WebActionsPrecedeInstructionsAndKeepARouteToOtherPlayers(string state)
    {
        var original = SettingsManager.Current.SmtcSourceFilter;
        try
        {
            SettingsManager.SetSmtcSourceFilterSettings(new(state == "blocked", ["AIMP.exe"], state != "allow"));
            var media = Shell<MediaSessionService>();
            Set(media, "_isDisposed", true);
            var panel = Guide(media, false);
            var actions = panel.ConnectionActionsPanel = new WrapPanel
            {
                Children = { panel.ConnectionPrimaryActionButton, panel.ConnectionAllowListButton,
                    panel.ConnectionOtherPlayersButton, panel.ConnectionOpenMusicAppButton }
            };
            var stack = new StackPanel { Children = { panel.ConnectionHeadlineText, panel.ConnectionBodyText,
                panel.ConnectionChipsPanel, actions, panel.ConnectionStatusText } };
            panel.ConnectionGuideScroll.Content = stack;
            panel.HeroDeck.Height = 120;
            var other = panel.ConnectionOtherPlayersButton;
            for (int i = 0; i < 2; i++)
            {
                Apply(panel, state == "ready" ? [Tab] : []);
                Assert.AreEqual(Visibility.Visible, other.Visibility);
                Assert.AreEqual(Translations.Get("Panel.Connect.OtherPlayers"), other.Content);
                Assert.AreSame(stack.Children[0], other.Parent);
                Assert.AreSame(stack.Children[0], panel.ConnectionHeadlineText.Parent);
                Assert.IsTrue(stack.Children.IndexOf(actions) < stack.Children.IndexOf(panel.ConnectionBodyText));
                Assert.AreEqual(state == "ready" ? 1 : 0, Chips(panel).Length);
                var action = state == "ready" ? Chips(panel).Single() : state == "blocked"
                    ? panel.ConnectionAllowListButton : panel.ConnectionPrimaryActionButton;
                Assert.AreEqual(Visibility.Visible, action.Visibility);
                if (state != "ready") Assert.AreEqual(panel.ConnectionBodyText.Text, AutomationProperties.GetHelpText(action));
                if (state == "blocked") Assert.AreEqual(Visibility.Collapsed, panel.ConnectionPrimaryActionButton.Visibility);
                Assert.IsFalse(media.HasManualSelection);
                Invoke(panel, "ConnectionOtherPlayersButton_Click", null, new RoutedEventArgs());
                Assert.AreSame(panel.ConnectionHeadlineText, stack.Children[0]);
                Assert.AreSame(panel.ConnectionBodyText, stack.Children[1]);
                Assert.AreSame(other, actions.Children[2]);
                Assert.AreEqual(ConnectionPanelStatePolicy.ManualGuideOptions.Count, Chips(panel).Length);
                Assert.AreEqual(string.Empty, AutomationProperties.GetHelpText(action));
                if (i == 0) Chips(panel).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        }
        finally { SettingsManager.SetSmtcSourceFilterSettings(original); }
    }

    [STATestMethod]
    [DataRow("ready")]
    [DataRow("lost")]
    [DataRow("other players")]
    [DataRow("closed")]
    [DataRow("connected")]
    [DataRow("restore")]
    public void Bug394_QueuedActionsKeepTheirOriginalPurpose(string change)
    {
        var original = SettingsManager.Current.SmtcSourceFilter;
        using var catalog = new MediaSessionCatalog();
        catalog.Dispose();
        try
        {
            SettingsManager.SetSmtcSourceFilterSettings(new(false, [], true));
            var media = Shell<MediaSessionService>();
            var panel = Guide(media, true);
            var selected = Tab with { IsSelected = true, Key = "prior", TrackTitle = "" };
            var current = MediaSnapshot.Disconnected with { IsConnected = true, SourceId = selected.SourceId };
            Set(panel, "_snapshot", current);
            Set(media, "_sessionSnapshot", current);
            Set(media, "_selectedProviderKey", selected.Key);
            Set(media, "_catalog", catalog);
            Set(media, "_sourceProviders", Array.Empty<IMediaSourceProvider>());
            Set(media, "_standaloneSelection", new StandaloneMediaSelection());
            Set(Read(media, "_selection")!, "_timer", new DispatcherTimer());
            bool waiting = change == "ready";
            var primary = panel.ConnectionPrimaryActionButton;
            var restore = panel.ConnectionRestoreAutoFollowButton;
            primary.Click += (sender, e) => Invoke(panel, "ConnectionPrimaryActionButton_Click", sender, e);
            restore.Click += (sender, e) => Invoke(panel, "ConnectionRestoreAutoFollowButton_Click", sender, e);
            Apply(panel, waiting ? [selected] : [selected, Tab]);
            Assert.AreEqual(waiting ? Visibility.Visible : Visibility.Collapsed, primary.Visibility);
            Assert.AreEqual(waiting ? Visibility.Collapsed : Visibility.Visible, restore.Visibility);
            var button = waiting ? primary : restore;
            int clicks = 0;
            button.Click += (_, _) => clicks++;
            ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
            Assert.AreEqual(0, clicks);
            Assert.IsTrue(media.HasManualSelection);
            switch (change)
            {
                case "ready":
                    Apply(panel, selected, Tab);
                    Assert.AreEqual(Tab.Key, Chips(panel).Single().CommandParameter);
                    break;
                case "lost": Apply(panel, selected); break;
                case "other players": Invoke(panel, "ConnectionOtherPlayersButton_Click", null, new RoutedEventArgs()); break;
                case "closed": Set(panel, "_isClosing", true); break;
                case "connected":
                    panel.SourceFollowPromptText = new TextBlock();
                    panel.SourceFollowButtonsPanel = new WrapPanel();
                    panel.SourceFollowDismissButton = new Button();
                    panel.Resources["HiFiConnectPrimaryPillButton"] = new Style(typeof(Button));
                    Set(panel, "_snapshot", current with { Title = "Ready" });
                    Apply(panel, selected with { TrackTitle = "Ready" });
                    Assert.AreEqual(Visibility.Collapsed, panel.ConnectionGuideOverlay.Visibility);
                    break;
            }
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.AreEqual(1, clicks);
            Assert.AreEqual(change != "restore", media.HasManualSelection);
            Assert.IsNull(Read(panel, "_pendingReconnect"));
            Assert.IsNull(Read(panel, "_connectionStatusKey"));
        }
        finally { SettingsManager.SetSmtcSourceFilterSettings(original); }
    }

    [STATestMethod]
    [DataRow("ready")]
    [DataRow("another guide")]
    [DataRow("return")]
    public void Bug394_LateReconnectCannotReplaceTheUsersChoice(string next)
    {
        var original = SettingsManager.Current.SmtcSourceFilter;
        var context = SynchronizationContext.Current;
        using var catalog = new MediaSessionCatalog();
        using var monitor = new QQMusicPlaybackMonitor(() => throw new AssertFailedException("Unexpected native read"));
        var gate = new TaskCompletionSource();
        Set(catalog, "_connection", gate.Task);
        var media = Shell<MediaSessionService>();
        Set(media, "_catalog", catalog);
        Set(media, "_sourceProviders", Array.Empty<IMediaSourceProvider>());
        Set(media, "_systemResyncTimer", new DispatcherTimer());
        Set(media, "_qqPlayback", monitor);
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["chrome.exe"]));
            var panel = Guide(media, false);
            Set(panel, "_selectedManualGuideId", null);
            Set(panel, "_cachedDiagnostics", new[] { new UnconnectedPlayerDiagnostic("aimp", "AIMP", "AIMP", true,
                true, "Media.Diagnostic.Guide.Aimp", PlayerDiagnosticState.FilteredByAllowList, "AIMP.exe") });
            Apply(panel);
            void OtherPlayers() => Invoke(panel, "ConnectionOtherPlayersButton_Click", null, new RoutedEventArgs());
            void Choose(string id) => Chips(panel).Single(b => Equals(b.CommandParameter, id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            OtherPlayers();
            Choose("web");
            Assert.IsFalse(SettingsManager.Current.SmtcSourceFilter.AllowOtherMediaSources);
            Assert.AreEqual(Translations.Get("Panel.Connect.EnableWebSources"), panel.ConnectionPrimaryActionButton.Content);
            Invoke(panel, "ConnectionPrimaryActionButton_Click", null, new RoutedEventArgs());
            Assert.IsNotNull(Read(panel, "_pendingReconnect"));
            Assert.IsTrue(SettingsManager.Current.SmtcSourceFilter.AllowOtherMediaSources);
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("AIMP.exe", SettingsManager.Current.SmtcSourceFilter));
            if (next == "another guide")
            {
                OtherPlayers();
                Choose("lxmusic");
            }
            Apply(panel, Tab with { TrackTitle = "" });
            if (next == "return")
            {
                var retired = Chips(panel).Single();
                OtherPlayers();
                OtherPlayers();
                retired.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catalog.Dispose();
            gate.SetResult();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.IsNull(Read(panel, "_pendingReconnect"));
            Assert.IsNull(Read(panel, "_connectionStatusKey"));
            Assert.IsFalse(media.HasManualSelection);
            if (next == "ready")
                Assert.AreEqual("Chrome", AutomationProperties.GetName(Chips(panel).Single()));
            if (next == "another guide")
                Assert.AreEqual(Translations.Get("Media.Diagnostic.Guide.LxMusic"), panel.ConnectionBodyText.Text);
            if (next == "return")
                Assert.AreEqual(Translations.Format("Panel.Connect.FilteredHeadline", "AIMP"), panel.ConnectionHeadlineText.Text);
        }
        finally
        {
            catalog.Dispose();
            gate.TrySetResult();
            SynchronizationContext.SetSynchronizationContext(context);
            SettingsManager.SetSmtcSourceFilterSettings(original);
        }
    }
}
