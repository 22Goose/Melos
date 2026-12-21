using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using AFMediaBar.Views.Pages;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>断开系统目录的连接操作与临时歌词反馈。 / Connection and lyric feedback with the system catalog disconnected.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ConnectionFeedbackTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Shell<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Set(object owner, string name, object value) =>
        owner.GetType().GetField(name, Members)!.SetValue(owner, value);
    private static void Invoke(object owner, string name, params object?[] args) =>
        owner.GetType().GetMethod(name, Members)!.Invoke(owner, args);

    private static void AttachGuideControls(TaskbarFullPanelWindow panel)
    {
        // Render only the guide's own controls, leaving the app, transport and audio systems unattached.
        panel.ConnectionChipsPanel = new WrapPanel();
        panel.ConnectionPrimaryActionButton = new Button();
        panel.ConnectionRestoreAutoFollowButton = new Button();
        panel.ConnectionAllowListButton = new Button();
        panel.ConnectionCopyFlagsButton = new Button();
        panel.ConnectionShowStepsButton = new Button();
        panel.ConnectionOtherPlayersButton = new Button();
        panel.ConnectionOpenMusicAppButton = new Button();
        panel.ConnectionBackToPlayerButton = new Button();
        panel.ConnectionStatusText = new TextBlock();
        panel.ConnectionBodyText = new TextBlock();
        panel.ConnectionHeadlineText = new TextBlock();
    }

    [STATestMethod]
    public void Bug428_GuideHidesUntitledSleeveButPreservesTheCurrentRecording()
    {
        var panel = Shell<TaskbarFullPanelWindow>();
        panel.ConnectionGuideOverlay = new Border();
        panel.MediaInfoSection = new Grid();
        panel.MediaTextPanel = new StackPanel();
        panel.ReadingArea = new DockPanel();
        panel.SleeveCaptionBackdrop = new Border();
        panel.PanoramicPortrait = new ContentPresenter { Visibility = Visibility.Collapsed };
        panel.PanoramicBackdrop = new Grid();
        panel.ArtworkBorder = new Border();
        panel.ArtworkPlaceholder = new Grid { Visibility = Visibility.Collapsed };
        panel.StandbySleeveVisual = new StandbySleeveArt();
        var image = new System.Windows.Media.Imaging.WriteableBitmap(
            1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        panel.ArtworkImage = new Image { Source = image };
        var empty = MediaSnapshot.Disconnected with
        {
            IsConnected = true, SourceId = "spotify.exe", SourceName = "Spotify", Title = " ", Artwork = image
        };
        Set(panel, "_selectedManualGuideId", "sodamusic");
        foreach (var (track, guide, hidden) in new[]
        {
            (empty, true, true),
            (empty with { Title = "A", IsPlaying = true }, true, false),
            (empty with { Title = "A" }, true, false),
            (empty, true, true),
            (empty, false, false)
        })
        {
            Set(panel, "_snapshot", track);
            panel.ConnectionGuideOverlay.Visibility = guide ? Visibility.Visible : Visibility.Collapsed;
            Invoke(panel, "SyncOnboardingStageOcclusion");
            var shown = hidden ? Visibility.Collapsed : Visibility.Visible;
            Assert.AreEqual(shown, panel.MediaTextPanel.Visibility);
            Assert.AreEqual(shown, panel.SleeveCaptionBackdrop.Visibility);
            Assert.AreEqual(shown, panel.ArtworkBorder.Visibility);
            Assert.AreEqual(hidden ? Visibility.Visible : Visibility.Collapsed, panel.ArtworkPlaceholder.Visibility);
            Assert.AreEqual(hidden ? StandbySleeveLayout.Centered : StandbySleeveLayout.Captioned,
                panel.StandbySleeveVisual.SleeveLayout);
            Assert.AreSame(image, panel.ArtworkImage.Source);
            Assert.AreSame(track, typeof(TaskbarFullPanelWindow).GetField("_snapshot", Members)!.GetValue(panel));
        }
    }

    [STATestMethod]
    public void Bug399_FullGuideHidesTheDockAndStopsKeyboardEntryUntilDismissed()
    {
        var panel = Shell<TaskbarFullPanelWindow>();
        panel.ConnectionGuideOverlay = new Border();
        panel.SourceFollowStrip = new Border();
        panel.ReadingArea = new DockPanel();
        panel.PanoramicCaption = new StackPanel();
        panel.TimelineRow = new Grid();
        panel.CantileverDockHost = new Grid();
        var audio = new Button();
        var disabled = new Button { IsEnabled = false };
        panel.CantileverDockHost.Children.Add(audio);
        panel.CantileverDockHost.Children.Add(disabled);

        foreach (var state in new[] { Visibility.Visible, Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed })
        {
            panel.ConnectionGuideOverlay.Visibility = state;
            Invoke(panel, "SyncOnboardingStageOcclusion");
            bool accessible = state == Visibility.Collapsed;
            foreach (UIElement region in new UIElement[]
                     { panel.CantileverDockHost, panel.TimelineRow, panel.ReadingArea, panel.PanoramicCaption })
            {
                Assert.AreEqual(accessible ? 1d : 0d, region.Opacity);
                Assert.AreEqual(accessible, region.IsHitTestVisible);
                Assert.AreEqual(accessible, region.IsEnabled);
            }
            Assert.AreEqual(accessible, audio.IsEnabled);
            Assert.IsFalse(disabled.IsEnabled, "A disabled playback action stays disabled when the guide leaves.");
            Assert.IsTrue(panel.ConnectionGuideOverlay.IsEnabled);
        }
    }

    [STATestMethod]
    public void Bug484_OpeningThePlayerKeepsLyricsAndControlsUsableDuringUpdateChecks()
    {
        var panel = Shell<TaskbarFullPanelWindow>();
        panel.HeroDeck = new Grid { Height = 152 };
        panel.FirstRunGuideBanner = new Border();
        panel.FirstRunGuideActionsPanel = new WrapPanel();
        panel.ReadingArea = new DockPanel();
        panel.TimelineRow = new Grid();
        panel.CantileverDockHost = new Grid();
        panel.UpdateBadgeDot = new System.Windows.Shapes.Ellipse();

        var state = UpdateState.Initial("2.0.7");
        foreach (var (phase, expected) in new[]
        {
            (UpdatePhase.Idle, Visibility.Collapsed),
            (UpdatePhase.Checking, Visibility.Collapsed),
            (UpdatePhase.UpToDate, Visibility.Collapsed),
            (UpdatePhase.Available, Visibility.Visible),
            (UpdatePhase.Ready, Visibility.Visible)
        })
        {
            Invoke(panel, "ApplyOnboardingBannerState");
            Invoke(panel, "ApplyUpdateBadge", state with { Phase = phase });
            Assert.AreEqual(Visibility.Collapsed, panel.FirstRunGuideBanner.Visibility);
            Assert.AreEqual(expected, panel.UpdateBadgeDot.Visibility);
            foreach (UIElement element in new UIElement[] { panel.ReadingArea, panel.TimelineRow, panel.CantileverDockHost })
            {
                Assert.AreEqual(1d, element.Opacity);
                Assert.IsTrue(element.IsHitTestVisible && element.IsEnabled);
            }
        }
    }

    [STATestMethod]
    public void Bug399_OnboardingReservesTheDockOnlyWhenItCoversIt()
    {
        var panel = Shell<TaskbarFullPanelWindow>();
        panel.HeroDeck = new Grid { Height = 152 };
        panel.CantileverDockHost = new Grid();
        panel.ConnectionGuideOverlay = new Border();
        panel.SourceFollowStrip = new Border();
        Set(panel, "_onboardingBannerMode", PanelOnboardingBannerMode.FirstRun);
        Invoke(panel, "SyncOnboardingStageOcclusion");
        Assert.IsFalse(panel.CantileverDockHost.IsEnabled);
        Assert.IsFalse(panel.ConnectionGuideOverlay.IsEnabled);
        Assert.IsFalse(panel.SourceFollowStrip.IsEnabled);
        panel.HeroDeck.Height = 224;
        Invoke(panel, "SyncOnboardingStageOcclusion");
        Assert.IsTrue(panel.CantileverDockHost.IsEnabled);
        Assert.AreEqual(1d, panel.CantileverDockHost.Opacity);
        Set(panel, "_onboardingBannerMode", PanelOnboardingBannerMode.None);
        Invoke(panel, "SyncOnboardingStageOcclusion");
        Assert.IsTrue(panel.ConnectionGuideOverlay.IsEnabled);
        Assert.IsTrue(panel.SourceFollowStrip.IsEnabled);
        Assert.IsFalse(panel.CantileverDockHost.IsEnabled);
    }

    [STATestMethod]
    public void Bug538_DisabledServiceOverridesPlayerAdviceUntilRecovery()
    {
        var panel = Shell<TaskbarFullPanelWindow>();
        AttachGuideControls(panel);
        var media = Shell<MediaSessionService>();
        Set(panel, "_mediaSessionService", media);
        Set(panel, "_snapshot", MediaSnapshot.Disconnected);
        var player = new UnconnectedPlayerDiagnostic("kugou", "KuGou", "KuGou.exe", false, true,
            "Media.Diagnostic.Guide.Kugou");
        var resolution = new ConnectionPanelResolution(ConnectionPanelState.PlayingWithoutSmtc, true, player, false);
        foreach (bool disabled in new[] { true, false })
        {
            Set(media, "<SystemMediaServiceDisabled>k__BackingField", disabled);
            Invoke(panel, "RenderConnectionGuideOverlay", resolution, Array.Empty<MediaSessionOption>(), false);
            Assert.AreEqual(Translations.Get(disabled ? "Media.Diagnostic.ServiceDisabled" : player.NextStepKey),
                panel.ConnectionBodyText.Text);
            Assert.AreEqual(Translations.Get("Media.Diagnostic.Refresh"), panel.ConnectionPrimaryActionButton.Content);
        }
    }

    [TestMethod]
    public void Bug564_QqGuidePointsToNotificationsInEveryLanguage()
    {
        const string key = "Media.Diagnostic.Guide.QQMusic";
        var zh = Translations.Get(key, LocalizationLanguage.SimplifiedChinese);
        StringAssert.Contains(zh, "常规设置 → 通知");
        StringAssert.Contains(zh, "显示系统媒体传输控件（SMTC）");
        StringAssert.Contains(Translations.Get(key, LocalizationLanguage.TraditionalChinese), "一般設定 → 通知");
        StringAssert.Contains(Translations.Get(key, LocalizationLanguage.English), "General → Notifications");
    }

    [STATestMethod]
    public void Bug400_PlayerInstructionsNameTheActionThatIsActuallyShown()
    {
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            var label = Translations.Get("Media.Diagnostic.Refresh", language);
            foreach (string id in new[] { "SodaMusic", "Spotify", "NetEase", "QQMusic" })
                StringAssert.Contains(Translations.Get("Media.Diagnostic.Guide." + id, language), label);
        }

        var panel = Shell<TaskbarFullPanelWindow>();
        AttachGuideControls(panel);
        Set(panel, "_mediaSessionService", Shell<MediaSessionService>());
        Set(panel, "_snapshot", MediaSnapshot.Disconnected);
        Set(panel, "_expandedRunningSteps", true);
        foreach (var state in new[] { ConnectionPanelState.RunningWithoutSmtc, ConnectionPanelState.PlayingWithoutSmtc })
        {
            var diagnostic = new UnconnectedPlayerDiagnostic("sodamusic", "Soda Music", "soda", false,
                state == ConnectionPanelState.PlayingWithoutSmtc, "Media.Diagnostic.Guide.SodaMusic");
            var resolution = new ConnectionPanelResolution(state, true, diagnostic, false);
            Invoke(panel, "RenderConnectionGuideOverlay", resolution, Array.Empty<MediaSessionOption>(), false);
            Assert.AreEqual(Visibility.Visible, panel.ConnectionPrimaryActionButton.Visibility);
            Assert.AreEqual(Translations.Get("Media.Diagnostic.Refresh"), panel.ConnectionPrimaryActionButton.Content);
            StringAssert.Contains(panel.ConnectionBodyText.Text, (string)panel.ConnectionPrimaryActionButton.Content);
        }
    }

    [STATestMethod]
    public void Bug454_SpotifyShowsOnlyTheNextStepThatMatchesTheConnection()
    {
        var panel = Shell<TaskbarFullPanelWindow>();
        AttachGuideControls(panel);
        Set(panel, "_mediaSessionService", Shell<MediaSessionService>());
        Set(panel, "_snapshot", MediaSnapshot.Disconnected);
        Set(panel, "_connectionStatusKey", "Panel.Connect.Status.StillWaiting");

        void Check(bool connected, string headline, string guide, string feedback)
        {
            var diagnostics = RunningPlayerDiagnosticPolicy.Evaluate(["Spotify"], ["Spotify"], [],
                connected ? ["Spotify.exe"] : [], default, connected ? ["Spotify.exe"] : []);
            var row = new RunningPlayerDiagnosticItem(diagnostics.Single());
            var resolution = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, diagnostics, [], true);
            Invoke(panel, "RenderConnectionGuideOverlay", resolution, Array.Empty<MediaSessionOption>(), true);
            Assert.AreEqual(Translations.Format(headline, "Spotify"), panel.ConnectionHeadlineText.Text);
            Assert.AreEqual(Translations.Get(guide), panel.ConnectionBodyText.Text);
            Assert.AreEqual(row.GuideText, panel.ConnectionBodyText.Text);
            Assert.AreEqual(Translations.Get(feedback), panel.ConnectionStatusText.Text);
            Assert.AreEqual(Visibility.Visible, panel.ConnectionStatusText.Visibility);
            Assert.AreEqual(Translations.Get("Media.Diagnostic.Refresh"), panel.ConnectionPrimaryActionButton.Content);
            Assert.AreEqual(Visibility.Visible, panel.ConnectionPrimaryActionButton.Visibility);
            Assert.AreEqual(Visibility.Visible, panel.ConnectionOtherPlayersButton.Visibility);
            Assert.AreEqual(connected ? Visibility.Visible : Visibility.Collapsed, panel.ConnectionRestoreAutoFollowButton.Visibility);
        }

        Check(false, "Panel.Connect.PlayingHeadline", "Media.Diagnostic.Guide.Spotify", "Panel.Connect.Status.SpotifyCheck");
        Check(true, "Panel.Connect.ConnectedHeadline", "Panel.Connect.TitlePendingHint", "Panel.Connect.Status.WaitingForTitle");
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            string hint = Translations.Get("Panel.Connect.TitlePendingHint", language);
            StringAssert.Contains(hint, Translations.Get("Media.Diagnostic.Refresh", language));
            Assert.IsFalse(hint.Contains("Spotify", StringComparison.OrdinalIgnoreCase));
            StringAssert.Contains(Translations.Get("Panel.Connect.Status.SpotifyCheck", language), "Windows");
        }
    }

    [STATestMethod]
    public void Bug215_CompletedConnectionsLeaveNoProgressMessageOrImplicitWebPermission()
    {
        // No system manager, providers, captures, player reads, or real window handles.
        var media = Shell<MediaSessionService>();
        using var catalog = new MediaSessionCatalog();
        catalog.Dispose();
        using var qq = new QQMusicPlaybackMonitor(() => throw new AssertFailedException("Unexpected session read"));
        Set(media, "_catalog", catalog);
        Set(media, "_sourceProviders", Array.Empty<IMediaSourceProvider>());
        Set(media, "_systemResyncTimer", new DispatcherTimer());
        Set(media, "_qqPlayback", qq);
        Set(media, "_lastDiscoveredSources", Array.Empty<MediaSourceDescriptor>());

        try
        {
            foreach (string action in new[] { "web", "filtered", "ordinary" })
            {
                SettingsManager.SetSmtcSourceFilterSettings(new(true, ["Spotify.exe"]));
                var diags = RunningPlayerDiagnosticPolicy.Evaluate(["AIMP"], ["AIMP"], [], ["AIMP.exe"], SettingsManager.Current.SmtcSourceFilter);
                var resolution = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, action == "filtered" ? diags : [], [], false);
                var panel = Shell<TaskbarFullPanelWindow>();
                Set(panel, "_mediaSessionService", media);
                Set(panel, "_activeConnectionResolution", resolution);
                Set(panel, "_selectedManualGuideId", action == "web" ? "web" : "aimp");
                Invoke(panel, "ConnectionPrimaryActionButton_Click", null, new RoutedEventArgs());

                var filter = SettingsManager.Current.SmtcSourceFilter;
                Assert.AreEqual(action == "web", filter.AllowOtherMediaSources);
                Assert.AreEqual(action == "filtered", MediaSourceFilterPolicy.IsAllowed("AIMP.exe", filter));
                Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("Chrome.exe", filter));
                Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed("Spotify.exe", filter));
                AttachGuideControls(panel);
                var idle = RunningPlayerDiagnosticPolicy.Evaluate(["AIMP"], ["AIMP"], [], [], SmtcSourceFilterSettings.Default);
                var retry = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, idle, [], false);
                Invoke(panel, "RenderConnectionGuideOverlay", retry, Array.Empty<MediaSessionOption>(), false);
                Assert.AreEqual(Translations.Get("Panel.Connect.Status.StillWaiting"), panel.ConnectionStatusText.Text, action);
                Assert.IsTrue(panel.ConnectionPrimaryActionButton.IsEnabled);
            }
        }
        finally { SettingsManager.Replace(new AppSettings()); }
    }

    [STATestMethod]
    public void Bug223_DiagnosticCanGiveWayToManualGuidesWithoutGrantingOrTakingOver()
    {
        foreach (var state in new[] { ConnectionPanelState.RunningWithoutSmtc, ConnectionPanelState.PlayingWithoutSmtc, ConnectionPanelState.FilteredByAllowList })
        {
            bool blocked = state == ConnectionPanelState.FilteredByAllowList;
            var filter = new SmtcSourceFilterSettings(blocked, ["Spotify.exe"]);
            var diagnostics = RunningPlayerDiagnosticPolicy.Evaluate(["AIMP", "chrome"],
                state == ConnectionPanelState.PlayingWithoutSmtc ? ["AIMP", "chrome"] : ["chrome"],
                [], blocked ? ["AIMP.exe"] : [], filter);
            var recommended = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, diagnostics, [], false);
            Assert.AreEqual(state, recommended.State);
            var manual = recommended.WithPlayerPicker(true);
            Assert.AreEqual(ConnectionPanelState.NoPlayerDetected, manual.State);
            Assert.AreSame(recommended.Diagnostic, manual.Diagnostic);
            Assert.AreSame(recommended, recommended.WithPlayerPicker(false));
            Assert.IsTrue(ConnectionPanelStatePolicy.ShouldOfferEnableWebSourcesAction(
                ConnectionPanelStatePolicy.FindManualGuide("web"), filter.AllowOtherMediaSources));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("Chrome.exe", filter));
            Assert.AreEqual(!blocked, MediaSourceFilterPolicy.IsAllowed("AIMP.exe", filter));
            Assert.AreEqual(PanelKeyboardAction.None, PlaybackKeyboardRouting.Resolve(new Button(),
                System.Windows.Input.Key.Space, System.Windows.Input.ModifierKeys.None, false));
        }

        var connected = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected with { IsConnected = true, Title = "A" }, [], [], false);
        Assert.AreSame(connected, connected.WithPlayerPicker(true));
        var selectable = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, [],
            [new MediaSessionOption("browser", "Chrome.exe", "Browser", true, false, "Audio", true)], false);
        Assert.AreSame(selectable, selectable.WithPlayerPicker(true));
        var none = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, [], [], false);
        Assert.AreSame(none, none.WithPlayerPicker(true));
    }

    [STATestMethod]
    public void Bug216_AppliedFeedbackFollowsTheActualShareAndSurvivesOrdinaryPlaybackTicks()
    {
        var media = Shell<MediaSessionService>();
        var shared = new SharedLyricsPlayback();
        Set(media, "_publishGate", new object());
        Set(media, "_sharedLyrics", shared);
        var page = Shell<LyricsPage>();
        SongLyricsChoiceTests.AttachChoiceControls(page);
        Set(page, "_mediaSessionService", media);
        using var scope = new ShareLookupCancellationScope();
        Set(page, "_shareLookupScope", scope);
        page.SodaShareStatus = new TextBlock();
        const string applied = "Lyrics.SodaShare.Applied";
        const string badLink = "Lyrics.SodaShare.BadLink";
        page.SodaShareStatus.Resources["Loc." + applied] = Translations.Get(applied);
        page.SodaShareStatus.Resources["Loc." + badLink] = Translations.Get(badLink);
        var song = MediaSnapshot.Disconnected with
        {
            IsConnected = true, SourceId = "SodaMusic.exe", Title = "A", Artist = "Demo", Duration = 185
        };
        var changed = typeof(MediaSessionService).GetField("SnapshotChanged", Members)!;
        void Publish(MediaSnapshot next)
        {
            var snapshot = shared.Observe(next);
            (changed.GetValue(media) as EventHandler<MediaSnapshot>)?.Invoke(media, snapshot);
        }

        Invoke(page, "AttachListeners");
        try
        {
            foreach (var replacement in new[] { song with { Title = "B" }, song with { Duration = 191 },
                         song with { SourceId = "KuGou.exe" }, MediaSnapshot.Disconnected })
            {
                Publish(song);
                var (prior, generation) = media.CaptureSharedLyricsContext();
                Assert.IsTrue(shared.TryApply(prior, generation, new LyricsResult("test", LyricDocument.Empty)));
                Invoke(page, "ShowShareStatus", applied);
                Publish(song with { Duration = 186, IsPlaying = true, Position = 12 });
                Assert.AreEqual(Translations.Get(applied), page.SodaShareStatus.Text);
                Publish(replacement);
                Assert.IsNull(shared.CurrentLyrics);
                Assert.AreEqual(string.Empty, page.SodaShareStatus.Text);
                Publish(song);
                Assert.AreEqual(string.Empty, page.SodaShareStatus.Text);
            }

            Invoke(page, "ShowShareStatus", badLink);
            Publish(song with { Title = "C" });
            Assert.AreEqual(Translations.Get(badLink), page.SodaShareStatus.Text);
        }
        finally { Invoke(page, "DetachListeners"); }
        Assert.IsNull(changed.GetValue(media));
    }
}
