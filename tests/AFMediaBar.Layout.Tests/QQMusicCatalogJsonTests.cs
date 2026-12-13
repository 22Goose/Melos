using System.Text.Json;
using AFMediaBar.Classes.Services.QQMusic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class QQMusicCatalogJsonTests
{
    [TestMethod]
    public async Task Bug195_QuotedCatalogIdsAndDurationsSurviveBothReadPaths()
    {
        var song = new { mid = "synthetic", id = "123456", title = "Song", singername = "Singer", interval = "201" };
        using var page = JsonSerializer.SerializeToDocument(new
        {
            req = new { code = "0", data = new { body = new { item_song = new[] { song } } } }
        });
        var hit = QQMusicCatalogSearcher.ParseMobileSearchCandidates(page.RootElement).Single();
        Assert.AreEqual(123456L, hit.Id);
        Assert.AreEqual(201000, hit.DurationMs);
        var (outcome, playlist) = await QQMusicFavoriteService.ReadLikedPlaylistAsync(
            (_, _) => Task.FromResult(JsonSerializer.SerializeToDocument(new
            {
                code = "0", req = new { code = "0", data = new { dirinfo = new { songnum = "1", mtime = "21" }, songlist = new[] { song } } }
            })), CancellationToken.None);
        Assert.AreEqual(QQMusicFavoriteOutcome.Success, outcome);
        Assert.AreEqual(21L, playlist!.Modified);
        Assert.AreEqual(hit.Id, playlist.Tracks.Single().Id);
        Assert.AreEqual(201, playlist.Tracks.Single().IntervalSeconds);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("{}")]
    [DataRow("true")]
    [DataRow("[]")]
    [DataRow("99999999999999999999999999")]
    [DataRow("3.5")]
    public void Bug195_OneMistypedIdCannotDropTheRestOfThePage(string malformed)
    {
        using var bad = JsonDocument.Parse(malformed);
        using var document = JsonSerializer.SerializeToDocument(new
        {
            req = new { code = 0, data = new { body = new { item_song = new object[] {
                new { id = bad.RootElement, mid = "bad", title = "Bad" },
                new { id = 500, mid = "valid", title = "Good", interval = bad.RootElement }
            } } } }
        });
        var valid = QQMusicCatalogSearcher.ParseMobileSearchCandidates(document.RootElement).Single();
        Assert.AreEqual("valid", valid.Mid);
        Assert.IsNull(valid.DurationMs);
    }

    [TestMethod]
    [DataRow("{\"code\":0,\"req\":{\"code\":0}}")]
    [DataRow("{\"code\":0,\"req\":{\"code\":0,\"data\":null}}")]
    [DataRow("{\"code\":0,\"req\":{\"code\":[],\"data\":{}}}")]
    public async Task Bug195_MalformedSuccessResponsesAreNotCompletePlaylists(string body)
    {
        var result = await QQMusicFavoriteService.ReadLikedPlaylistAsync(
            (_, _) => Task.FromResult(JsonDocument.Parse(body)), CancellationToken.None);
        Assert.AreEqual(QQMusicFavoriteOutcome.Failed, result.Outcome);
        Assert.IsNull(result.Playlist);
    }

    [TestMethod]
    public void Bug195_ExchangeMetadataPreservesQuotedIntegersWhileRejectingErrors()
    {
        var data = new { musickey = "fixture", loginType = "9", musicid = "3456789123", expired_at = "8123456789" };
        var parsed = QQMusicQrLoginService.ParseQQLoginResponse(
            JsonSerializer.Serialize(new { code = "0", req = new { code = "0", data } }));
        Assert.IsNotNull(parsed);
        Assert.AreEqual("3456789123", parsed.MusicId);
        Assert.AreEqual("9", parsed.LoginType);
        Assert.AreEqual(8123456789L, parsed.ExpiredAt);
        foreach (var status in new object?[] { "1", "0.0", null, false, new { }, long.MaxValue })
        {
            Assert.IsNull(QQMusicQrLoginService.ParseQQLoginResponse(
                JsonSerializer.Serialize(new { code = status, req = new { code = "0", data } })));
            Assert.IsNull(QQMusicQrLoginService.ParseQQLoginResponse(
                JsonSerializer.Serialize(new { code = "0", req = new { code = status, data } })));
        }
    }
}
