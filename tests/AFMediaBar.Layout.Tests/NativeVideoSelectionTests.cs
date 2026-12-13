using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Media;
using static AFMediaBar.Classes.Services.MediaSessionSelectionService;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class NativeVideoSelectionTests
{
    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NativeVideoQuarkDouyinAndBrowsersCannotBeatMusicOrAutoConnectAlone(bool allowOtherMediaSources)
    {
        var quarkDrive = Candidate("QuarkCloudDrive", null, plays: true, focused: true, allowOtherMediaSources);
        var mislabeledQuarkDrive = Candidate("QuarkCloudDrive", MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources);
        var quarkBrowser = Candidate("quark.exe", MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources);
        var douyin = Candidate("douyin.exe", MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources);
        var chrome = Candidate("chrome.exe", MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources);
        var unknownVideo = Candidate("PotPlayerMini64.exe", MediaPlaybackType.Video, plays: true, focused: true, allowOtherMediaSources);

        foreach (var rejected in new[] { quarkDrive, mislabeledQuarkDrive, quarkBrowser, douyin, chrome, unknownVideo })
        {
            foreach (var plays in new[] { true, false })
            {
                var qq = Candidate("Tencent.QQMusic", MediaPlaybackType.Music, plays, focused: false, allowOtherMediaSources);
                Assert.AreEqual(1, ResolveAutomaticIndex([rejected, qq]));
                Assert.AreEqual(0, ResolveAutomaticIndex([qq, rejected]));
            }

            Assert.AreEqual(-1, ResolveAutomaticIndex([rejected]));
        }
    }

    [TestMethod]
    public void DefaultModeRejectsOtherPlayersWhileOptInAllowsNonVideoAudioWithoutAutoFollowingBrowsers()
    {
        var appleMusic = Candidate("MSEdge.music.apple.com", MediaPlaybackType.Video, plays: true, focused: false, allowOtherMediaSources: false);
        var spotify = Candidate("Spotify.exe", MediaPlaybackType.Music, plays: true, focused: false, allowOtherMediaSources: false);
        var quark = Candidate("QuarkCloudDrive", MediaPlaybackType.Video, plays: true, focused: true, allowOtherMediaSources: false);
        foreach (var player in new[] { appleMusic, spotify })
            Assert.AreEqual(1, ResolveAutomaticIndex([quark, player]));

        // Default off: browsers and unlisted players are excluded from automatic selection even when claiming Music.
        foreach (var source in new[] { "chrome.exe", "PotPlayerMini64.exe", "vlc.exe", "GenericMusicApp" })
        {
            var candidate = Candidate(source, MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources: false);
            Assert.AreEqual(-1, ResolveAutomaticIndex([quark, candidate]));
        }

        // Opt-in on: non-video unlisted audio players can connect when no supported player is active,
        // while generic browsers, video streams, Quark, and Douyin remain excluded from auto-selection.
        var potAudio = Candidate("PotPlayerMini64.exe", MediaPlaybackType.Music, plays: true, focused: false, allowOtherMediaSources: true);
        var vlcUntyped = Candidate("vlc.exe", null, plays: true, focused: false, allowOtherMediaSources: true);
        Assert.AreEqual(1, ResolveAutomaticIndex([quark, potAudio]));
        Assert.AreEqual(1, ResolveAutomaticIndex([quark, vlcUntyped]));

        var potVideo = Candidate("PotPlayerMini64.exe", MediaPlaybackType.Video, plays: true, focused: true, allowOtherMediaSources: true);
        var chromeOptIn = Candidate("chrome.exe", MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources: true);
        Assert.AreEqual(-1, ResolveAutomaticIndex([quark, potVideo]));
        Assert.AreEqual(-1, ResolveAutomaticIndex([quark, chromeOptIn]));
    }

    [TestMethod]
    public void PausedQqCannotSwitchToExcludedVideoAndManualSelectionStaysPinned()
    {
        var grace = TimeSpan.FromSeconds(1);
        var prior = new MediaAutoSwitchSignals(true, false, false, false, false, true, true, grace, grace);
        Assert.AreEqual(MediaAutoSwitchDecision.Switch, MediaAutoSwitchPolicy.Resolve(prior));
        var actualVideoCandidate = Candidate("QuarkCloudDrive", MediaPlaybackType.Music, plays: true, focused: true, allowOtherMediaSources: true);
        Assert.AreEqual(MediaAutoSwitchDecision.Stay,
            MediaAutoSwitchPolicy.Resolve(prior with { HasPlayingReplacement = actualVideoCandidate.IsUsable }));
        Assert.AreEqual(MediaAutoSwitchDecision.Stay,
            MediaAutoSwitchPolicy.Resolve(prior with { IsManualSelection = true }));
    }

    [TestMethod]
    public async Task DefaultBlocksOtherSourcesAndOptInUnlocksManualSwitchingWhileQuarkCloudDriveStaysBlocked()
    {
        var defaultFilter = SmtcSourceFilterSettings.Default;
        var optInFilter = new SmtcSourceFilterSettings(Enabled: false, AllowedSourceIds: [], AllowOtherMediaSources: true);

        // Quark Cloud Drive is always blocked even when other media sources are enabled.
        foreach (var alwaysBlocked in new[] { "QuarkCloudDrive", "quark_cloud_drive.exe" })
        {
            Assert.IsTrue(MediaSourceKindPolicy.IsAlwaysBlockedSource(alwaysBlocked));
            Assert.IsTrue(MediaSourceKindPolicy.IsBlockedSource(alwaysBlocked, allowOtherMediaSources: false));
            Assert.IsTrue(MediaSourceKindPolicy.IsBlockedSource(alwaysBlocked, allowOtherMediaSources: true));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(alwaysBlocked, defaultFilter));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(alwaysBlocked, optInFilter));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(alwaysBlocked, new SmtcSourceFilterSettings(true, [alwaysBlocked], AllowOtherMediaSources: true)));
            var saved = new SmtcSourceFilterSettings(true, [alwaysBlocked, "Tencent.QQMusic"], AllowOtherMediaSources: true).Normalize();
            CollectionAssert.AreEqual(new[] { "Tencent.QQMusic" }, saved.AllowedSourceIds!.ToArray());
            Assert.AreEqual(0, (await NativeMediaTransport.FindCurrentAsync(alwaysBlocked, optInFilter)).Length);
        }

        // Browsers and unlisted players are blocked by default, but unlocked for manual switching and allow-listing on opt-in.
        foreach (var optInSource in new[] { "chrome.exe", "firefox.exe", "msedge.exe", "GenericMusicApp", "vlc.exe", "PotPlayerMini64.exe" })
        {
            Assert.IsTrue(MediaSourceKindPolicy.IsBlockedSource(optInSource, allowOtherMediaSources: false));
            Assert.IsFalse(MediaSourceKindPolicy.IsBlockedSource(optInSource, allowOtherMediaSources: true));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(optInSource, defaultFilter));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(optInSource, new SmtcSourceFilterSettings(true, [optInSource], AllowOtherMediaSources: false)));
            Assert.AreEqual(0, (await NativeMediaTransport.FindCurrentAsync(optInSource, defaultFilter)).Length);

            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(optInSource, optInFilter));
            var allowListed = new SmtcSourceFilterSettings(true, [optInSource, "Tencent.QQMusic"], AllowOtherMediaSources: true).Normalize();
            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(optInSource, allowListed));
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("Spotify.exe", allowListed));
        }

        // Supported music apps and verified YouTube Music web sources are always allowed by default.
        foreach (var supported in new[] { "Tencent.QQMusic", "cloudmusic.exe", "AppleMusic", "Spotify.exe", "YouTubeMusic.Web:chrome", "MusicBee.exe", "MusicPlayer2.exe" })
        {
            Assert.IsTrue(MediaSourceKindPolicy.IsSupportedMusicSource(supported));
            Assert.IsFalse(MediaSourceKindPolicy.IsBlockedSource(supported, allowOtherMediaSources: false));
            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(supported, defaultFilter));
            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(supported, new SmtcSourceFilterSettings(true, [supported])));
        }
    }

    private static AutomaticSelectionCandidate Candidate(
        string id,
        MediaPlaybackType? type,
        bool plays,
        bool focused,
        bool allowOtherMediaSources) =>
        new(!MediaSourceKindPolicy.IsExcludedFromAutomaticSelection(id, type, allowOtherMediaSources),
            MediaSourceKindPolicy.IsBrowser(id), plays, plays, focused);
}
