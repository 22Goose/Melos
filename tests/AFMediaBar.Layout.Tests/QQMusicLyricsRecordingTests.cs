using System.Net;
using System.Net.Http;
using System.Text;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;
using Lyricify.Lyrics.Searchers;
using Lyricify.Lyrics.Searchers.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class QQMusicLyricsRecordingTests
{
    private static readonly LyricsRequest Request =
        new("假贵族（The Guilt）", "门尼", "门尼Ⅲ：贵族", 220.25, null);

    [TestMethod]
    public void Bug499_QQKanjiOnlyTitleRequiresAlbumArtistsAndCloseDuration()
    {
        var request = new LyricsRequest("打上花火（烟花）", "DAOKO、米津玄師", "打上花火", 289.334, null);
        var song = new QQMusicDesktopCatalog.Song(1, "mid", "打上花火", null, 289,
            [new("DAOKO", null), new("米津玄師", null)], new("打上花火", null));
        var detail = new QQMusicSearchResult("打上花火", ["DAOKO", "米津玄師"], "打上花火", null, 289000, "1", "mid");
        Assert.AreEqual("打上花火 DAOKO、米津玄師", QQMusicDesktopCatalog.BuildAlbumFreeQuery(request));
        Assert.IsNotNull(QQMusicDesktopCatalog.SelectRecording(request, [song]).Candidate);
        Assert.IsTrue(QQMusicCatalogLookup.MatchesRecording(request, detail));
        foreach (var invalid in new[] {
            request with { Album = "" }, request with { Album = "别的专辑" }, request with { Artist = "DAOKO" },
            request with { Title = "打上花火（伴奏）" }, request with { Title = "烟花" },
            request with { DurationSeconds = 290.5 }, request with { DurationSeconds = null },
            request with { MatchStrictness = AFMediaBar.Classes.Settings.LyricsMatchStrictness.Exact } })
        {
            Assert.IsNull(QQMusicDesktopCatalog.SelectRecording(invalid, [song]).Candidate);
            Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(invalid, detail));
        }
    }

    [TestMethod]
    [DataRow("假贵族(The Guilt)", "门尼", "门尼Ⅲ：贵族", 220, true)]
    [DataRow("假贵族（The Guilt） (Live)", "门尼", "门尼Ⅲ：贵族", 220, false)]
    [DataRow("假贵族（The Guilt）", "半凡", "门尼Ⅲ：贵族", 220, false)]
    [DataRow("假贵族（The Guilt）", "门尼", "现场版", 220, false)]
    [DataRow("假贵族（The Guilt）", "门尼", "门尼Ⅲ：贵族", 193, false)]
    public void NativeMatchKeepsRecordingIdentity(
        string title, string artist, string album, int seconds, bool expected)
    {
        var candidate = new QQMusicSearchResult(title, [artist], album, null, seconds * 1000, "1", "mid");
        Assert.AreEqual(expected, QQMusicCatalogLookup.MatchesRecording(Request, candidate));
    }

    [TestMethod]
    public void NativeMatchHandlesMissingTimelineAndAllCreditedSingers()
    {
        var candidate = new QQMusicSearchResult("Song", ["A", "B"], "Album", null, 220000, "1", "mid");
        var request = new LyricsRequest("Song", "A、B", "", null, null);
        Assert.IsTrue(QQMusicCatalogLookup.MatchesRecording(request, candidate));
        Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(request with { Artist = "A" }, candidate));
        Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(request with { DurationSeconds = 200.6 }, candidate));
    }

    [TestMethod]
    public async Task DesktopCatalogAmbiguousSafelyFallsBackToStandardCandidateScoring()
    {
        var qqRequest = new LyricsRequest("梦伴", "李悦君", "历久尝新", 247, null, SourceAppId: "QQMusic.exe");
        var fallbackCandidate = new QQMusicSearchResult("梦伴", ["李悦君"], "历久尝新", null, 247000, "1939472", "004CDgL23EjCbl")
        {
            MatchType = CompareHelper.MatchType.Perfect
        };

        var desktopCalled = false;
        var catalogCalled = false;
        var fallbackCalled = false;
        var provider = new QQMusicLyricsProvider(
            desktopLookup: (_, _) =>
            {
                desktopCalled = true;
                return Task.FromResult<(QQMusicSearchResult?, bool)>((null, true));
            },
            catalogLookup: (_, _) =>
            {
                catalogCalled = true;
                return Task.FromResult<QQMusicSearchResult?>(null);
            },
            fallbackSearch: (_, _, _, _) =>
            {
                fallbackCalled = true;
                return Task.FromResult<QQMusicSearchResult?>(fallbackCandidate);
            },
            lyricFetcher: (match, eagerLegacy, _) =>
            {
                Assert.AreSame(fallbackCandidate, match);
                Assert.IsFalse(eagerLegacy);
                return Task.FromResult<(string?, string?)>(("[00:01.00]煤气灯不禁影照\n[00:05.00]街头一对", null));
            });

        var result = await provider.GetLyricsAsync(qqRequest, CancellationToken.None);

        Assert.IsTrue(desktopCalled);
        Assert.IsTrue(catalogCalled);
        Assert.IsTrue(fallbackCalled);
        Assert.IsNotNull(result);
        Assert.AreEqual("QQMusic:mid:004CDgL23EjCbl", result.TimingKey);
        Assert.AreEqual("煤气灯不禁影照", result.Document.Lines[0].Text);
    }

    [TestMethod]
    public async Task DesktopCatalogAmbiguousFallbackStillRejectsMismatchedRecording()
    {
        var qqRequest = new LyricsRequest("梦伴", "李悦君", "历久尝新", 247, null, SourceAppId: "QQMusic.exe");
        var wrongAlbumCandidate = new QQMusicSearchResult("梦伴", ["李悦君"], "同名专辑", null, 247000, "759060", "001aHqfj1hDgTD")
        {
            MatchType = CompareHelper.MatchType.High
        };

        var provider = new QQMusicLyricsProvider(
            desktopLookup: (_, _) => Task.FromResult<(QQMusicSearchResult?, bool)>((null, true)),
            catalogLookup: (_, _) => Task.FromResult<QQMusicSearchResult?>(null),
            fallbackSearch: (_, _, _, _) => Task.FromResult<QQMusicSearchResult?>(wrongAlbumCandidate),
            lyricFetcher: (_, _, _) => Task.FromResult<(string?, string?)>(("[00:01.00]should not be fetched", null)));

        var result = await provider.GetLyricsAsync(qqRequest, CancellationToken.None);
        Assert.IsNull(result);
    }

    [TestMethod]
    public async Task SmartboxCleanedQueryFallbackVerifiesFullDetailAndRejectsStudioEditionMismatch()
    {
        var liveRequest = new LyricsRequest(
            "午夜前的十分钟 (Live)",
            "苏运莹/孟子坤",
            "明日之子 第13期",
            243.678,
            null,
            SourceAppId: "Tencent.QQMusic");

        // 1. First exact smartbox query returns empty; second cleaned query returns base title MID;
        //    full song detail confirms "(Live)", both artists, album, and duration -> accepted!
        using var handler = new SmartboxStubHandler();
        using var client = new HttpClient(handler);
        var liveDetail = new QQMusicSearchResult(
            "午夜前的十分钟 (Live)", ["苏运莹", "孟子坤"], "明日之子 第13期", null, 243000, "203813286", "001dmyUK2d5lU1");

        var (candidate, ambiguous) = await QQMusicCatalogLookup.FindCandidateAsync(
            liveRequest,
            requireSameRelease: true,
            CancellationToken.None,
            client,
            (mid, _) => Task.FromResult<QQMusicSearchResult?>(mid == "001dmyUK2d5lU1" ? liveDetail : null));

        Assert.IsFalse(ambiguous);
        Assert.IsNotNull(candidate);
        Assert.AreEqual("001dmyUK2d5lU1", candidate.Mid);
        Assert.AreEqual(2, handler.Keys.Count);
        Assert.AreEqual("午夜前的十分钟 (Live) 苏运莹/孟子坤", handler.Keys[0]);
        Assert.AreEqual("午夜前的十分钟 苏运莹", handler.Keys[1]);

        // 2. If full song detail is actually a non-live studio recording (omitting "(Live)"),
        //    strict detail verification MUST reject it even though smartbox pre-filter matched the base name.
        var studioDetail = new QQMusicSearchResult(
            "午夜前的十分钟", ["苏运莹", "孟子坤"], "明日之子 第13期", null, 243000, "999999", "001dmyUK2d5lU1");
        var (rejected, rejectedAmb) = await QQMusicCatalogLookup.FindCandidateAsync(
            liveRequest,
            requireSameRelease: true,
            CancellationToken.None,
            client,
            (_, _) => Task.FromResult<QQMusicSearchResult?>(studioDetail));
        Assert.IsNull(rejected);
        Assert.IsFalse(rejectedAmb);

        // 3. Instrumental request must never match a vocal original via smartbox cleaned fallback.
        var instRequest = new LyricsRequest("春雪（伴奏）", "张杰", "", 200, null, SourceAppId: "foobar2000.exe");
        var vocalDetail = new QQMusicSearchResult("春雪", ["张杰"], "春雪", null, 200000, "1001", "mid-vocal");
        using var instHandler = new SmartboxStubHandler(
            matchKeyContains: "春雪 张杰",
            itemJson: """{"mid":"mid-vocal","name":"春雪","singer":"张杰"}""");
        using var instClient = new HttpClient(instHandler);
        var (instRejected, _) = await QQMusicCatalogLookup.FindCandidateAsync(
            instRequest,
            requireSameRelease: false,
            CancellationToken.None,
            instClient,
            (_, _) => Task.FromResult<QQMusicSearchResult?>(vocalDetail));
        Assert.IsNull(instRejected);
    }

    [TestMethod]
    public async Task SmartboxBilingualAliasFallbackMatchesVerifiedRecordingWhenDesktopCatalogUnavailable()
    {
        // BUG-097: When u.y.qq.com desktop search returns code=2001, bilingual Korean/Chinese tracks fall back
        // to Smartbox + GetSong(). Both pre-filter and MatchesRecording must honor verified bilingual primary labels
        // while keeping Exact mode, missing duration, translation-only titles, and duration mismatches strictly rejected.
        var bilingual = new LyricsRequest(
            "티라미수 케익 (提拉米苏蛋糕)",
            "We Are The Night (위 아 더 나잇)",
            "별, 불, 밤 이런 것들 (星,火,夜这些东西)",
            190,
            null,
            SourceAppId: "Tencent.QQMusic");

        using var handler = new SmartboxStubHandler(
            matchKeyContains: "티라미수 케익",
            itemJson: """{"mid":"003ql6dh2wWvHn","name":"Tiramisu Cake","singer":"We Are The Night"},{"mid":"000yBmif4IT7BK","name":"티라미수 케익","singer":"We Are The Night"}""");
        using var client = new HttpClient(handler);
        var detail = new QQMusicSearchResult(
            "티라미수 케익", ["We Are The Night"], "별, 불, 밤 이런 것들", null, 190000, "104878011", "000yBmif4IT7BK");

        var (candidate, ambiguous) = await QQMusicCatalogLookup.FindCandidateAsync(
            bilingual,
            requireSameRelease: true,
            CancellationToken.None,
            client,
            (mid, _) => Task.FromResult<QQMusicSearchResult?>(mid == "000yBmif4IT7BK" ? detail : null));

        Assert.IsFalse(ambiguous);
        Assert.IsNotNull(candidate);
        Assert.AreEqual("000yBmif4IT7BK", candidate.Mid);

        // Strictness / safety invariants remain enforced.
        Assert.IsTrue(QQMusicCatalogLookup.MatchesRecording(bilingual, detail));
        Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(
            bilingual with { MatchStrictness = AFMediaBar.Classes.Settings.LyricsMatchStrictness.Exact }, detail));
        Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(bilingual with { DurationSeconds = null }, detail));
        Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(bilingual with { DurationSeconds = 194 }, detail));
        var translationOnly = new QQMusicSearchResult(
            "提拉米苏蛋糕", ["We Are The Night"], "별, 불, 밤 이런 것들", null, 190000, "104878011", "000yBmif4IT7BK");
        Assert.IsFalse(QQMusicCatalogLookup.MatchesRecording(bilingual, translationOnly));
    }

    [TestMethod]
    public async Task SmartboxDuplicateExactTitlesDisambiguateByAlbumAndDurationViaSongDetail()
    {
        var request = new LyricsRequest("梦伴", "李悦君", "历久尝新", 247, null, SourceAppId: "Tencent.QQMusic");
        using var handler = new SmartboxStubHandler(
            matchKeyContains: "梦伴",
            itemJson: """{"mid":"001aHqfj1hDgTD","name":"梦伴","singer":"李悦君"},{"mid":"004CDgL23EjCbl","name":"梦伴","singer":"李悦君"}""");
        using var client = new HttpClient(handler);
        var details = new Dictionary<string, QQMusicSearchResult>(StringComparer.Ordinal)
        {
            ["001aHqfj1hDgTD"] = new("梦伴", ["李悦君"], "同名专辑", null, 247000, "759060", "001aHqfj1hDgTD"),
            ["004CDgL23EjCbl"] = new("梦伴", ["李悦君"], "历久尝新", null, 247000, "1939472", "004CDgL23EjCbl"),
        };

        var (candidate, ambiguous) = await QQMusicCatalogLookup.FindCandidateAsync(
            request,
            requireSameRelease: true,
            CancellationToken.None,
            client,
            (mid, _) => Task.FromResult(details.GetValueOrDefault(mid)));

        Assert.IsFalse(ambiguous);
        Assert.IsNotNull(candidate);
        Assert.AreEqual("004CDgL23EjCbl", candidate.Mid);
    }

    private sealed class SmartboxStubHandler(
        string matchKeyContains = "午夜前的十分钟 苏运莹",
        string itemJson = """{"mid":"001dmyUK2d5lU1","name":"午夜前的十分钟","singer":"苏运莹/孟子坤"}""") : HttpMessageHandler
    {
        internal List<string> Keys { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri?.Query ?? "";
            var keyStart = query.IndexOf("key=", StringComparison.Ordinal);
            var key = keyStart >= 0 ? Uri.UnescapeDataString(query[(keyStart + 4)..]) : "";
            Keys.Add(key);

            var list = key.Contains(matchKeyContains, StringComparison.Ordinal) && !key.Contains("(Live)", StringComparison.Ordinal)
                ? $"[{itemJson}]"
                : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"code\":0,\"data\":{\"song\":{\"itemlist\":" + list + "}}}",
                    Encoding.UTF8, "application/json")
            });
        }
    }
}
