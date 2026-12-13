using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Services.Localization.Strings;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>按真实权限、会话和歌名决定接入提示。 / Connection guidance reflects permission, available sessions, and metadata.</summary>
[TestClass]
public sealed class ConnectionGuideAccuracyTests
{
    private static MediaSessionOption Option(string id, bool selected = false, bool playing = true) =>
        new(id, id, MediaSourceNameFormatter.GetDisplayName(id, "Unknown"), playing, selected, IsBrowser: MediaSourceKindPolicy.IsBrowser(id));

    [TestMethod]
    public void Bug290_AllowingTabsShowsTheNextAvailableStepWithoutChangingPermissions()
    {
        var chrome = Option("Chrome.exe", playing: false);
        var edge = new MediaSourceDescriptor("msedge.exe", "Edge", null, null);
        var blocked = new SmtcSourceFilterSettings(true, ["Spotify.exe"], true);
        var allowed = new SmtcSourceFilterSettings(true, ["Chrome.exe"], true);
        var enabled = new SmtcSourceFilterSettings(false, [], true);

        Assert.AreEqual("Panel.Connect.WebGuide", ConnectionPanelStatePolicy.WebGuideKey(allowed with { AllowOtherMediaSources = false }, [chrome], []));
        Assert.AreEqual("Panel.Connect.WebEnabled", ConnectionPanelStatePolicy.WebGuideKey(enabled, [], []));
        Assert.AreEqual("Panel.Connect.WebAllowList", ConnectionPanelStatePolicy.WebGuideKey(blocked, [], [edge]));
        Assert.AreEqual("Panel.Connect.WebAllowList", ConnectionPanelStatePolicy.WebGuideKey(blocked, [chrome], []));
        Assert.AreEqual("Panel.Connect.WebAllowList", ConnectionPanelStatePolicy.WebGuideKey(allowed, [], [edge]));
        Assert.AreEqual("Panel.Connect.WebEnabled", ConnectionPanelStatePolicy.WebGuideKey(allowed, [], []));
        Assert.AreEqual("Panel.Connect.WebReady", ConnectionPanelStatePolicy.WebGuideKey(allowed, [chrome], [edge]));
        Assert.AreEqual("Panel.Connect.WebReady", ConnectionPanelStatePolicy.WebGuideKey(enabled, [chrome], []));
        Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(edge.SourceId, allowed));
        Assert.IsTrue(MediaSourceKindPolicy.IsExcludedFromAutomaticSelection(chrome.SourceId, null, true));
    }

    [TestMethod]
    [DataRow("Chrome._crx_cinhimbnkkaeohfgghhklpknlkffjgod")]
    [DataRow("MSEdge._crx_mlagnjgnlogjknoojlbndlaohlggdfip")]
    [DataRow("YouTubeMusic.Web")]
    public void Bug290_ARecognizedMusicApplicationDoesNotProveARegularTabIsAvailable(string source)
    {
        var dedicated = Option(source);
        Assert.IsTrue(MediaSourceKindPolicy.IsDedicatedMusicWebApp(source));
        Assert.AreEqual("Panel.Connect.WebEnabled",
            ConnectionPanelStatePolicy.WebGuideKey(new(false, [], true), [dedicated], []));
        Assert.AreEqual("Panel.Connect.WebAllowList",
            ConnectionPanelStatePolicy.WebGuideKey(new(true, [source], true), [dedicated], []));
    }

    [TestMethod]
    public void Bug290_EnabledGuidanceDoesNotReferToARemovedButtonInAnyLanguage()
    {
        foreach (var register in new Action<LanguageTable>[] { StringsZhHans.Register, StringsZhHant.Register, StringsEn.Register })
        {
            var table = new LanguageTable();
            register(table);
            var strings = table.Build();
            string enable = strings["Panel.Connect.EnableWebSources"];
            StringAssert.Contains(strings["Panel.Connect.WebGuide"], enable);
            StringAssert.Contains(strings["Panel.Connect.WebEnabled"], strings["Panel.Connect.CopyFlagsUrl"]);
            foreach (var key in new[] { "Panel.Connect.WebEnabled", "Panel.Connect.WebReady", "Panel.Connect.WebAllowList" })
            {
                Assert.IsFalse(strings[key].Contains(enable, StringComparison.Ordinal));
                StringAssert.Contains(strings[key], strings["Common.SwitchMediaSource"]);
            }
            StringAssert.Contains(strings["Panel.Connect.WebAllowList"], strings["Panel.Connect.OpenAllowList"]);
            StringAssert.Contains(strings["Panel.Connect.OpenAllowListLabel"], strings["Panel.Connect.OpenAllowList"]);
            StringAssert.Contains(strings["Panel.Connect.TitlePendingHint"], strings["Panel.Connect.OtherPlayers"]);
            Assert.AreNotEqual(strings["Panel.Connect.PlayerChoiceHint"], strings["Panel.Connect.BrowserPlayingHint"]);
        }
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public void Bug291_TheOnlySelectedPlayerWithNoTitleCanReturnFromOtherPlayers(bool playing, bool manual)
    {
        var cider = Option("Cider.exe", selected: true, playing: playing);
        var snapshot = MediaSnapshot.Disconnected with { SourceId = cider.SourceId, IsConnected = true, IsPlaying = playing, Title = "" };
        var diagnostics = RunningPlayerDiagnosticPolicy.Evaluate(["Cider"], ["Cider"], [], [cider.SourceId], SmtcSourceFilterSettings.Default);
        var resolution = ConnectionPanelStatePolicy.Resolve(snapshot, diagnostics, [cider], manual);
        Assert.IsTrue(resolution.ShowFullGuideOverlay);
        Assert.AreEqual(cider.DisplayName, resolution.UntitledPlayer);
        Assert.AreEqual(manual, resolution.ShowRestoreAutoFollow);
        var picker = resolution.WithPlayerPicker(true);
        Assert.AreEqual(ConnectionPanelState.NoPlayerDetected, picker.State);
        Assert.IsTrue(picker.CanChooseOtherPlayer);
        Assert.AreSame(resolution, resolution.WithPlayerPicker(false));
        var recovered = ConnectionPanelStatePolicy.Resolve(snapshot with { Title = "Song" }, [], [cider], manual);
        Assert.IsFalse(recovered.ShowFullGuideOverlay);
    }

    [TestMethod]
    public void Bug291_OnlyOtherPlayingBrowserCandidatesUseTheBrowserHint()
    {
        var current = Option("Cider.exe", selected: true);
        var other = Option("AIMP.exe");
        var browser = Option("Chrome.exe");
        var stale = browser with { IsPlaying = false, IsClaimedPlaying = true, TrackTitle = "Web audio" };
        var snapshot = MediaSnapshot.Disconnected with { IsConnected = true, SourceId = current.SourceId };
        var resolution = ConnectionPanelStatePolicy.Resolve(snapshot, [], [current, other], false);
        Assert.IsNull(resolution.UntitledPlayer);
        Assert.AreEqual("Panel.Connect.PlayerChoiceHint", ConnectionPanelStatePolicy.SourceChoiceHint([current]));
        Assert.AreEqual("Panel.Connect.PlayerChoiceHint", ConnectionPanelStatePolicy.SourceChoiceHint([current, other]));
        var verifiedWeb = Option("YouTubeMusic.Web") with { IsBrowser = true };
        Assert.AreEqual("Panel.Connect.PlayerChoiceHint", ConnectionPanelStatePolicy.SourceChoiceHint([current, verifiedWeb]));
        Assert.AreEqual("Panel.Connect.PlayerChoiceHint", ConnectionPanelStatePolicy.SourceChoiceHint([current, other, browser]));
        Assert.AreEqual("Panel.Connect.BrowserPlayingHint", ConnectionPanelStatePolicy.SourceChoiceHint([current, stale]));
        Assert.AreEqual("Panel.Connect.BrowserPlayingHint", ConnectionPanelStatePolicy.SourceChoiceHint([current, browser]));
        Assert.AreEqual("Panel.Connect.PlayerChoiceHint", ConnectionPanelStatePolicy.SourceChoiceHint([browser with { IsSelected = true }, other]));
    }
}
