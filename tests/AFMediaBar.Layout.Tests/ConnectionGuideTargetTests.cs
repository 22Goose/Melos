using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>指定播放器后只接受对应来源的有效曲目。 / A named guide waits for a titled track from its own player.</summary>
[TestClass]
public sealed class ConnectionGuideTargetTests
{
    [TestMethod]
    [DataRow("lxmusic", "lx-music-desktop.exe")]
    [DataRow("lxmusic", "cn.toside.music")]
    [DataRow("aimp", "AIMP.exe")]
    [DataRow("netease", "cloudmusic.exe")]
    [DataRow("netease", "music.163")]
    [DataRow("qqmusic", "QQMusic.exe")]
    [DataRow("spotify", "Chrome._crx_mlagnjgnlogjknoojlbndlaohlggdfip")]
    [DataRow("kugou", "KGMusic.exe")]
    [DataRow("sodamusic", "qishui.exe")]
    [DataRow("foobar2000", "foobar2000.exe")]
    [DataRow("musicbee", "MusicBee.exe")]
    [DataRow("potplayer", "PotPlayerMini64.exe")]
    [DataRow("vlc", "vlc.exe")]
    public void Bug297_APlayerGuideAcceptsOnlyThatPlayersConnectedTitle(string guide, string source)
    {
        var track = MediaSnapshot.Disconnected with { IsConnected = true, Title = "Track A", SourceId = source };
        Assert.IsTrue(ConnectionPanelStatePolicy.HasGuideTitle(track, guide));
        Assert.IsFalse(ConnectionPanelStatePolicy.HasGuideTitle(track with { Title = "  " }, guide));
        Assert.IsFalse(ConnectionPanelStatePolicy.HasGuideTitle(track with { IsConnected = false }, guide));
        Assert.IsFalse(ConnectionPanelStatePolicy.HasGuideTitle(track with { SourceId = "Cider.exe" }, guide));
        Assert.IsFalse(ConnectionPanelStatePolicy.HasGuideTitle(track with { SourceId = "Chrome.exe" }, guide));
        Assert.IsTrue(ConnectionPanelStatePolicy.HasGuideTitle(track, null));
    }

    [TestMethod]
    public void Bug297_UnrelatedPlayingSessionsCannotOverrideWaitingOrEraseTheReturnPath()
    {
        var active = MediaSnapshot.Disconnected with { IsConnected = true, Title = "Other song", SourceId = "Cider.exe" };
        var current = new MediaSessionOption("one", active.SourceId, "Cider", true, true, active.Title);
        var other = new MediaSessionOption("two", "Chrome.exe", "Chrome", true, false, "Tab", IsBrowser: true);
        var lx = new MediaSessionOption("three", "lx-music-desktop.exe", "LX Music", true, false);

        ConnectionPanelResolution Resolve(MediaSnapshot snapshot, bool choosingOther, MediaSessionOption candidate) =>
            ConnectionPanelStatePolicy.ResolveGuide(snapshot, [], [current, other, candidate], false, null,
                forceGuideOpen: false, choosingOtherPlayer: choosingOther, target: "lxmusic");

        var waiting = Resolve(active, false, lx);
        Assert.IsTrue(waiting.ShowFullGuideOverlay);
        Assert.AreEqual(ConnectionPanelState.NoPlayerDetected, waiting.State);
        Assert.IsNull(waiting.TargetChoices);
        var ready = Resolve(active, false, lx with { TrackTitle = "New title" });
        Assert.AreEqual("three", ready.TargetChoices!.Single().Key);
        Assert.IsTrue(ready.CanChooseOtherPlayer);

        var picker = Resolve(active with { Title = "" }, true, lx);
        Assert.AreEqual(ConnectionPanelState.NoPlayerDetected, picker.State);
        Assert.AreEqual("Cider", picker.UntitledPlayer);
        Assert.IsTrue(picker.CanChooseOtherPlayer);

        var diagnostics = RunningPlayerDiagnosticPolicy.Evaluate(["AIMP"], [], [], [], SmtcSourceFilterSettings.Default);
        var recommendation = ConnectionPanelStatePolicy.ResolveGuide(MediaSnapshot.Disconnected, diagnostics, [], false,
            "aimp", forceGuideOpen: true, choosingOtherPlayer: true, target: "lxmusic");
        Assert.AreEqual("aimp", recommendation.Diagnostic?.PlayerId);
        Assert.IsTrue(recommendation.CanChooseOtherPlayer);
    }

    [TestMethod]
    public void Bug454_AudioDoesNotOverrideTheAllowListAndAnAllowedTitleClearsTheWarning()
    {
        const string source = "SpotifyAB.SpotifyMusic!App";
        var filter = new SmtcSourceFilterSettings(true, ["SodaMusic.exe"]);
        var blocked = RunningPlayerDiagnosticPolicy.Evaluate(["Spotify"], ["Spotify"], [], [source], filter);
        var resolution = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, blocked, [], false);
        Assert.AreEqual(ConnectionPanelState.FilteredByAllowList, resolution.State);
        Assert.AreEqual(source, resolution.Diagnostic?.SourceId);
        Assert.AreEqual(RunningPlayerDiagnosticPolicy.FilteredByAllowListGuideKey, resolution.Diagnostic?.NextStepKey);

        var allowed = filter with { AllowedSourceIds = [source] };
        var empty = RunningPlayerDiagnosticPolicy.Evaluate(["Spotify"], ["Spotify"], [], [source], allowed, [source]);
        Assert.AreEqual(ConnectionPanelState.ConnectedEmptyTitle,
            ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, empty, [], false).State);
        var recovered = RunningPlayerDiagnosticPolicy.Evaluate(["Spotify"], ["Spotify"], [source], [source], allowed, [source]);
        Assert.AreEqual(0, recovered.Count);
    }

    [TestMethod]
    public void Bug454_AnUntitledSessionCanArriveBeforeTheScanWithoutOverridingAnotherGuide()
    {
        var current = new MediaSessionOption("one", "Spotify.exe", "Spotify", true, true, " ");
        var snapshot = MediaSnapshot.Disconnected with { IsConnected = true, SourceId = current.SourceId, Title = " " };
        var stale = RunningPlayerDiagnosticPolicy.Evaluate(["SodaMusic", "Spotify"], ["SodaMusic", "Spotify"], [], [], default);

        var pending = ConnectionPanelStatePolicy.Resolve(snapshot, stale, [current], true);
        Assert.AreEqual(ConnectionPanelState.ConnectedEmptyTitle, pending.State);
        Assert.AreEqual("Spotify", pending.UntitledPlayer);
        Assert.AreEqual("spotify", pending.Diagnostic?.PlayerId);
        var otherOnly = stale.Where(item => item.PlayerId != "spotify").ToArray();
        var fresh = ConnectionPanelStatePolicy.Resolve(snapshot, otherOnly, [current], true);
        Assert.AreEqual("Spotify", fresh.UntitledPlayer);
        Assert.IsNull(fresh.Diagnostic);
        var oldSelection = new MediaSessionOption("previous", "Cider.exe", "Cider", false, true);
        var switched = ConnectionPanelStatePolicy.Resolve(snapshot with { SourceName = "Spotify" }, [], [oldSelection], true);
        Assert.AreEqual("Spotify", switched.UntitledPlayer);
        var direct = ConnectionPanelStatePolicy.ResolveGuide(snapshot, [], [current], true, null, true, false, "spotify");
        Assert.AreEqual("Spotify", direct.UntitledPlayer);

        var other = ConnectionPanelStatePolicy.ResolveGuide(snapshot, stale, [current], true, null, true, false, "sodamusic");
        Assert.AreEqual(ConnectionPanelState.PlayingWithoutSmtc, other.State);
        Assert.IsNull(other.UntitledPlayer);
        var titled = current with { Key = "second", TrackTitle = "Track", IsSelected = false };
        var choices = ConnectionPanelStatePolicy.ResolveGuide(snapshot, stale, [current, titled], true, null, true, false, "spotify");
        Assert.AreEqual("second", choices.TargetChoices!.Single().Key);
        var ready = ConnectionPanelStatePolicy.Resolve(snapshot with { Title = "Track" }, stale, [current], true);
        Assert.IsFalse(ready.ShowFullGuideOverlay);
        Assert.AreEqual(ConnectionPanelState.ConnectedWithTitle, ready.State);
    }

    [TestMethod]
    public void Bug297_MatchingChoicesNeedTheirOwnKeyAndTitleAndMustNotAlreadyBeSelected()
    {
        var first = new MediaSessionOption("first", "lx-music-desktop.exe", "LX Music", true, false, "Track A");
        var second = first with { Key = "second", SourceId = "cn.toside.music", TrackTitle = "Track B", IsPlaying = false };
        var choices = ConnectionPanelStatePolicy.GuideChoices("lxmusic",
        [
            first,
            first with { Key = "selected", IsSelected = true },
            first with { Key = "waiting", TrackTitle = " " },
            first with { Key = "wrong-player", SourceId = "AIMP.exe" },
            first with { Key = "tab", SourceId = "Chrome.exe", IsBrowser = true },
            second
        ]);

        CollectionAssert.AreEqual(new[] { first, second }, choices.ToArray());
        Assert.IsTrue(MediaSourceKindPolicy.IsExcludedFromAutomaticSelection("Chrome.exe", null, true));
    }
}
