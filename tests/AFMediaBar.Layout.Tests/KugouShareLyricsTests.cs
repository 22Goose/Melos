using System.Net;
using System.Net.Http;
using System.Text;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class KugouShareLyricsTests
{
    [TestMethod]
    public async Task Bug648_PcHashLookupPreservesCandidatesAndBoundsTheResponse()
    {
        const string payload = """
            {"candidates":[{"id":"1","accesskey":"sample1","song":"Song","singer":"First","duration":273000},
                           {"id":"2","accesskey":"sample2","song":"Song","singer":"Second","duration":275000}]}
            """;
        var transport = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(payload, Encoding.UTF8, "application/json") });
        using var client = new HttpClient(transport);
        var response = await KugouLyricsProvider.SearchByHashAsync(client, "abc&other=1", default);
        Assert.AreEqual("https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&hash=abc%26other%3D1",
            transport.Visited.Single().AbsoluteUri);
        Assert.AreEqual(2, response!.Candidates!.Count());
        Assert.AreEqual("sample2", response.Candidates.Last().AccessKey);
        Assert.AreEqual(275000, response.Candidates.Last().Duration);

        using var oversized = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent(new byte[512 * 1024 + 1]) }));
        await Assert.ThrowsExceptionAsync<HttpRequestException>(async () =>
            await KugouLyricsProvider.SearchByHashAsync(oversized, "abc", default));
    }

    private const string Hash = "02D3436CAF1E96BEE00EF53DC6D14269";

    [DataTestMethod]
    [DataRow("https://www.kugou.com/song/#hash="+Hash+"&album_id=123",true)]
    [DataRow("https://kugou.com/song?hash="+Hash,true)]
    [DataRow("http://www.kugou.com/song/#hash="+Hash,false)]
    [DataRow("https://www.kugou.com.invalid/song/#hash="+Hash,false)]
    [DataRow("https://fake@www.kugou.com/song/#hash="+Hash,false)]
    [DataRow("https://www.kugou.com:444/song/#hash="+Hash,false)]
    [DataRow("https://www.kugou.com/song/#hash="+Hash+"&hash="+Hash,false)]
    [DataRow("https://www.kugou.com/song/?hash="+Hash+"#hash="+Hash,false)]
    [DataRow("https://www.kugou.com/song/#%68ash="+Hash,false)]
    [DataRow("https://www.kugou.com/song/#hash="+Hash+"&next=http://invalid/",false)]
    [DataRow("https://www.kugou.com/songlist/#hash="+Hash,false)]
    [DataRow("https://t1.kugou.com/311Fhf2G1V2",false)]
    public void OfficialSongLinksOnly(string url, bool allowed)
    {
        Assert.AreEqual(allowed, KugouShareLyrics.TryGetHash(url, out var actual));
        Assert.AreEqual(allowed ? Hash : "", actual);
    }

    [TestMethod]
    public void LowercaseHashIsCanonicalized()
    {
        Assert.IsTrue(KugouShareLyrics.TryGetHash("https://www.kugou.com/song/#hash=" + Hash.ToLowerInvariant(),out var actual));
        Assert.AreEqual(Hash, actual);
    }

    [TestMethod]
    public void ImportRejectsNonKugouAndUnverifiedRecordings()
    {
        var playing = new LyricsRequest("Song (Studio)", "Singer", "Album", 186.3, null,
            SourceAppId: "KuGou.exe");
        Assert.IsTrue(KugouShareLyrics.MatchesRecording(playing, "song（Studio）", "Singer", 185300));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(playing, "Song (Live)", "Singer", 185300));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(playing, "Song (Studio)", "Another", 185300));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(playing, "Song (Studio)", "Singer", 183300));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(playing with { DurationSeconds = null }, "Song (Studio)", "Singer", 185300));
        Assert.IsTrue(KugouShareLyrics.MatchesRecording(playing with { SourceAppId = "kugou" }, "Song (Studio)", "Singer", 185300));
        Assert.IsTrue(KugouShareLyrics.MatchesRecording(playing with { SourceAppId = "kgmusic.exe" }, "Song (Studio)", "Singer", 185300));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(playing with { SourceAppId = "QQMusic.exe" }, "Song (Studio)", "Singer", 185300));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(playing with { SourceAppId = "FakeKuGou.exe" }, "Song (Studio)", "Singer", 185300));
    }

    [DataTestMethod]
    [DataRow("分享张杰的单曲《这里是神奇的赛尔号》https://www.kugou.com/song/#hash=" + Hash + "（@酷狗音乐）", true, false)]
    [DataRow("分享张杰的单曲《这里是神奇的赛尔号》https://t1.kugou.com/311Fhf2G1V2（@酷狗音乐）", false, true)]
    [DataRow("【酷狗音乐】快来听歌：https://t3.kugou.com/abc12345。", false, true)]
    [DataRow("推荐给你：https://t4.kugou.com/song.html?id=abCD1234！", false, true)]
    [DataRow("https://evil.test/?next=https://t1.kugou.com/311Fhf2G1V2", false, false)]
    [DataRow("http://t1.kugou.com/311Fhf2G1V2", false, false)]
    public void ExtractsDirectAndShortLinksFromChineseShareCopy(string input, bool hasDirectHash, bool hasShortLink)
    {
        Assert.AreEqual(hasDirectHash, KugouShareLyrics.TryGetHash(input, out var direct));
        Assert.AreEqual(hasDirectHash ? Hash : "", direct);
        Assert.AreEqual(hasShortLink, KugouShareLyrics.TryGetShortLink(input, out _));
        Assert.AreEqual(hasDirectHash || hasShortLink, KugouShareLyrics.IsSupportedShareInput(input));
    }

    [TestMethod]
    public async Task ResolveHashAsyncFollowsAllowlistedShortLinkRedirectAndUpgradesHttp()
    {
        using var handler = new StubHandler(uri =>
        {
            if (uri.Host == "t1.kugou.com")
            {
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri($"http://www.kugou.com/song/#hash={Hash.ToLowerInvariant()}&album_id=123") }
                };
            }
            Assert.Fail($"Unexpected follow-up request: {uri}");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var client = new HttpClient(handler);

        var copy = "分享张杰的单曲《这里是神奇的赛尔号》https://t1.kugou.com/311Fhf2G1V2（@酷狗音乐）";
        var resolved = await KugouShareLyrics.ResolveHashAsync(copy, CancellationToken.None, client);

        Assert.AreEqual(Hash, resolved);
        Assert.AreEqual(1, handler.Visited.Count);
        Assert.AreEqual("https://t1.kugou.com/311Fhf2G1V2", handler.Visited[0].AbsoluteUri);
    }

    [TestMethod]
    public async Task ResolveHashAsyncExtractsUniqueHashFromAllowlistedSongPageAfterHttpUpgrade()
    {
        using var handler = new StubHandler(uri =>
        {
            if (uri.Host == "t3.kugou.com")
            {
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("http://m.kugou.com/share/song.html?id=abc") }
                };
            }
            Assert.AreEqual(Uri.UriSchemeHttps, uri.Scheme, "Allowlisted HTTP redirect must be upgraded to HTTPS.");
            Assert.AreEqual("m.kugou.com", uri.Host);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $$"""<html><script>window.__SONG__={"file_hash":"{{Hash.ToLowerInvariant()}}"};</script></html>""",
                    Encoding.UTF8, "text/html")
            };
        });
        using var client = new HttpClient(handler);

        var resolved = await KugouShareLyrics.ResolveHashAsync("https://t3.kugou.com/abc1234", CancellationToken.None, client);
        Assert.AreEqual(Hash, resolved);
        Assert.AreEqual(2, handler.Visited.Count);
    }

    [TestMethod]
    public async Task ResolveHashAsyncBlocksSsrfPlaylistsAmbiguousHtmlAndPropagatesCancellation()
    {
        // 1. SSRF: redirect to non-allowlisted host must never be followed.
        using (var ssrfHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri($"https://evil.example/song/#hash={Hash}") }
        }))
        using (var client = new HttpClient(ssrfHandler))
        {
            Assert.IsNull(await KugouShareLyrics.ResolveHashAsync("https://t1.kugou.com/ssrf01", CancellationToken.None, client));
            Assert.AreEqual(1, ssrfHandler.Visited.Count);
        }

        // 2. Playlist redirect (zlist.html) must be rejected.
        using (var playlistHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("http://wwwapi.kugou.com/share/zlist.html?listid=2") }
        }))
        using (var client = new HttpClient(playlistHandler))
        {
            Assert.IsNull(await KugouShareLyrics.ResolveHashAsync("https://t1.kugou.com/311Fhf2G1V2", CancellationToken.None, client));
            Assert.AreEqual(1, playlistHandler.Visited.Count);
        }

        // 3. Multiple distinct hashes in HTML must be rejected rather than guessing.
        using (var ambiguousHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $$"""{"hash":"{{Hash}}","next":"00000000000000000000000000000001","hash":"11111111111111111111111111111111"}""",
                Encoding.UTF8, "text/html")
        }))
        using (var client = new HttpClient(ambiguousHandler))
        {
            Assert.IsNull(await KugouShareLyrics.ResolveHashAsync("https://t4.kugou.com/song.html?id=amb1", CancellationToken.None, client));
        }

        // 4. Caller cancellation propagates cleanly.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(
            () => KugouShareLyrics.ResolveHashAsync("https://t1.kugou.com/cancel1", cts.Token));
    }

    private sealed class StubHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal List<Uri> Visited { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Visited.Add(request.RequestUri!);
            return Task.FromResult(respond(request.RequestUri!));
        }
    }
}
