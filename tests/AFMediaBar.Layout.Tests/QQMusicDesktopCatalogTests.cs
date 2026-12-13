using System.Net;
using System.Net.Http;
using System.Text;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Services.Lyrics.QQMusicDesktopCatalog;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class QQMusicDesktopCatalogTests
{
    private static readonly LyricsRequest Duplicate = new("梦伴", "李悦君", "历久尝新", 247, null);
    private static readonly LyricsRequest Bilingual = new(
        "티라미수 케익 (提拉米苏蛋糕)", "We Are The Night (위 아 더 나잇)",
        "별, 불, 밤 이런 것들 (星,火,夜这些东西)", 190.386, null);

    [TestMethod]
    public async Task NativeSearchIncludesAlbumAndDoesNotSelectWrongSameTitleRelease()
    {
        using var handler = new CatalogResponse();
        using var client = new HttpClient(handler);
        var selection = await FindAsync(Duplicate, CancellationToken.None, client);
        Assert.AreEqual("梦伴 李悦君 历久尝新", handler.Query);
        Assert.AreEqual("004CDgL23EjCbl", selection.Candidate?.Mid);
        Assert.IsFalse(selection.Ambiguous);
    }

    [TestMethod]
    public void NativeSearchRejectsDuplicateExactCandidatesRatherThanUsingResponseOrder()
    {
        var track = Row(1939472, "mid-contact", "梦伴", "李悦君", "历久尝新", 247);
        var other = track with { Id = 40001, Mid = "other" };
        var inconsistent = track with { Id = 40002, Interval = 210 };
        Assert.IsTrue(SelectRecording(Duplicate, [inconsistent, other, track]).Ambiguous);
        Assert.IsTrue(SelectRecording(Duplicate, [track, inconsistent, other]).Ambiguous);
        Assert.AreEqual("mid-contact", SelectRecording(Duplicate, [track, inconsistent, track]).Candidate?.Mid);
        Assert.IsNull(SelectRecording(Duplicate with { Album = "" }, [track]).Candidate);
    }

    [TestMethod]
    public void BilingualPrimaryLabelsMatchOnlyWhenRecordingEvidenceAgrees()
    {
        var track = Row(104878011, "original", "티라미수 케익", "We Are The Night", "별, 불, 밤 이런 것들", 190);
        Assert.AreEqual("티라미수 케익 We Are The Night 별, 불, 밤 이런 것들", BuildQuery(Bilingual));
        Assert.AreEqual("original", SelectRecording(Bilingual, [track]).Candidate?.Mid);
        Assert.IsNull(SelectRecording(Bilingual, [track with { Interval = 194 }]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual, [track with { Album = new("Single", "Single") }]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual, [track with { Title = "提拉米苏蛋糕" }]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual, [track with { Title = "티라미수 케익 (Sped Up)" }]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual, [track with { Title = "티라미수 케익 (伴奏)" }]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual, [track with { Singer = [new("We Are The Night", null), new("Other", null)] }]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual with { DurationSeconds = null }, [track]).Candidate);
        Assert.IsNull(SelectRecording(Bilingual with { Title = "티라미수 케익 (现场)" }, [track]).Candidate);
    }

    [TestMethod]
    public void ExactModeDoesNotRelaxTranslatedLabels()
    {
        var track = Row(104878011, "original", "티라미수 케익", "We Are The Night", "별, 불, 밤 이런 것들", 190);
        Assert.IsNull(SelectRecording(Bilingual with { MatchStrictness = LyricsMatchStrictness.Exact }, [track]).Candidate);
    }

    [TestMethod]
    public async Task EmptyAlbumQueryFallsBackToAlbumFreeQueryWhileStillEnforcingStrictAlbumMatch()
    {
        using var handler = new BilingualFallbackCatalogResponse();
        using var client = new HttpClient(handler);
        var selection = await FindAsync(Bilingual, CancellationToken.None, client);

        CollectionAssert.AreEqual(
            new[] { "티라미수 케익 We Are The Night 별, 불, 밤 이런 것들", "티라미수 케익 We Are The Night" },
            handler.Queries);
        Assert.IsFalse(selection.Ambiguous);
        Assert.AreEqual("000yBmif4IT7BK", selection.Candidate?.Mid);
    }

    [TestMethod]
    public async Task DesktopCatalogStopsImmediatelyOnRateLimitCode2001WithoutRedundantRetry()
    {
        using var handler = new Code2001CatalogResponse();
        using var client = new HttpClient(handler);
        var liveRequest = new LyricsRequest("午夜前的十分钟 (Live)", "苏运莹/孟子坤", "明日之子 第13期", 243.678, null);
        var selection = await FindAsync(liveRequest, CancellationToken.None, client);

        Assert.IsNull(selection.Candidate);
        Assert.IsFalse(selection.Ambiguous);
        Assert.AreEqual(1, handler.CallCount, "Non-zero req.code (e.g. 2001) must hand off immediately without firing a redundant album-free retry.");
    }

    private sealed class Code2001CatalogResponse : HttpMessageHandler
    {
        internal int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"code":0,"req":{"code":2001,"data":{"body":{"song":{"list":[]}}}}}""",
                    Encoding.UTF8, "application/json")
            });
        }
    }

    private static Song Row(long id, string mid, string title, string artist, string album, int interval) =>
        new(id, mid, title, title, interval, [new(artist, artist)], new(album, album));

    private sealed class BilingualFallbackCatalogResponse : HttpMessageHandler
    {
        internal List<string> Queries { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var query = body.RootElement.GetProperty("req").GetProperty("param").GetProperty("query").GetString() ?? "";
            Queries.Add(query);

            var listJson = query.Contains("별, 불, 밤", StringComparison.Ordinal)
                ? "[]"
                : """
                  [
                    {"id":499349771,"mid":"sped-up","title":"티라미수 케익 (Sped Up)","name":"티라미수 케익 (Sped Up)","interval":145,"singer":[{"name":"We Are The Night"}],"album":{"name":"티라미수 케익","title":"티라미수 케익"}},
                    {"id":104878011,"mid":"000yBmif4IT7BK","title":"티라미수 케익 (提拉米苏蛋糕)","name":"티라미수 케익","interval":190,"singer":[{"name":"We Are The Night"}],"album":{"name":"별, 불, 밤 이런 것들","title":"별, 불, 밤 이런 것들 (星,火,夜这些东西)"}}
                  ]
                  """;
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"code\":0,\"req\":{\"code\":0,\"data\":{\"body\":{\"song\":{\"list\":" + listJson + "}}}}}",
                    Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class CatalogResponse : HttpMessageHandler
    {
        internal string? Query { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.AreEqual(HttpMethod.Post, request.Method);
            Assert.AreEqual("u.y.qq.com", request.RequestUri?.Host);
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Query = body.RootElement.GetProperty("req").GetProperty("param").GetProperty("query").GetString();
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"code":0,"req":{"code":0,"data":{"body":{"song":{"list":[
                      {"id":759060,"mid":"001aHqfj1hDgTD","title":"梦伴","name":"梦伴","interval":247,"singer":[{"name":"李悦君"}],"album":{"name":"同名专辑"}},
                      {"id":1939472,"mid":"004CDgL23EjCbl","title":"梦伴","name":"梦伴","interval":247,"singer":[{"name":"李悦君"}],"album":{"name":"历久尝新"}}
                    ]}}}}}
                    """, Encoding.UTF8, "application/json")
            };
        }
    }
}
