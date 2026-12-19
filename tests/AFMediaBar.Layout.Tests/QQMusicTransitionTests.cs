using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sample = AFMediaBar.Classes.Services.QQMusicPlaybackMonitor.Sample;
using Reading = AFMediaBar.Classes.Services.QQMusicTrackTimeline.Reading;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class QQMusicTransitionTests
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; private set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
        internal DateTimeOffset Tick(int milliseconds) => Now = Now.AddMilliseconds(milliseconds);
    }

    private static MediaSnapshot Song(string title, bool playing) => MediaSnapshot.Disconnected with
    {
        SourceId = QQMusicPlaybackMonitor.SourceId, IsConnected = true, IsPlaying = playing,
        Title = title, Artist = "Test"
    };

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Bug609_SeekPublishesVerifiedTransportUnlessANewerObservationWins(bool confirmedPlaying)
    {
        var clock = new Clock();
        var session = new object();
        var song = Song("A", !confirmedPlaying);
        Sample? report = new(!confirmedPlaying, 4.891, 164.662, clock.Now, "A", "Test");
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock);
        monitor.Select(session, song);
        await monitor.RefreshAsync();
        var displayed = monitor.Apply(song);
        var confirmed = new Reading(18.065, 164.662, clock.Tick(300))
            { VerifiedPlayback = (confirmedPlaying, clock.Tick(130)) };
        Assert.IsTrue(monitor.ApplyConfirmedSeek(displayed, confirmed));
        Assert.AreEqual(confirmedPlaying, monitor.Apply(song).IsPlaying);
        Assert.AreEqual(confirmedPlaying, monitor.GetPlaying(session));
        Assert.AreEqual(18.065, monitor.Apply(song).Position);

        // The user changes transport after the seek read, without a new timeline.
        clock.Tick(10);
        report = new(!confirmedPlaying, confirmed.Position, confirmed.Duration, confirmed.UpdatedAt, "A", "Test");
        await monitor.RefreshAsync();
        Assert.IsFalse(monitor.ApplyConfirmedSeek(displayed, confirmed));
        Assert.AreEqual(!confirmedPlaying, monitor.GetPlaying(session));

        // A pending transport command must not be cleared by a late seek result.
        monitor.Invalidate();
        Assert.IsFalse(monitor.ApplyConfirmedSeek(displayed, confirmed with
            { VerifiedPlayback = (confirmedPlaying, clock.Tick(1)) }));
        Assert.IsTrue(monitor.WaitingForCommandSample);
    }

    [DataTestMethod]
    [DataRow(true, 2.0)]
    [DataRow(false, 2.0)]
    [DataRow(true, 110.0)]
    [DataRow(false, 110.0)]
    public async Task Bug156_OnlyAVerifiedSeekMayLandOnTheOldSongsClockDuringHandover(bool playing, double origin)
    {
        const double target = 48;
        const double duration = 185;
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        var songA = Song("A", playing);
        var songB = Song("B", playing);
        Sample? report = new(playing, target, duration, clock.Now, "A", "Test");
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        monitor.Select(session, songA);
        await monitor.RefreshAsync();

        var first = clock.Tick(150);
        report = new(playing, origin, duration, first, "B", "Test");
        await monitor.RefreshAsync();
        Assert.IsTrue(monitor.NeedsTrackRefresh);
        monitor.Select(session, songB);
        var displayed = monitor.Apply(songB);
        Assert.AreEqual(origin, displayed.Position);
        Assert.IsTrue(timeline.CanSeek(duration));

        // A passive observation of A's position is not evidence that B moved.
        report = new(playing, target, duration, clock.Tick(100), "B", "Test");
        await monitor.RefreshAsync();
        Assert.AreEqual(origin, monitor.Apply(songB).Position);
        var dispatchedAt = clock.Tick(100);
        var confirmed = new Reading(target, duration, clock.Tick(50));
        Assert.IsTrue(QQMusicSeekConfirmation.IsConfirmed(origin, target, duration, playing, dispatchedAt,
            first, confirmed.Position, confirmed.UpdatedAt));
        Assert.IsFalse(monitor.ApplyConfirmedSeek(songA, confirmed));
        Assert.IsTrue(monitor.ApplyConfirmedSeek(displayed, confirmed));
        Assert.AreEqual(target, monitor.Apply(songB).Position);
        Assert.AreEqual(confirmed.UpdatedAt, monitor.Apply(songB).TimelineUpdatedAt);

        // A read begun before this seek cannot undo it. A new manual scrub still wins.
        report = new(playing, origin, duration, first, "B", "Test");
        await monitor.RefreshAsync();
        Assert.AreEqual(target, monitor.Apply(songB).Position);
        Assert.IsFalse(monitor.ApplyConfirmedSeek(displayed, new(origin, duration, first)));
        report = new(playing, 12, duration, clock.Tick(200), "B", "Test");
        await monitor.RefreshAsync();
        Assert.AreEqual(12d, monitor.Apply(songB).Position);
        Assert.AreEqual(playing, monitor.Apply(songB).IsPlaying);
    }

    [DataTestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task IndependentMetadataAndTimelineKeepTheOldClockOffTheNewTrack(bool titleFirst, bool playing)
    {
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        var old = Song("A", playing);
        var next = Song("B", playing);
        var last = new Sample(playing, 199.1, 200, clock.Now, "A", "Test");
        Sample? report = last;
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        monitor.Select(session, old);
        await monitor.RefreshAsync();
        var fresh = new Sample(playing, 0.4, 235, clock.Tick(1100), "B", "Test");
        report = titleFirst ? last with { Title = "B" } : fresh with { Title = "A" };
        await monitor.RefreshAsync();
        if (titleFirst)
        {
            monitor.Select(session, next);
            Assert.AreEqual(0d, monitor.Apply(next).Duration);
            Assert.IsTrue(timeline.WaitingForTrack);
        }
        else
        {
            Assert.AreEqual(200d, monitor.Apply(old).Duration);
            Assert.IsFalse(timeline.CanSeek(200));
        }
        report = fresh;
        clock.Tick(200);
        await monitor.RefreshAsync();
        monitor.Select(session, next);
        Assert.AreEqual(235d, monitor.Apply(next).Duration);
        Assert.AreEqual(playing ? 0.6 : 0.4, TaskbarExperiencePolicy.GetPosition(monitor.Apply(next), clock.Now), 0.001);
        report = last with { Title = "B", UpdatedAt = clock.Tick(200) };
        await monitor.RefreshAsync();
        Assert.AreEqual(235d, monitor.Apply(next).Duration);
        Assert.AreEqual(playing ? 0.8 : 0.4, TaskbarExperiencePolicy.GetPosition(monitor.Apply(next), clock.Now), 0.001);
    }

    [TestMethod]
    public void Bug156_SeekReadbackRequiresTheSameSessionTrackAndDuration()
    {
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        timeline.Select(session, "A", "Test");
        var first = new Reading(35, 185, clock.Now);
        timeline.Observe(first);
        var sought = new Reading(12, 185, clock.Tick(150));
        Assert.IsNull(timeline.AcceptConfirmedSeek(new object(), "A", "Test", sought));
        Assert.IsNull(timeline.AcceptConfirmedSeek(session, "B", "Test", sought));
        Assert.IsNull(timeline.AcceptConfirmedSeek(session, "A", "Other", sought));
        Assert.IsNull(timeline.AcceptConfirmedSeek(session, "A", "Test", sought with { Duration = 195 }));
        Assert.IsNull(timeline.AcceptConfirmedSeek(session, "A", "Test", sought with { UpdatedAt = default }));
        Assert.IsNull(timeline.AcceptConfirmedSeek(session, "A", "Test", sought with { Position = double.NaN }));
        Assert.AreEqual(first, timeline.AcceptConfirmedSeek(session, "A", "Test", sought with { UpdatedAt = first.UpdatedAt }));
        Assert.AreEqual(sought, timeline.AcceptConfirmedSeek(session, "A", "Test", sought));
        Assert.AreEqual(sought, timeline.AcceptConfirmedSeek(session, "A", "Test", first));
        timeline.Observe(new(0, 210, clock.Tick(100)));
        Assert.IsNull(timeline.AcceptConfirmedSeek(session, "A", "Test", sought with { UpdatedAt = clock.Tick(100) }));
    }

    [DataTestMethod]
    [DataRow(185d)]
    [DataRow(210d)]
    public void Bug157_RapidReturnToACannotPublishBsParkedClock(double middleDuration)
    {
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        var a = QQMusicTrackPreview.Track.From("A", "Test");
        var b = QQMusicTrackPreview.Track.From("B", "Test");
        timeline.Select(session, a.Title, a.Artist, "First", 1);
        var original = new Reading(71, 185, clock.Now);
        timeline.Observe(original);
        timeline.OnSkip(true, a);
        timeline.Select(session, b.Title, b.Artist, "Second", 2);
        var middle = new Reading(25, middleDuration, clock.Tick(600));
        Assert.AreEqual(middle, timeline.Observe(middle));
        clock.Tick(250);
        timeline.OnSkip(false, b);
        timeline.Select(session, a.Title, a.Artist, "First", 1);
        Assert.IsNull(timeline.Observe(middle), "the previous B clock does not belong to a new play of A");
        Assert.IsNull(timeline.Observe(middle with { UpdatedAt = clock.Tick(80) }), "a new timestamp alone does not identify A");
        Assert.IsNull(timeline.Observe(original));
        Assert.IsFalse(timeline.CanSeek(185));
        var restarted = new Reading(0.2, 185, clock.Tick(200));
        Assert.AreEqual(restarted, timeline.Observe(restarted));
        Assert.IsTrue(timeline.CanSeek(185));
        Assert.AreEqual(restarted, timeline.Observe(middle));
    }

    [DataTestMethod]
    [DataRow(false, 199.2, 0.3)]
    [DataRow(true, 45.0, 0.3)]
    [DataRow(true, 45.0, 24.5)]
    public void Bug158_EqualLengthClockArrivingBeforeItsTitleCanSurviveAPause(bool skipped, double origin, double entry)
    {
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        timeline.Select(session, "A", "Test", "First", 1);
        var final = new Reading(origin, 200, clock.Now);
        timeline.Observe(final);
        if (skipped)
            timeline.OnSkip(true, QQMusicTrackPreview.Track.From("A", "Test"));
        var next = new Reading(entry, 200, clock.Tick(1100));
        Assert.AreEqual(next, timeline.Observe(next)); // can also be a loop until the title arrives
        clock.Tick(350);
        timeline.Select(session, "B", "Test", "Second", 2);
        Assert.IsNull(timeline.Observe(final)); // stale reader
        Assert.AreEqual(next, timeline.Observe(next));
        Assert.IsTrue(timeline.CanSeek(200));
        clock.Tick(8000);
        Assert.AreEqual(next, timeline.Observe(next));
    }

    [TestMethod]
    public void Bug158_VerifiedScrubsAndOldLoopsCannotBecomeTheNextTracksClock()
    {
        var clock = new Clock();
        var session = new object();
        foreach (bool verified in new[] { true, false })
        {
            var timeline = new QQMusicTrackTimeline(clock);
            timeline.Select(session, "A", "Test", "First", 1);
            var ending = new Reading(199.2, 200, clock.Now);
            timeline.Observe(ending);
            var zero = new Reading(0, 200, clock.Tick(1100));
            timeline.Observe(zero);
            if (verified)
                Assert.AreEqual(zero, timeline.AcceptConfirmedSeek(session, "A", "Test", zero));
            else
                clock.Tick(5000); // earlier loop of A, outside the handover window
            timeline.Select(session, "B", "Test");
            Assert.IsNull(timeline.Observe(zero));
            Assert.IsFalse(timeline.CanSeek(200));
            var b = new Reading(5, 210, clock.Tick(350));
            Assert.AreEqual(b, timeline.Observe(b));
        }
    }

    [DataTestMethod]
    [DataRow(0d)]
    [DataRow(0.3d)]
    [DataRow(1.2d)]
    public void Bug158_EarlySkipBetweenTwoStartsRequiresAChangedClockAndTheFullWait(double position)
    {
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        timeline.Select(session, "A", "Test", "First", 1);
        var first = new Reading(0.2, 200, clock.Now);
        timeline.Observe(first);
        timeline.OnSkip(true, QQMusicTrackPreview.Track.From("A", "Test"));
        var fresh = new Reading(position, 200, clock.Tick(1100));
        timeline.Observe(fresh);
        clock.Tick(150);
        timeline.Select(session, "B", "Test", "Second", 2);
        Assert.IsNull(timeline.Observe(fresh));
        Assert.IsFalse(timeline.CanSeek(200));
        clock.Tick(2990);
        Assert.IsNull(timeline.Observe(fresh));
        clock.Tick(20);
        Assert.IsNull(timeline.Observe(first));
        Assert.AreEqual(fresh, timeline.Observe(fresh));
    }

    [TestMethod]
    public void Bug158_SkipRequestDoesNotProveThatARestampedFrozenPositionIsFresh()
    {
        var clock = new Clock();
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        timeline.Select(session, "A", "Test", "First", 1);
        var first = new Reading(0.2, 200, clock.Now);
        timeline.Observe(first);
        timeline.OnSkip(true, QQMusicTrackPreview.Track.From("A", "Test"));
        var frozen = first with { UpdatedAt = clock.Tick(900) };
        timeline.Observe(frozen);
        timeline.Select(session, "B", "Test", "Second", 2);
        clock.Tick(8000);
        Assert.IsNull(timeline.Observe(frozen));
        Assert.IsFalse(timeline.CanSeek(200));
        var b = new Reading(0, 225, clock.Tick(150));
        Assert.AreEqual(b, timeline.Observe(b));
    }

    [TestMethod]
    public async Task SameTrackLoopAndUserScrubBothAcceptNewTimestamps()
    {
        var clock = new Clock();
        var current = Song("A", true);
        Sample? report = new(true, 199, 200, clock.Now, "A", "Test");
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock);
        monitor.Select(new object(), current);
        await monitor.RefreshAsync();
        foreach (double position in new[] { 0.0, 1, 120, 12, 0, 1 })
        {
            report = new(true, position, 200, clock.Tick(1000), "A", "Test");
            await monitor.RefreshAsync();
            Assert.IsFalse(monitor.NeedsTrackRefresh);
            Assert.AreEqual(position, TaskbarExperiencePolicy.GetPosition(monitor.Apply(current), clock.Now));
        }
    }
}
