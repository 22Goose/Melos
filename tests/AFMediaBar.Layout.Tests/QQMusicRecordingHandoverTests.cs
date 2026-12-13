using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sample = AFMediaBar.Classes.Services.QQMusicPlaybackMonitor.Sample;
using Reading = AFMediaBar.Classes.Services.QQMusicTrackTimeline.Reading;

namespace AFMediaBar.Layout.Tests;

/// <summary>模拟 QQ 音乐两个读取方的跨录音交接。 / Simulates recording changes across both QQ Music readers.</summary>
[TestClass]
public sealed class QQMusicRecordingHandoverTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
        public DateTimeOffset Tick(int milliseconds = 200) => Now = Now.AddMilliseconds(milliseconds);
    }

    private static MediaSnapshot Song(Reading reading) => MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = QQMusicPlaybackMonitor.SourceId, Title = "Song", Artist = "Singer",
        IsPlaying = true, Position = reading.Position, Duration = reading.Duration, TimelineUpdatedAt = reading.UpdatedAt
    };

    [DataTestMethod]
    [DataRow("Live", 1, false)]
    [DataRow("Studio", 2, false)]
    [DataRow("Live", 1, true)]
    [DataRow("Studio", 2, true)]
    public void Bug163_SameTitleDifferentEditionMustWaitForItsOwnClock(string album, int number, bool reconnect)
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "Song", "Singer", "Studio", 1);
        var studio = new Reading(74, 200, clock.Now);
        Assert.AreEqual(studio, timeline.Observe(studio));
        // The second reader may omit album details, or QQ may replace the wrapper.
        timeline.Select(session, "Song", "Singer");
        if (reconnect)
        {
            timeline.Select(null, "", "");
            session = new object();
        }
        timeline.Select(session, "Song", "Singer", album, number);
        Assert.IsNull(timeline.Observe(studio));
        Assert.IsNull(timeline.Observe(studio with { UpdatedAt = clock.Tick() }));
        Assert.IsTrue(timeline.WaitingForTrack);
        Assert.IsFalse(timeline.CanSeek(200));
        var other = new Reading(1.5, 200, clock.Tick());
        Assert.AreEqual(other, timeline.Observe(other));
        Assert.IsTrue(timeline.CanSeek(200));
        Assert.AreEqual(other, timeline.Observe(studio));
    }

    [TestMethod]
    public async Task Bug163_CatalogEditionChangeRetiresInFlightPollAndOldPause()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        var studio = new Reading(74, 200, clock.Now);
        var original = new Sample(false, 74, 200, clock.Now, "Song", "Singer");
        var late = new TaskCompletionSource<Sample?>();
        var reads = new Queue<Task<Sample?>>([Task.FromResult<Sample?>(original), late.Task]);
        using var monitor = new QQMusicPlaybackMonitor(() => reads.Dequeue(), clock, timeline);
        timeline.Select(session, "Song", "Singer", "Studio", 1);
        timeline.Observe(studio);
        monitor.Select(session, Song(studio) with { IsPlaying = false });
        await monitor.RefreshAsync();
        var pending = monitor.RefreshAsync();

        timeline.Select(session, "Song", "Singer", "Live", 1);
        var live = new Reading(1.5, 200, clock.Tick());
        Assert.AreEqual(live, timeline.Observe(live));
        monitor.Select(session, Song(live));
        var displayed = monitor.Apply(Song(live));
        late.SetResult(original);
        Assert.IsFalse(await pending);
        Assert.AreEqual(Song(live), displayed);
        Assert.AreEqual(Song(live), monitor.Apply(Song(live)));
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug164_ThirdEqualLengthSongRejectsRestampedFirstSong(bool currentArrived)
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "A", "Singer");
        var a = new Reading(74, 200, clock.Now);
        timeline.Observe(a);
        timeline.Select(session, "B", "Singer");
        var b = new Reading(35, 200, clock.Tick());
        Assert.AreEqual(b, timeline.Observe(b));
        timeline.Select(session, "C", "Singer");
        var c = new Reading(1.5, 200, clock.Tick());
        if (currentArrived)
            Assert.AreEqual(c, timeline.Observe(c));
        var restampedA = a with { Position = 74.2, UpdatedAt = clock.Tick() };
        Assert.AreEqual(currentArrived ? c : (Reading?)null, timeline.Observe(restampedA));
        Assert.AreEqual(currentArrived, timeline.CanSeek(200));
        Assert.AreEqual(c, timeline.Observe(c));
        Assert.AreEqual(c, timeline.Observe(b));
        var sought = a with { UpdatedAt = clock.Tick() };
        Assert.AreEqual(sought, timeline.AcceptConfirmedSeek(session, "C", "Singer", sought));
    }

    [TestMethod]
    public void Bug164_NewerCatalogClockSupersedesUnconfirmedDuration()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "A", "Singer");
        var a = new Reading(74, 200, clock.Now);
        timeline.Observe(a);
        var candidate = new Reading(3, 230, clock.Tick());
        Assert.AreEqual(a, timeline.Observe(candidate));
        var newerA = a with { Position = 74.4, UpdatedAt = clock.Tick() };
        Assert.AreEqual(newerA, timeline.Observe(newerA));
        timeline.Select(session, "C", "Singer");
        Assert.IsNull(timeline.Observe(candidate));
        Assert.IsFalse(timeline.CanSeek(230));
        var c = new Reading(0.3, 240, clock.Tick());
        Assert.AreEqual(c, timeline.Observe(c));
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Bug163_LateSeekCannotCrossEqualLengthEditions(bool throughPanel)
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        var studio = new Reading(74, 200, clock.Now);
        Sample? report = new(true, 74, 200, clock.Now, "Song", "Singer") { Album = "Studio", TrackNumber = 1 };
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        timeline.Select(session, "Song", "Singer", "Studio", 1);
        var old = Song(studio) with { CanSeek = true, QQRecordingVersion = timeline.RecordingVersion };
        monitor.Select(session, old);
        await monitor.RefreshAsync();
        var seek = new PanelSeekConfirmation();
        seek.Begin(old, 22, clock.Now);

        var live = new Reading(1.5, 200, clock.Tick());
        report = report.Value with { Album = "Live", Position = live.Position, UpdatedAt = live.UpdatedAt };
        await monitor.RefreshAsync();
        Assert.IsTrue(monitor.NeedsTrackRefresh);
        Assert.IsFalse(monitor.HasSample);
        Assert.IsFalse(monitor.ApplyConfirmedSeek(old, new(22, 200, clock.Now)),
            "The native reader already identified a different edition before the catalog refresh.");
        timeline.Select(session, "Song", "Singer", "Live", 1);
        timeline.Observe(live);
        var current = Song(live) with { CanSeek = true, QQRecordingVersion = timeline.RecordingVersion };
        monitor.Select(session, current);
        Assert.IsFalse(monitor.NeedsTrackRefresh);
        Assert.IsTrue(monitor.HasSample);
        Assert.AreEqual(current, monitor.Apply(current));
        var confirmed = new Reading(22, 200, clock.Tick());
        if (throughPanel)
            Assert.AreEqual(PanelSeekOutcome.ContextChanged, seek.Read(current, clock.Now).Outcome);
        else
            Assert.IsFalse(monitor.ApplyConfirmedSeek(old, confirmed));
        Assert.IsTrue(monitor.ApplyConfirmedSeek(current, confirmed));
        Assert.AreEqual(22d, monitor.Apply(current).Position);
    }

    [TestMethod]
    public void Bug164_DuplicateStampCannotUndoConfirmedSeek()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "Song", "Singer");
        var old = new Reading(74, 200, clock.Now);
        timeline.Observe(old);
        var verified = new Reading(12, 200, clock.Tick());
        Assert.AreEqual(verified, timeline.AcceptConfirmedSeek(session, "Song", "Singer", verified));
        Assert.AreEqual(verified, timeline.Observe(old with { UpdatedAt = verified.UpdatedAt }));
        var scrub = old with { Position = 24, UpdatedAt = clock.Tick() };
        Assert.AreEqual(scrub, timeline.Observe(scrub));
    }

    [TestMethod]
    public void Bug164_OutOfOrderOrUndatedDurationCannotDisplaceNewerCandidate()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "A", "Singer");
        var a = new Reading(74, 200, clock.Now);
        timeline.Observe(a);
        var delayed = new Reading(35, 230, clock.Tick());
        var correct = new Reading(1.5, 240, clock.Tick());
        Assert.AreEqual(a, timeline.Observe(correct));
        Assert.AreEqual(a, timeline.Observe(delayed));
        Assert.AreEqual(a, timeline.Observe(delayed with { Duration = 250, UpdatedAt = default }));
        timeline.Select(session, "C", "Singer");
        Assert.AreEqual(correct, timeline.Observe(delayed));
        Assert.IsTrue(timeline.CanSeek(240));
    }

    [DataTestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Bug164_RejectedParkedClockCannotAgeIntoProof(bool currentArrived, bool restamp)
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "A", "Singer");
        var a = new Reading(74, 200, clock.Now);
        timeline.Observe(a);
        timeline.Select(session, "B", "Singer");
        var b = new Reading(1.5, 200, clock.Tick());
        if (currentArrived)
            timeline.Observe(b);
        var replay = a with { Position = 74.2, UpdatedAt = clock.Tick() };
        Reading? expected = currentArrived ? b : null;
        Assert.AreEqual(expected, timeline.Observe(replay));
        clock.Tick(8000);
        if (restamp)
            replay = replay with { UpdatedAt = clock.Now };
        Assert.AreEqual(expected, timeline.Observe(replay));
        Assert.AreEqual(currentArrived, timeline.CanSeek(200));

        // A new manual scrub and natural playback past the retired position remain usable.
        var scrub = new Reading(68, 200, clock.Tick());
        Assert.AreEqual(scrub, timeline.Observe(scrub));
        var progress = replay with { UpdatedAt = clock.Tick(6200) };
        Assert.AreEqual(progress, timeline.Observe(progress));
    }

    [DataTestMethod]
    [DataRow("Live", 1)]
    [DataRow("Studio", 2)]
    public void Bug163_PartialMetadataKeepsArtworkAndLyricsUntilTheEditionChanges(string album, int number)
    {
        var provider = new OfflineLyrics();
        var builder = new MediaSnapshotBuilder(new LyricsService(provider));
        try
        {
            var timeline = builder.QQTimeline;
            var session = new object();
            void Lookup() => builder.GetLyrics(timeline.RecordingCacheKey("session"),
                QQMusicPlaybackMonitor.SourceId, "Song", "Singer", timeline.Album, 10, 200, false);
            string ArtworkIdentity() => MediaSnapshotBuilder.BuildSmtcTrackIdentity("session", "Song", "Singer",
                timeline.RecordingVersion);
            timeline.Select(session, "Song", "Singer");
            var artwork = ArtworkIdentity();
            timeline.Select(session, "Song", "Singer", "Studio", 1);
            Assert.AreEqual(artwork, ArtworkIdentity());
            var studioKey = timeline.RecordingCacheKey("session");
            Lookup();
            timeline.Select(session, "Song", "Singer", "", 0);
            timeline.Select(session, "Song", "Singer", " Studio ", 0);
            Assert.AreEqual(artwork, ArtworkIdentity());
            Assert.AreEqual(studioKey, timeline.RecordingCacheKey("session"));
            Lookup();
            Assert.AreEqual(1, provider.Requests.Count);
            timeline.Select(session, "Song", "Singer", album, number);
            Assert.AreNotEqual(artwork, ArtworkIdentity());
            Assert.AreNotEqual(studioKey, timeline.RecordingCacheKey("session"));
            Lookup();
            Assert.AreEqual(2, provider.Requests.Count);
            Assert.AreEqual(album, provider.Requests[1].Album);
        }
        finally { builder.DisposeStandaloneLyrics(); }
    }

    [DataTestMethod]
    [DataRow("Live", 1)]
    [DataRow("Studio", 2)]
    public void Bug163_RapidReverseBetweenSameNameEditionsRequiresANewClock(string album, int number)
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        var caption = QQMusicTrackPreview.Track.From("Song", "Singer");
        timeline.Select(session, caption.Title, caption.Artist, "Studio", 1);
        var a = new Reading(74, 200, clock.Now);
        timeline.Observe(a);
        timeline.OnSkip(true, caption);
        timeline.Select(session, caption.Title, caption.Artist, album, number);
        var b = new Reading(35, 200, clock.Tick());
        Assert.AreEqual(b, timeline.Observe(b));
        timeline.OnSkip(false, caption);
        timeline.Select(session, caption.Title, caption.Artist, "Studio", 1);
        Assert.IsNull(timeline.Observe(a));
        Assert.IsNull(timeline.Observe(b));
        Assert.IsNull(timeline.Observe(b with { UpdatedAt = clock.Tick() }));
        Assert.IsFalse(timeline.CanSeek(200));
        var restarted = new Reading(0.5, 200, clock.Tick());
        Assert.AreEqual(restarted, timeline.Observe(restarted));
    }

    [TestMethod]
    public void Bug163_EarlierSkipCannotReassignAnotherEditionsScrubToTheThirdSong()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "Song", "Singer", "Studio", 1);
        timeline.Observe(new(74, 200, clock.Now));
        timeline.OnSkip(true, QQMusicTrackPreview.Track.From("Song", "Singer"));
        timeline.Select(session, "Song", "Singer", "Live", 1);
        timeline.Observe(new(35, 200, clock.Tick()));
        var scrub = new Reading(12, 200, clock.Tick());
        Assert.AreEqual(scrub, timeline.Observe(scrub));
        timeline.Select(session, "C", "Singer");
        Assert.IsNull(timeline.Observe(scrub));
        Assert.IsFalse(timeline.CanSeek(200));
    }

    [TestMethod]
    public void Bug164_DirectSessionReplacementDiscardsUnconfirmedDuration()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        timeline.Select(new object(), "A", "Singer");
        var a = new Reading(74, 200, clock.Now);
        timeline.Observe(a);
        timeline.Observe(new(3, 230, clock.Tick()));
        Assert.IsFalse(timeline.CanSeek(200));

        // Windows can supply the replacement without an intervening null selection.
        timeline.Select(new object(), "C", "Singer");
        Assert.IsNull(timeline.Observe(a));
        Assert.IsFalse(timeline.CanSeek(230));
        var c = new Reading(1.5, 240, clock.Tick());
        Assert.AreEqual(c, timeline.Observe(c));
    }

    [TestMethod]
    public void Bug164_ConfirmedSeekRetiresAnUnfulfilledSkipOnTheSameRecording()
    {
        var clock = new Clock();
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        timeline.Select(session, "A", "Singer", "Studio", 1);
        timeline.Observe(new(74, 200, clock.Now));
        timeline.OnSkip(true, QQMusicTrackPreview.Track.From("A", "Singer"));
        var verified = new Reading(11, 200, clock.Tick());
        Assert.AreEqual(verified, timeline.AcceptConfirmedSeek(session, "A", "Singer", verified));
        var manual = new Reading(30, 200, clock.Tick());
        Assert.AreEqual(manual, timeline.Observe(manual));
        timeline.Select(session, "B", "Singer", "Live", 1);
        Assert.IsNull(timeline.Observe(manual));
        Assert.IsFalse(timeline.CanSeek(200));
    }

    private sealed class OfflineLyrics : ILyricsProvider
    {
        public string SourceName => LyricsSourceCatalog.QQMusic;
        internal List<LyricsRequest> Requests { get; } = [];

        public Task<LyricsResult?> GetLyricsAsync(LyricsRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult<LyricsResult?>(null);
        }
    }
}
