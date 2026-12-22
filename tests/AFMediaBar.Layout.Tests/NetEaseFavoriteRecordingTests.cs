using System.Text.Json;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.NetEaseMusic;
using AFMediaBar.Classes.Services.QQMusic;
using Lyricify.Lyrics.Searchers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>同名录音的红心归属。 / Scope favorite state to one NetEase recording.</summary>
[TestClass]
public sealed class NetEaseFavoriteRecordingTests
{
    private static MediaSnapshot Track(string? id) => MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = NetEaseMediaProvider.MemoryPlayerSourceId, Title = "Same", Artist = "Singer",
        Duration = 200, NetEaseRecordingId = id
    };

    private static string Client(MediaSnapshot track) =>
        QQMusicFavoriteService.BuildClientFavoriteResolveKey(track, spotify: false, netEase: true);

    [TestMethod]
    public void Bug655_FooterBadgesNeverSubstituteForTheDisplayedArtistOrTitle()
    {
        string[][] groups = [["泡沫", "VIP"], ["[本地]"], ["G.E.M.邓紫棋"], ["[MV>]"]];
        Assert.IsTrue(NetEaseClientFavorite.MatchesTrackLabels(groups, "泡沫", "G.E.M.邓紫棋"));
        Assert.IsFalse(NetEaseClientFavorite.MatchesTrackLabels(groups, "情话", "徐佳莹"));
        Assert.IsFalse(NetEaseClientFavorite.MatchesTrackLabels(groups, "泡沫", "徐佳莹"));
        Assert.IsFalse(NetEaseClientFavorite.MatchesTrackLabels([["泡沫"], ["本地"], ["MV>"]], "泡沫", "徐佳莹"));
        Assert.IsTrue(NetEaseClientFavorite.MatchesTrackLabels([["本地"], ["Artist"]], "本地", "Artist"));
    }

    private static string Cloud(MediaSnapshot track) => QQMusicFavoriteService.NetEaseCloudKey(track);

    private static long? Catalog(MediaSnapshot track, string id, string album = "") => NetEaseCloudFavoriteClient
        .FromCatalogMatch(track, new NeteaseSearchResult("Same", ["Singer"], album, null, 200000, id))?.SongId;

    [TestMethod]
    public void Bug677_SameLabelsWithoutAnIdCannotKeepTheOtherAlbumsHeart()
    {
        var a = Track(null) with { LyricsAlbum = "First" };
        var b = a with { LyricsAlbum = "Second" };
        Assert.AreNotEqual(Client(a), Client(b));
        Assert.AreNotEqual(Cloud(a), Cloud(b));
        var caption = NetEaseMediaProvider.CaptionIdentityPrefix + "Same\u001fSinger";
        Assert.AreNotEqual(Client(a with { NetEaseRecordingId = caption }), Client(b with { NetEaseRecordingId = caption }));
        Assert.AreNotEqual(Cloud(a with { NetEaseRecordingId = caption }), Cloud(b with { NetEaseRecordingId = caption }));
        Assert.AreEqual(Client(a), Client(a with { LyricsAlbum = "First - Single" }));
        Assert.AreEqual(Client(a with { NetEaseRecordingId = "101" }), Client(Track("101")));
        Assert.IsNull(Resolve(b, 101, album: "First"));
        Assert.IsNull(Resolve(b, null, 101, "First"));
        Assert.AreEqual(202L, Resolve(b, 202, album: "Second"));
        Assert.AreEqual(101L, Resolve(a, 101, album: "First"));
        Assert.IsNull(Catalog(b, "101", "First"));
        Assert.AreEqual(202L, Catalog(b, "202", "Second"));
    }

    [TestMethod]
    public void Bug380_ClientRechecksTheHeartWhenRecordingChangesButNotWhenDurationArrives()
    {
        Assert.AreNotEqual(Client(Track("101")), Client(Track("202")));
        Assert.AreNotEqual(Client(Track(null)), Client(Track("101")));
        Assert.AreNotEqual(Client(Track("opaque:A")), Client(Track("opaque:B")));
        Assert.AreEqual(Client(Track("101")), Client(Track("101") with { SourceId = "CloudMusic.exe", Duration = 0 }));
        Assert.AreEqual(Client(Track(null)), Client(Track(" ")));
    }

    [TestMethod]
    public void Bug380_CloudRechecksTheHeartWhenRecordingChangesAndRetainsItsDurationBucket()
    {
        Assert.AreNotEqual(Cloud(Track("101")), Cloud(Track("202")));
        Assert.AreNotEqual(Cloud(Track(null)), Cloud(Track("101")));
        Assert.AreNotEqual(Cloud(Track("caption:Same\u001fSinger")), Cloud(Track("101")));
        Assert.AreNotEqual(Cloud(Track("101")), Cloud(Track("101") with { Duration = 0 }));
        Assert.AreNotEqual(Client(Track("101")), Cloud(Track("101")));
    }

    [TestMethod]
    public void Bug380_RejectsAStaleLocalRecordingEvenIfLabelsMatch()
    {
        Assert.IsNull(Resolve(Track("202"), 101));
        Assert.IsNull(Resolve(Track("202"), null, 101));
    }

    [TestMethod]
    public void Bug380_ResolvesOnlyACorroboratedCandidateAndPreservesUnknownIdBehavior()
    {
        Assert.AreEqual(202L, Resolve(Track("202"), 101, 202));
        Assert.AreEqual(101L, Resolve(Track("101"), 101, 202));
        Assert.IsNull(Resolve(Track("202") with { Title = "Other" }, 202));
        Assert.IsNull(Resolve(Track("202") with { Artist = "Other" }, 202));
        Assert.IsNull(Resolve(Track("202"), null));
        Assert.IsNull(Resolve(Track(null), 101, 202));
        Assert.AreEqual(101L, Resolve(Track(null), 101));
        Assert.AreEqual(3316900774L, Resolve(Track("3316900774"), 3316900774L));
    }

    [TestMethod]
    public void Bug380_CatalogFallbackCannotReintroduceAContradictorySong()
    {
        Assert.IsNull(Catalog(Track("202"), "101"));
        Assert.AreEqual(202L, Catalog(Track("202"), "202"));
        Assert.IsNull(Catalog(Track("202"), "0"));
        Assert.IsNull(Catalog(Track("202"), "unknown"));
        Assert.IsNull(NetEaseCloudFavoriteClient.FromCatalogMatch(Track("202"), null));
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("caption:Same\u001fSinger")]
    [DataRow("7772973d817750dae62275c948506094")]
    [DataRow("dl-1")]
    [DataRow("voice-1")]
    [DataRow("0")]
    [DataRow("-1")]
    [DataRow("99999999999999999999999")]
    public void Bug380_UnknownRecordingCannotSupplyOrDisqualifyAnIndependentCandidate(string? id)
    {
        Assert.AreEqual(101L, Resolve(Track(id), 101));
        Assert.AreEqual(101L, Catalog(Track(id), "101"));
        Assert.IsNull(Resolve(Track(id), 101, 202));
        Assert.IsNull(Catalog(Track(id), "0"));
    }

    private static long? Resolve(MediaSnapshot track, long? playlistId, long? fmId = null, string? album = null)
    {
        var dir = Directory.CreateTempSubdirectory("melos-favorite-");
        string playlist = Path.Combine(dir.FullName, "playingList"), fm = Path.Combine(dir.FullName, "fmPlay");
        object Song(long id) => new { id = id.ToString(), name = "Same", album = new { name = album }, artists = new[] { new { name = "Singer" } } };
        try
        {
            if (playlistId is long id)
                File.WriteAllText(playlist, JsonSerializer.Serialize(new { list = new[] { new { id = id.ToString(), track = Song(id) } } }));
            if (fmId is long radioId)
                File.WriteAllText(fm, JsonSerializer.Serialize(new { queue = new[] { Song(radioId) } }));
            return NetEaseClientFavorite.ResolveSongId(dir.FullName, track);
        }
        finally
        {
            File.Delete(playlist);
            File.Delete(fm);
            dir.Delete();
        }
    }
}
