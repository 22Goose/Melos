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
