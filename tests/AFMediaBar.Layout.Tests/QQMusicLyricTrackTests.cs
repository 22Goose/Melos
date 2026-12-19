using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Views.Windows;
using Lyricify.Lyrics.Models;
using Lyricify.Lyrics.Searchers;
using Lyricify.Lyrics.Searchers.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证同名同长录音的歌词归属和手动校时目标。 / Checks lyric matching and timing targets for overlapping QQ Music recordings.</summary>
[TestClass]
public sealed class QQMusicLyricTrackTests
{
    private static readonly LyricsRequest Request = new("Song", "Singer", "Album", 200, null,
        SourceAppId: QQMusicPlaybackMonitor.SourceId) { QQTrackNumber = 2 };

    private static QQMusicSearchResult Candidate(string mid, int duration = 200000, string album = "Album") =>
        new("Song", ["Singer"], album, null, duration, "id-" + mid, mid) { MatchType = CompareHelper.MatchType.Perfect };

    private sealed class Catalog(params (string Mid, object? Number)[] rows) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var list = rows.Select((row, index) => new
            {
                id = index + 1, mid = row.Mid, title = "Song", interval = 200,
                singer = new[] { new { name = "Singer" } }, album = new { name = "Album" },
                index_album = row.Number
            });
            var data = new { body = new { song = new { list } } };
            var json = JsonSerializer.Serialize(new { code = 0, req = new { code = 0, data } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    [TestMethod]
    public async Task Bug196_DesktopCatalogPrefersKnownTrackNumberAndAcceptsAnUnnumberedUniqueMatch()
    {
        foreach (var reversed in new[] { false, true })
        {
            using var catalog = reversed ? new Catalog(("right", "2"), ("wrong", 1)) : new Catalog(("wrong", 1), ("right", 2));
            using var client = new HttpClient(catalog);
            var selected = await QQMusicDesktopCatalog.FindAsync(Request, default, client);
            Assert.AreEqual("right", selected.Candidate?.Mid);
            Assert.IsFalse(selected.Ambiguous);
        }
        using var unique = new HttpClient(new Catalog(("only", null)));
        Assert.AreEqual("only", (await QQMusicDesktopCatalog.FindAsync(Request, default, unique)).Candidate?.Mid);
        using var numbered = new HttpClient(new Catalog(("only", 1)));
        Assert.AreEqual("only", (await QQMusicDesktopCatalog.FindAsync(Request with { QQTrackNumber = 0 }, default, numbered)).Candidate?.Mid);
    }

    [TestMethod]
    public void Bug196_OnlyTheMatchingRecordingCanBeFetchedAndCached()
    {
        using var client = new HttpClient(new Catalog(("first", 1), ("second", 2)));
        var requests = new List<long>();
        var provider = new QQMusicLyricsProvider(
            (request, token) =>
            {
                requests.Add(request.QQTrackNumber);
                return QQMusicDesktopCatalog.FindAsync(request, token, client);
            },
            (_, _) => Task.FromResult<QQMusicSearchResult?>(Candidate("first")),
            (_, _, _, _) => Task.FromResult<QQMusicSearchResult?>(Candidate("first")),
            (song, _) => Task.FromResult<(string?, string?)>(($"[00:01.00]lyrics {song.Mid}\n[00:02.00]more", null)),
            (_, _) => Task.FromResult<(string?, string?)>(default));
        var builder = new MediaSnapshotBuilder(new LyricsService(provider));
        var timeline = builder.QQTimeline;
        var session = new object();
        LyricsResult? Read(long number)
        {
            timeline.Select(session, "Song", "Singer", "Album", number);
            return builder.GetLyrics(timeline.RecordingCacheKey("session"), QQMusicPlaybackMonitor.SourceId,
                "Song", "Singer", timeline.Album, 12, 200, false);
        }
        try
        {
            Assert.AreEqual("QQMusic:mid:first", Read(1)?.TimingKey);
            Assert.AreEqual("QQMusic:mid:second", Read(2)?.TimingKey);
            Assert.AreEqual("QQMusic:mid:second", Read(0)?.TimingKey);
            Assert.AreEqual("QQMusic:mid:first", Read(1)?.TimingKey);
            Assert.IsNull(Read(3), "An unnumbered fallback cannot undo a proven mismatch.");
            CollectionAssert.AreEqual(new long[] { 1, 2, 3 }, requests);
        }
        finally { builder.DisposeStandaloneLyrics(); }
    }

    [TestMethod]
    public void Bug196_EquallyPlausibleDistinctMidsCannotBeBrokenByListOrder()
    {
        var track = LyricsSearch.ToTrackMetadata(Request);
        var first = Candidate("first");
        var second = Candidate("second");
        foreach (var rows in new[] { new[] { first, second }, new[] { second, first } })
        {
            Assert.IsNull(LyricsSearch.SelectRecording(track, rows, CompareHelper.MatchType.High, out var ambiguous));
            Assert.IsTrue(ambiguous);
        }
        Assert.AreSame(first, LyricsSearch.SelectRecording(track, [first, Candidate("first")], CompareHelper.MatchType.High, out _));
        Assert.AreSame(first, LyricsSearch.SelectRecording(track, [Candidate("longer", 200750), first], CompareHelper.MatchType.High, out _));
        Assert.AreSame(first, LyricsSearch.SelectRecording(track, [Candidate("other", album: "Other"), first], CompareHelper.MatchType.High, out _));
        Assert.IsNotNull(LyricsSearch.SelectRecording(track, [first, second], CompareHelper.MatchType.Low, out _));
    }

    [TestMethod]
    public void Bug197_TimingEditorRejectsEarlierRecordingWithoutChangingTheSavedKey()
    {
        var snapshot = MediaSnapshot.Disconnected with
        {
            IsConnected = true, SourceId = QQMusicPlaybackMonitor.SourceId, Title = "Song", Artist = "Singer",
            QQRecordingVersion = 1, QQTrackNumber = 1, QQAlbumTitle = "Album", Duration = 200,
            Lyrics = new LyricsResult("QQMusic", LyricsTextParser.Parse("[00:01.00]Line")) { TimingKey = "QQMusic:mid:same" }
        };
        var target = PanelLyricTimingTarget.FromSnapshot(snapshot);
        var next = PanelLyricTimingTarget.FromSnapshot(snapshot with { QQRecordingVersion = 2, QQTrackNumber = 2 });
        Assert.IsNotNull(target);
        Assert.AreNotEqual(target, next);
        Assert.AreEqual("QQMusic:mid:same", next?.Key);
        Assert.AreEqual(target, PanelLyricTimingTarget.FromSnapshot(snapshot with { Position = 45, QQAlbumTitle = null, QQTrackNumber = 0 }));
        var other = snapshot with { SourceId = "Other" };
        Assert.AreEqual(PanelLyricTimingTarget.FromSnapshot(other),
            PanelLyricTimingTarget.FromSnapshot(other with { QQRecordingVersion = 3 }));
    }
}
