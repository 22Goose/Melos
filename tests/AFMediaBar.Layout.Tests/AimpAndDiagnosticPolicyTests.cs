using System.Reflection.PortableExecutable;
using System.Text;
using AFMediaBar.Classes.Services.Audio;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Services.Localization.Strings;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Pages;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class AimpAndDiagnosticPolicyTests
{
    [TestMethod]
    public void AimpRemoteInfoParsesOfficialAimp540HeaderLayoutAtOffset40()
    {
        var buffer = new byte[AimpMediaProvider.RemoteMapSize];
        BitConverter.GetBytes(1).CopyTo(buffer, 4); // Active = true
        BitConverter.GetBytes(320u).CopyTo(buffer, 8); // BitRate
        BitConverter.GetBytes(2u).CopyTo(buffer, 12); // Channels
        BitConverter.GetBytes(266_500u).CopyTo(buffer, 16); // Duration ms
        BitConverter.GetBytes(42_000_000L).CopyTo(buffer, 20); // FileSize (INT64)
        BitConverter.GetBytes(5u).CopyTo(buffer, 28); // FileMark
        BitConverter.GetBytes(44_100u).CopyTo(buffer, 32); // SampleRate
        BitConverter.GetBytes(3u).CopyTo(buffer, 36); // TrackNumber

        const string album = "叶惠美";
        const string artist = "周杰伦";
        const string date = "2003";
        const string fileName = @"D:\Music\晴天.flac";
        const string genre = "Pop";
        const string title = "晴天";

        // Official AIMP 5.40 apiRemote.h: 6 length DWORDs at offsets 40..60, followed by 24 reserved bytes (64..87), strings at 88.
        BitConverter.GetBytes((uint)album.Length).CopyTo(buffer, 40);
        BitConverter.GetBytes((uint)artist.Length).CopyTo(buffer, 44);
        BitConverter.GetBytes((uint)date.Length).CopyTo(buffer, 48);
        BitConverter.GetBytes((uint)fileName.Length).CopyTo(buffer, 52);
        BitConverter.GetBytes((uint)genre.Length).CopyTo(buffer, 56);
        BitConverter.GetBytes((uint)title.Length).CopyTo(buffer, 60);

        var payload = Encoding.Unicode.GetBytes(album + artist + date + fileName + genre + title);
        payload.CopyTo(buffer, 88);

        Assert.IsTrue(AimpMediaProvider.TryParseRemoteFileInfo(buffer, out var info));
        Assert.IsTrue(info.Active);
        Assert.AreEqual(266_500u, info.DurationMilliseconds);
        Assert.AreEqual(album, info.Album);
        Assert.AreEqual(artist, info.Artist);
        Assert.AreEqual(fileName, info.FileName);
        Assert.AreEqual(title, info.Title);
    }

    [TestMethod]
    public void AimpRemoteInfoRejectsOverflowingOrReservedOffsetBuffers()
    {
        var buffer = new byte[AimpMediaProvider.RemoteMapSize];
        Assert.IsFalse(AimpMediaProvider.TryParseRemoteFileInfo(buffer, out _));

        // Data written only to the deprecated reserved region (offset 64) must not be misread as string lengths.
        BitConverter.GetBytes(2u).CopyTo(buffer, 64);
        Encoding.Unicode.GetBytes("晴天").CopyTo(buffer, 88);
        Assert.IsFalse(AimpMediaProvider.TryParseRemoteFileInfo(buffer, out _));

        // Out-of-bounds AlbumLength at official offset 40 must be rejected.
        BitConverter.GetBytes(9999u).CopyTo(buffer, 40);
        Assert.IsFalse(AimpMediaProvider.TryParseRemoteFileInfo(buffer, out _));
    }

    [TestMethod]
    public void LxMusicStatusJsonParsesPlayingPausedAndStoppedStates()
    {
        const string playingJson = """
            {
              "status": "playing",
              "name": "晴天",
              "singer": "周杰伦",
              "albumName": "叶惠美",
              "duration": 269.5,
              "progress": 42.25,
              "playbackRate": 1.0,
              "picUrl": "https://example.com/cover.jpg",
              "lyricLineText": "故事的小黄花",
              "lyricLineAllText": "故事的小黄花\nThe little yellow flower in the story"
            }
            """;

        Assert.IsTrue(LxMusicMediaProvider.TryParseStatusJson(playingJson, out var playing));
        Assert.IsTrue(playing.IsPlaying);
        Assert.IsFalse(playing.IsStopped);
        Assert.AreEqual("晴天", playing.Name);
        Assert.AreEqual("周杰伦", playing.Singer);
        Assert.AreEqual("叶惠美", playing.AlbumName);
        Assert.AreEqual(269.5, playing.DurationSeconds, 0.001);
        Assert.AreEqual(42.25, playing.ProgressSeconds, 0.001);
        Assert.AreEqual("故事的小黄花", playing.LyricLineText);
        Assert.AreEqual("故事的小黄花\nThe little yellow flower in the story", playing.LyricLineAllText);

        const string stoppedJson = """{"status":"stoped","name":"晴天","singer":"周杰伦"}""";
        Assert.IsTrue(LxMusicMediaProvider.TryParseStatusJson(stoppedJson, out var stopped));
        Assert.IsFalse(stopped.IsPlaying);
        Assert.IsTrue(stopped.IsStopped);

        Assert.IsFalse(LxMusicMediaProvider.TryParseStatusJson("not-json", out _));
    }

    [TestMethod]
    public void NetEaseWindowCaptionFallbackParsesTrackAndRejectsStaticTitles()
    {
        Assert.IsTrue(NetEaseMediaProvider.TryParseWindowCaption("晴天 - 周杰伦", out var title, out var artist));
        Assert.AreEqual("晴天", title);
        Assert.AreEqual("周杰伦", artist);

        Assert.IsTrue(NetEaseMediaProvider.TryParseWindowCaption("Yellow - Live - Coldplay", out var liveTitle, out var liveArtist));
        Assert.AreEqual("Yellow - Live", liveTitle);
        Assert.AreEqual("Coldplay", liveArtist);

        Assert.IsFalse(NetEaseMediaProvider.TryParseWindowCaption("网易云音乐", out _, out _));
        Assert.IsFalse(NetEaseMediaProvider.TryParseWindowCaption("NetEase Cloud Music", out _, out _));
        Assert.IsFalse(NetEaseMediaProvider.TryParseWindowCaption("", out _, out _));
    }

    [TestMethod]
    public void Bug488_FilteredKugouWithoutASystemSessionCanBeAllowedFromDiagnostics()
    {
        var blocked = RunningPlayerDiagnosticPolicy.Evaluate(["KuGou"], ["KuGou"], [], [],
            new SmtcSourceFilterSettings(true, ["Spotify.exe"])).Single();
        Assert.AreEqual(PlayerDiagnosticState.FilteredByAllowList, blocked.State);
        Assert.AreEqual("KuGou.exe", blocked.SourceId);
        Assert.AreEqual("kugou", RunningPlayerDiagnosticPolicy.Evaluate(["KuGouConcept"], [], [], [],
            SmtcSourceFilterSettings.Default).Single().PlayerId);
        var allowed = new SmtcSourceFilterSettings(true, ["酷狗音乐"]);
        Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(blocked.SourceId, allowed));
        Assert.AreEqual(0, RunningPlayerDiagnosticPolicy.Evaluate(["KuGou"], ["KuGou"], ["KuGou.exe"], [], allowed).Count);
    }

    [TestMethod]
    public void Bug502_OnlyAnActiveNetEaseMainProcessCanProve32BitPlayback()
    {
        var active = new Dictionary<uint, string> { [11] = "CloudMusic", [22] = "other" };
        bool Check(int windowOwner, bool? result) => RunningPlayerDiagnosticService.IsActive32BitNetEaseHost(
            windowOwner, active, pid => { Assert.AreEqual(11u, pid); return result; });

        Assert.IsTrue(Check(11, true));
        Assert.IsFalse(Check(11, false));
        Assert.IsFalse(Check(11, null)); // Access denied or exited.
        Assert.IsFalse(Check(12, true)); // Same-name audio helper, different main-window owner.
        Assert.IsFalse(Check(22, true));
        Assert.IsFalse(Check(0, true));
        Assert.IsNull(AudioProcessInfoService.Is32BitProcess(0));
        Assert.IsTrue(AudioProcessInfoService.Is32BitGuest(Machine.I386, Machine.Amd64));
        Assert.IsTrue(AudioProcessInfoService.Is32BitGuest(Machine.I386, Machine.Arm64));
        Assert.IsFalse(AudioProcessInfoService.Is32BitGuest(Machine.Amd64, Machine.Arm64));
        Assert.IsFalse(AudioProcessInfoService.Is32BitGuest(Machine.Unknown, Machine.Amd64));
        Assert.IsFalse(AudioProcessInfoService.Is32BitGuest(Machine.I386, Machine.Unknown));
    }

    [TestMethod]
    public void Bug688_ClassicITunesExplainsOnlyConfirmedFailuresAndPreservesSpecificActions()
    {
        const string repair = "Media.Diagnostic.Guide.ITunesRepair";
        const string permissions = "Media.Diagnostic.Guide.ITunesPermissions";
        var presence = new RunningPlayerDiagnosticService.Presence(["iTunes"], ["iTunes"], false);
        var normal = SmtcSourceFilterSettings.Default;
        var blocked = new SmtcSourceFilterSettings(true, ["Spotify.exe"]);
        string Guide(string? status) => presence.Evaluate([], [], normal, [], status).Single().NextStepKey;
        Assert.AreEqual(repair, Guide("itunes.typeLibraryMissing"));
        Assert.AreEqual(repair, Guide("itunes.notRegistered"));
        Assert.AreEqual(permissions, Guide("itunes.accessDenied"));
        Assert.AreEqual("Media.Diagnostic.Guide.ITunes", Guide("itunes.noTrack"));
        Assert.AreEqual(Guide(null), Guide("itunes.busy"));
        Assert.AreEqual(0, presence.Evaluate(["iTunes.exe"], [], normal, [], "itunes.notRegistered").Count);
        Assert.AreEqual("Panel.Connect.TitlePendingHint",
            presence.Evaluate([], [], normal, ["iTunes.SMTC"], "itunes.accessDenied").Single().NextStepKey);
        var disallowed = presence.Evaluate([], [], blocked, [], "itunes.notRegistered").Single();
        Assert.AreEqual(RunningPlayerDiagnosticPolicy.FilteredByAllowListGuideKey, disallowed.NextStepKey);
        Assert.AreEqual("iTunes.exe", disallowed.SourceId);
        foreach (var register in new Action<LanguageTable>[] { StringsZhHans.Register, StringsZhHant.Register, StringsEn.Register })
        {
            var table = new LanguageTable();
            register(table);
            var strings = table.Build();
            StringAssert.Contains(strings[repair], "iTunes");
            StringAssert.Contains(strings[permissions], "Melos");
        }
    }

    [TestMethod]
    public void Bug502_BitnessAdviceNeverReplacesWorkingSessionsOrSpecificRecoverySteps()
    {
        const string key = RunningPlayerDiagnosticPolicy.NetEase32BitGuideKey;
        var allowed = SmtcSourceFilterSettings.Default;
        var blocked = new SmtcSourceFilterSettings(true, ["Spotify.exe"]);
        var missing = RunningPlayerDiagnosticPolicy.Evaluate(["cloudmusic", "Spotify"], ["cloudmusic", "Spotify"],
            [], [], allowed, activeNetEaseIs32Bit: true);
        var netEase = missing.Single(player => player.PlayerId == "netease");
        Assert.AreEqual(PlayerDiagnosticState.PlayingWithoutSmtc, netEase.State);
        Assert.AreEqual(key, netEase.NextStepKey);
        var panel = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, missing, [], false, "netease");
        Assert.AreEqual(ConnectionPanelState.PlayingWithoutSmtc, panel.State);
        Assert.AreEqual(key, panel.Diagnostic?.NextStepKey);
        StringAssert.Contains(new RunningPlayerDiagnosticItem(netEase).GuideText, "64");
        Assert.AreEqual("Media.Diagnostic.Guide.Spotify", missing.Single(player => player.PlayerId == "spotify").NextStepKey);
        Assert.AreNotEqual(key, RunningPlayerDiagnosticPolicy.Evaluate(["cloudmusic"], [], [], [], allowed,
            activeNetEaseIs32Bit: true).Single().NextStepKey);

        foreach (var source in new[] { "cloudmusic", "cloudmusic.exe" })
        {
            Assert.AreEqual(0, RunningPlayerDiagnosticPolicy.Evaluate(["cloudmusic"], ["cloudmusic"], [source],
                [source], allowed, activeNetEaseIs32Bit: true).Count);
            Assert.AreEqual("Panel.Connect.TitlePendingHint", RunningPlayerDiagnosticPolicy.Evaluate(
                ["cloudmusic"], ["cloudmusic"], [], [source], allowed, [source], true).Single().NextStepKey);
            Assert.AreNotEqual(key, RunningPlayerDiagnosticPolicy.Evaluate(["cloudmusic"], ["cloudmusic"],
                [], [source], allowed, activeNetEaseIs32Bit: true).Single().NextStepKey);
            Assert.AreEqual(RunningPlayerDiagnosticPolicy.FilteredByAllowListGuideKey, RunningPlayerDiagnosticPolicy.Evaluate(
                ["cloudmusic"], ["cloudmusic"], [], [source], blocked, activeNetEaseIs32Bit: true).Single().NextStepKey);
        }
        Assert.AreNotEqual(key, RunningPlayerDiagnosticPolicy.Evaluate(["cloudmusic"], ["cloudmusic"],
            [], [], blocked, activeNetEaseIs32Bit: true).Single().NextStepKey);
    }

    [TestMethod]
    public void Bug502_AllLanguagesOffer64BitOnlyInTheSpecificNetEaseGuide()
    {
        foreach (var register in new Action<LanguageTable>[] { StringsZhHans.Register, StringsZhHant.Register, StringsEn.Register })
        {
            var table = new LanguageTable();
            register(table);
            var strings = table.Build();
            var advice = strings[RunningPlayerDiagnosticPolicy.NetEase32BitGuideKey];
            StringAssert.Contains(advice, "32");
            StringAssert.Contains(advice, "64");
            StringAssert.Contains(advice, strings["Media.Diagnostic.Refresh"]);
            Assert.IsFalse(strings["Media.Diagnostic.Guide.NetEase"].Contains("64", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void RunningPlayerDiagnosticDistinguishesAllFourStatesAndPopulatesSourceId()
    {
        var unconnected = RunningPlayerDiagnosticPolicy.Evaluate(
            runningProcessNames: ["cloudmusic", "foobar2000", "Spotify", "KuGou"],
            audioSessionProcessNames: ["cloudmusic"],
            activeSessionSourceIds: ["Spotify.exe"],
            discoveredSourceIds: ["Spotify.exe", "KuGou.exe"],
            filterSettings: SmtcSourceFilterSettings.Default,
            emptyTitleSessionSourceIds: ["KuGou.exe"]);

        Assert.AreEqual(3, unconnected.Count);
        // Active WASAPI audio session is prioritized first as PlayingWithoutSmtc.
        Assert.AreEqual("netease", unconnected[0].PlayerId);
        Assert.IsTrue(unconnected[0].HasAudioSession);
        Assert.IsFalse(unconnected[0].IsFilteredByAllowList);
        Assert.AreEqual(PlayerDiagnosticState.PlayingWithoutSmtc, unconnected[0].State);
        Assert.AreEqual("cloudmusic", unconnected[0].SourceId);
        Assert.AreEqual("Media.Diagnostic.Guide.NetEase", unconnected[0].GuideKey);

        // Connected session with empty title is NOT dropped and reports ConnectedEmptyTitle.
        Assert.AreEqual("kugou", unconnected[1].PlayerId);
        Assert.AreEqual(PlayerDiagnosticState.ConnectedEmptyTitle, unconnected[1].State);
        Assert.AreEqual("KuGou.exe", unconnected[1].SourceId);

        // Idle process with no active audio reports RunningWithoutSmtc.
        Assert.AreEqual("foobar2000", unconnected[2].PlayerId);
        Assert.IsFalse(unconnected[2].HasAudioSession);
        Assert.AreEqual(PlayerDiagnosticState.RunningWithoutSmtc, unconnected[2].State);
        Assert.AreEqual("Media.Diagnostic.Guide.Foobar2000", unconnected[2].GuideKey);

        // Filtered-out discovered player gets FilteredByAllowList + exact SourceId + allow-list guide.
        var filtered = RunningPlayerDiagnosticPolicy.Evaluate(
            runningProcessNames: ["QQMusic"],
            audioSessionProcessNames: ["QQMusic"],
            activeSessionSourceIds: [],
            discoveredSourceIds: ["Tencent.QQMusic"],
            filterSettings: new SmtcSourceFilterSettings(true, ["Spotify.exe"]));

        Assert.AreEqual(1, filtered.Count);
        Assert.IsTrue(filtered[0].IsFilteredByAllowList);
        Assert.AreEqual(PlayerDiagnosticState.FilteredByAllowList, filtered[0].State);
        Assert.AreEqual("Tencent.QQMusic", filtered[0].SourceId);
        Assert.AreEqual(RunningPlayerDiagnosticPolicy.FilteredByAllowListGuideKey, filtered[0].GuideKey);
    }
}
