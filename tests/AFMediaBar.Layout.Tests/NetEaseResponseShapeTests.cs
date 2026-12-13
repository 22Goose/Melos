using System.Text.Json;
using AFMediaBar.Classes.Services.NetEaseMusic;
using AFMediaBar.Classes.Services.QQMusic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class NetEaseResponseShapeTests
{
    [TestMethod]
    public void Bug200_QuotedIntegerFieldsReadLikeNumbers()
    {
        var profile = NetEaseQrLoginService.ParseAccountProfile(
            """{"code":"200","account":{"id":"9000000001"},"profile":{"nickname":"User"}}""");
        Assert.AreEqual(("9000000001", "User"), profile);
        Assert.AreEqual("4000000023", NetEaseQrLoginService.ParseAccountProfile(
            """{"code":200,"account":{"id":{}},"profile":{"userId":"4000000023"}}""").Uid);
        Assert.AreEqual("fixture", NetEaseQrLoginService.ParseUnikey("""{"code":"200","unikey":"fixture"}"""));
        Assert.AreEqual(801, NetEaseQrLoginService.ParsePollJson("""{"code":"801"}""")?.Code);
        Assert.AreEqual(QQMusicFavoriteOutcome.NotLoggedIn, NetEaseCloudFavoriteClient.ParseWriteResponse("""{"code":"301"}"""));
        var (status, ids) = NetEaseCloudFavoriteClient.ParseLikeListResponse(
            """{"code":"200","ids":[10000000000,"20000000000",10000000000]}""");
        Assert.AreEqual(QQMusicFavoriteOutcome.Success, status);
        Assert.IsTrue(ids.SetEquals([10000000000, 20000000000]));
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("[]")]
    [DataRow("false")]
    [DataRow("{\"code\":[]}")]
    [DataRow("{\"code\":\"200.0\"}")]
    [DataRow("{\"code\":4294967496}")]
    public void Bug200_NonObjectsAndMalformedCodesDoNotThrowOrClaimSuccess(string json)
    {
        Assert.AreEqual(QQMusicFavoriteOutcome.Failed, NetEaseCloudFavoriteClient.ParseWriteResponse(json));
        Assert.AreEqual(QQMusicFavoriteOutcome.Failed, NetEaseCloudFavoriteClient.ParseLikeListResponse(json).Outcome);
        Assert.AreEqual("", NetEaseQrLoginService.ParseAccountProfile(json).Uid);
        Assert.AreEqual("", NetEaseQrLoginService.ParseUnikey(json));
        Assert.IsNull(NetEaseQrLoginService.ParsePollJson(json));
        Assert.AreEqual("", NetEaseQrLoginService.ParseStarPlaylistId(json, "81"));
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("false")]
    [DataRow("0")]
    [DataRow("-3")]
    [DataRow("5.5")]
    [DataRow("18446744073709551617")]
    public void Bug200_IncompleteLikesAreNeverReportedAsACompleteLibrary(string malformed)
    {
        var result = NetEaseCloudFavoriteClient.ParseLikeListResponse("{\"code\":200,\"ids\":[111," + malformed + ",222]}");
        Assert.AreEqual(QQMusicFavoriteOutcome.Failed, result.Outcome);
        Assert.AreEqual(0, result.Ids.Count);
    }

    [TestMethod]
    public void Bug200_OnlyTheKnownOwnersFavoritePlaylistCanBeUsed()
    {
        var playlist = new object[] {
            new { id = 1, specialType = 5 },
            new { id = 2, specialType = 5, userId = "11" },
            new { id = 3, specialType = 5, userId = false },
            new { id = "9000000022", specialType = "5", userId = "81" }
        };
        var data = JsonSerializer.Serialize(new { code = 200, playlist });
        Assert.AreEqual("9000000022", NetEaseQrLoginService.ParseStarPlaylistId(data, "81"));
        Assert.AreEqual("", NetEaseQrLoginService.ParseStarPlaylistId(data, "82"));
        Assert.AreEqual("", NetEaseQrLoginService.ParseStarPlaylistId(
            JsonSerializer.Serialize(new { code = 301, playlist }), "81"));
    }
}
