using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sample = AFMediaBar.Classes.Services.QQMusicPlaybackMonitor.Sample;
using NativeManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class QQMusicPlaybackMonitorTests
{
    private static readonly MediaSnapshot Track = MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = "Tencent.QQMusic", Title = "迷宫", IsPlaying = true,
        Position = 36.87, Duration = 217.6, TimelineUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
    };

    [TestMethod]
    public async Task Bug649_JitterAndRestampedNearDuplicatesDoNotReplayALyric()
    {
        var start = DateTimeOffset.UnixEpoch;
        var clock = new TestClock(start);
        var track = Track with { Position = 30, TimelineUpdatedAt = start };
        Sample? sample = null;
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(sample), clock);
        monitor.Select(new object(), track);
        async Task<double> Poll(double second, double position, bool playing = true)
        {
            clock.Now = start.AddSeconds(second);
            sample = new(playing, position, track.Duration, clock.Now, track.Title, track.Artist);
            await monitor.RefreshAsync();
            return TaskbarExperiencePolicy.GetPosition(monitor.Apply(track), clock.Now);
        }

        Assert.AreEqual(30, await Poll(0, 30), 0.001);
        // A lyric at 30.98 was already visible one frame before the next heartbeat.
        Assert.AreEqual(31, await Poll(1, 30.972), 0.001);
        Assert.AreEqual(32, await Poll(2, 31.01), 0.001);
        Assert.AreEqual(33, await Poll(3, 30.99), 0.001);
        Assert.AreEqual(34, await Poll(4, 34), 0.001);
        Assert.AreEqual(24, await Poll(5, 24), 0.001); // actual rewind in QQ
        Assert.AreEqual(24.98, await Poll(6, 24.98, false), 0.001);
        Assert.AreEqual(24.98, await Poll(7, 24.98), 0.001);
        clock.Now = start.AddSeconds(8);
        Assert.IsTrue(monitor.ApplyConfirmedSeek(track, new(25.95, track.Duration, clock.Now)));
        Assert.AreEqual(25.95, monitor.Apply(track).Position, 0.001);
    }

    [STATestMethod]
    public async Task Bug624_NativePollDoesNotEnterWindowsOnTheCallerThread()
    {
        int caller = Environment.CurrentManagedThreadId;
        int reader = 0;
        using var monitor = new QQMusicPlaybackMonitor
        {
            RequestManagerAsync = _ =>
            {
                reader = Environment.CurrentManagedThreadId;
                return Task.FromException<NativeManager>(new InvalidOperationException());
            }
        };
        monitor.Select(new object(), Track);
        await monitor.RefreshAsync();
        Assert.AreNotEqual(0, reader);
        Assert.AreNotEqual(caller, reader);
    }

    [TestMethod]
    public async Task Bug624_ReplacingNativeSessionDuringAReadDiscardsTheOldSample()
    {
        var queue = new TaskCompletionSource<Sample?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var now = DateTimeOffset.UtcNow;
        var original = new Sample(true, 10, Track.Duration, now, Track.Title, Track.Artist);
        using var monitor = new QQMusicPlaybackMonitor(() => queue.Task);
        monitor.Select(new object(), Track);
        queue.SetResult(original);
        await monitor.RefreshAsync();
        Assert.IsTrue(monitor.Apply(Track).IsPlaying);

        queue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = monitor.RefreshAsync();
        var changed = typeof(QQMusicPlaybackMonitor).GetMethod("OnManagerSessionsChanged",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        changed.Invoke(monitor, [null, null]);
        queue.SetResult(original with { Playing = false, Title = "Previous session" });
        Assert.IsFalse(await pending);
        Assert.IsFalse(monitor.NeedsTrackRefresh);
        Assert.IsTrue(monitor.Apply(Track).IsPlaying);

        queue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.SetResult(original with { Title = "Current session" });
        Assert.IsTrue(await monitor.RefreshAsync());
        Assert.IsTrue(monitor.NeedsTrackRefresh);
    }

    [TestMethod]
    public async Task Bug624_UnresponsiveNativeRequestCannotBlockReconnectionOrStackMorePolls()
    {
        var stalled = new TaskCompletionSource<NativeManager>(TaskCreationOptions.RunContinuationsAsynchronously);
        int count = 0;
        using var monitor = new QQMusicPlaybackMonitor
        {
            RequestManagerAsync = _ => Interlocked.Increment(ref count) == 1 ? stalled.Task :
                Task.FromException<NativeManager>(new InvalidOperationException())
        };
        monitor.Select(new object(), Track);
        try
        {
            var first = monitor.RefreshAsync();
            for (int i = 0; i < 20; i++) Assert.IsFalse(await monitor.RefreshAsync());
            Assert.IsFalse(await first.WaitAsync(TimeSpan.FromSeconds(6)));
            Assert.AreEqual(1, count);
            monitor.ResetNativeConnection();
            Assert.IsFalse(await monitor.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(1)));
            Assert.AreEqual(2, count);
        }
        finally { stalled.TrySetCanceled(); }
    }

    [TestMethod]
    public async Task Bug121_FourHourReplayIncludesStalePausesSeekRacesAndSourceSwitches()
    {
        var start = DateTimeOffset.UnixEpoch;
        var clock = new TestClock(start);
        Sample? report = null;
        TaskCompletionSource<Sample?>? late = null;
        using var monitor = new QQMusicPlaybackMonitor(() => late?.Task ?? Task.FromResult(report), clock);
        var session = new object();
        int pauses = 0, resumes = 0, seeks = 0, switches = 0, frames = 0;
        for (int recording = 0; recording < 80; recording++)
        {
            var trackStart = start.AddSeconds(recording * 180);
            clock.Now = trackStart;
            var track = Track with
            {
                Title = $"Test {recording}", Duration = 200 + recording, Position = 0, TimelineUpdatedAt = trackStart
            };
            monitor.Select(session, track);
            for (int sec = 0; sec < 180; sec++)
            {
                clock.Now = trackStart.AddSeconds(sec);
                var playing = sec < 40 || sec >= 45;
                var expected = sec - Math.Clamp(sec - 40, 0, 5) + (sec >= 80 ? 15 : 0) - (sec >= 125 ? 30 : 0);
                if (sec is 40 or 45)
                {
                    monitor.Invalidate();
                    if (playing) resumes++; else pauses++;
                }
                if (sec is 80 or 125 or 155)
                {
                    var stale = late = new TaskCompletionSource<Sample?>();
                    var pending = monitor.RefreshAsync();
                    if (sec == 155)
                    {
                        monitor.Select(null, MediaSnapshot.Disconnected);
                        session = new object();
                        monitor.Select(session, track);
                        switches++;
                    }
                    else
                    {
                        Assert.IsTrue(monitor.ApplyConfirmedSeek(track, new(expected, track.Duration, clock.Now)));
                        seeks++;
                    }
                    stale.SetResult(report!.Value with { Playing = false });
                    Assert.IsFalse(await pending);
                    late = null;
                }

                report = sec is >= 40 and <= 45
                    ? new(playing, 38, track.Duration, trackStart.AddSeconds(38), track.Title, track.Artist)
                    : new(playing, expected, track.Duration, clock.Now, track.Title, track.Artist);
                await monitor.RefreshAsync();
                var displayed = monitor.Apply(track);
                Assert.AreEqual(playing, displayed.IsPlaying);
                Assert.AreEqual((double)expected, displayed.Position, 0.001);
                frames++;
            }
        }

        Console.WriteLine($"QQEvents={frames}, pauses={pauses}, resumes={resumes}, verifiedSeeks={seeks}, sourceSwitches={switches}");
        Assert.AreEqual(14_400, frames);
        Assert.AreEqual(160, seeks);
        Assert.AreEqual(80, switches);
    }

    [TestMethod]
    public async Task Bug121_ReconnectRetiresPendingSamplesBeforeTheNewDirectoryArrives()
    {
        var pending = new TaskCompletionSource<Sample?>();
        using var monitor = new QQMusicPlaybackMonitor(() => pending.Task);
        monitor.Select(new object(), Track);
        var read = monitor.RefreshAsync();
        monitor.ResetNativeConnection();
        pending.SetResult(new(false, 25, Track.Duration, Track.TimelineUpdatedAt, Track.Title, Track.Artist));
        Assert.IsFalse(await read);
        Assert.IsNull(monitor.Latest);
        Assert.AreEqual(Track, monitor.Apply(Track));
    }

    [TestMethod]
    public async Task Bug121_PreSeekPollCannotChangePlaybackAfterAConfirmedJump()
    {
        var start = DateTimeOffset.UnixEpoch;
        var clock = new TestClock(start);
        var track = Track with { TimelineUpdatedAt = start };
        var stale = new TaskCompletionSource<Sample?>();
        var initial = new Sample(true, 10, track.Duration, start, track.Title, track.Artist);
        var reads = new Queue<Task<Sample?>>([Task.FromResult<Sample?>(initial), stale.Task]);
        using var monitor = new QQMusicPlaybackMonitor(() => reads.Dequeue(), clock);
        monitor.Select(new object(), track);
        await monitor.RefreshAsync();
        var read = monitor.RefreshAsync();

        clock.Now = start.AddSeconds(1);
        Assert.IsTrue(monitor.ApplyConfirmedSeek(track, new(121, track.Duration, clock.Now)));
        stale.SetResult(initial with { Playing = false });
        Assert.IsFalse(await read);
        Assert.IsTrue(monitor.Apply(track).IsPlaying);
        Assert.AreEqual(121, monitor.Apply(track).Position);
        Assert.AreEqual(121, monitor.Latest!.Value.Position);
    }

    [TestMethod]
    public async Task VerifiedSeekReplacesTheOldClockAndSurvivesALatePreSeekReport()
    {
        var stale = new Sample(true, 147, Track.Duration, Track.TimelineUpdatedAt, Track.Title, Track.Artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult<Sample?>(stale));
        monitor.Select(new object(), Track);
        await monitor.RefreshAsync();
        var reported = new QQMusicTrackTimeline.Reading(153.4, Track.Duration, stale.UpdatedAt.AddSeconds(1));
        Assert.IsTrue(monitor.ApplyConfirmedSeek(Track, reported));
        await monitor.RefreshAsync();
        Assert.AreEqual(reported.Position, monitor.Apply(Track).Position);
        Assert.AreEqual(reported.UpdatedAt, monitor.Apply(Track).TimelineUpdatedAt);
        Assert.IsFalse(monitor.ApplyConfirmedSeek(Track with { Title = "Next" }, reported));
    }

    [TestMethod]
    public async Task RapidNativePauseAndResumeSurviveDelayedCatalogUpdates()
    {
        Sample? sample = new(false, 37, Track.Duration, Track.TimelineUpdatedAt.AddSeconds(1), Track.Title, Track.Artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(sample));
        monitor.Select(new object(), Track);

        Assert.IsTrue(await monitor.RefreshAsync());
        var paused = monitor.Apply(Track);
        Assert.IsFalse(paused.IsPlaying);
        Assert.AreEqual(37.0, paused.Position);
        sample = sample.Value with { Playing = true };
        var beforeResume = DateTimeOffset.UtcNow;
        await monitor.RefreshAsync();
        var latePause = paused with { IsPlaying = false };
        var resumed = monitor.Apply(latePause);
        Assert.IsTrue(resumed.IsPlaying);
        Assert.IsTrue(resumed.TimelineUpdatedAt >= beforeResume);
        Assert.AreEqual(37.0, resumed.Position);
    }

    [TestMethod]
    public async Task ShortPlayFreezesAtDisplayedPositionUntilQQReportsItsFinalPosition()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-12-01T16:16:05.361+08:00"));
        var paused = Track with
        {
            IsPlaying = false, Position = 36.9, Duration = 199.7,
            TimelineUpdatedAt = clock.Now.AddMinutes(-2)
        };
        var old = new Sample(false, paused.Position, paused.Duration, paused.TimelineUpdatedAt, paused.Title, paused.Artist);
        Sample? report = old;
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock);
        monitor.Select(new object(), paused);
        await monitor.RefreshAsync();

        report = old with { Playing = true };
        await monitor.RefreshAsync();
        var playing = monitor.Apply(paused);
        Assert.AreEqual(clock.Now, playing.TimelineUpdatedAt);
        clock.Now = clock.Now.AddSeconds(3.232);
        Assert.AreEqual(40.132, TaskbarExperiencePolicy.GetPosition(playing, clock.Now), 0.001);

        report = old;
        await monitor.RefreshAsync();
        var frozen = monitor.Apply(paused);
        Assert.IsFalse(frozen.IsPlaying);
        Assert.AreEqual(40.132, frozen.Position, 0.001);
        clock.Now = clock.Now.AddSeconds(1);
        Assert.IsFalse(await monitor.RefreshAsync());
        Assert.AreEqual(frozen, monitor.Apply(paused));

        report = old with { Position = 40.821, UpdatedAt = clock.Now };
        Assert.IsTrue(await monitor.RefreshAsync());
        Assert.AreEqual(40.821, monitor.Apply(paused).Position);
        Assert.AreEqual(40.821, monitor.Apply(paused with { IsPlaying = true }).Position);
        report = old;
        Assert.IsFalse(await monitor.RefreshAsync());
        Assert.AreEqual(40.821, monitor.Apply(paused).Position);

        // A genuine backward seek has a new source timestamp, even while paused.
        report = old with { Position = 10, UpdatedAt = clock.Now.AddSeconds(1) };
        Assert.IsTrue(await monitor.RefreshAsync());
        Assert.AreEqual(10.0, monitor.Apply(paused).Position);
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [DataTestMethod]
    [DataRow("现场版", 1, 0)]
    [DataRow("原专辑", 2, 0)]
    [DataRow("", 1, 0)]
    [DataRow("原专辑", 1, 13)]
    public void AReturnHintDoesNotBlockOtherEditionsOrOutliveTheNativeHandover(string album, int trackNumber, int seconds)
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        var a = QQMusicTrackPreview.Track.From("同名歌", "同一艺人");
        var b = QQMusicTrackPreview.Track.From("中间一首", "另一艺人");
        timeline.Select(session, a.Title, a.Artist, "原专辑", 1);
        timeline.Observe(new(30, 185.8, clock.Now));
        timeline.OnSkip(true, a);
        timeline.Select(session, b.Title, b.Artist, "其他专辑", 3);
        clock.Now += TimeSpan.FromSeconds(1.91);
        timeline.OnSkip(false, b);
        timeline.Select(session, a.Title, a.Artist, album, trackNumber);
        clock.Now += TimeSpan.FromSeconds(seconds);
        var newClock = new QQMusicTrackTimeline.Reading(1.7, 239.177, clock.Now);
        Assert.AreEqual(newClock, timeline.Observe(newClock));
    }

    [DataTestMethod]
    [DataRow(32.0)]
    [DataRow(32.15)]
    public async Task ResumedNativeTimestampPreservesTheFractionOfAPoll(double sourcePosition)
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-12-01T20:44:37+08:00"));
        var paused = Track with { IsPlaying = false, Position = 32, TimelineUpdatedAt = clock.Now.AddSeconds(-5) };
        Sample? report = new(false, paused.Position, paused.Duration, paused.TimelineUpdatedAt, paused.Title, paused.Artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock);
        monitor.Select(new object(), paused);
        await monitor.RefreshAsync();

        var resume = clock.Now.AddMilliseconds(85);
        report = new(true, sourcePosition, paused.Duration, resume, paused.Title, paused.Artist);
        clock.Now = resume.AddMilliseconds(245);
        await monitor.RefreshAsync();
        Assert.AreEqual(sourcePosition + 0.245, TaskbarExperiencePolicy.GetPosition(monitor.Apply(paused), clock.Now), 0.001);
        clock.Now = clock.Now.AddMilliseconds(350);
        await monitor.RefreshAsync();
        Assert.AreEqual(sourcePosition + 0.595, TaskbarExperiencePolicy.GetPosition(monitor.Apply(paused), clock.Now), 0.001);
    }

    [TestMethod]
    public async Task LateResumeTimestampCanCorrectTheClockOnceWithoutRewindingOnHeartbeats()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-12-01T20:44:37+08:00"));
        var paused = Track with { IsPlaying = false, Position = 32, TimelineUpdatedAt = clock.Now.AddSeconds(-5) };
        var parked = new Sample(false, paused.Position, paused.Duration, paused.TimelineUpdatedAt, paused.Title, paused.Artist);
        Sample? report = parked;
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock);
        monitor.Select(new object(), paused);
        await monitor.RefreshAsync();

        var actualStart = clock.Now.AddMilliseconds(85);
        clock.Now = clock.Now.AddMilliseconds(330);
        report = parked with { Playing = true };
        await monitor.RefreshAsync();
        Assert.AreEqual(clock.Now, monitor.Apply(paused).TimelineUpdatedAt);

        clock.Now = clock.Now.AddMilliseconds(350);
        report = report.Value with { UpdatedAt = actualStart };
        await monitor.RefreshAsync();
        Assert.AreEqual(32.595, TaskbarExperiencePolicy.GetPosition(monitor.Apply(paused), clock.Now), 0.001);
        clock.Now = clock.Now.AddMilliseconds(350);
        report = report.Value with { UpdatedAt = clock.Now };
        await monitor.RefreshAsync();
        Assert.AreEqual(32.945, TaskbarExperiencePolicy.GetPosition(monitor.Apply(paused), clock.Now), 0.001);
    }

    [TestMethod]
    public async Task TrackChangeDiscardsTheOldClockUntilEitherQQReaderGetsTheNewOne()
    {
        var session = new object();
        var clock = new TestClock(DateTimeOffset.Parse("2026-12-01T20:44:37+08:00"));
        var old = new QQMusicTrackTimeline.Reading(193.6, 200.6, clock.Now.AddSeconds(-6));
        var current = new QQMusicTrackTimeline.Reading(1.1, 220.3, clock.Now.AddSeconds(1));
        var timeline = new QQMusicTrackTimeline();
        var firstTrack = Track with { Position = old.Position, Duration = old.Duration, TimelineUpdatedAt = old.UpdatedAt };
        Sample? report = new(true, old.Position, old.Duration, old.UpdatedAt, firstTrack.Title, firstTrack.Artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        monitor.Select(session, firstTrack);
        timeline.Observe(old);
        await monitor.RefreshAsync();

        var next = firstTrack with { Title = "假贵族（The Guilt）", Artist = "门尼", Position = 0, Duration = 0, TimelineUpdatedAt = default };
        timeline.Select(session, next.Title, next.Artist);
        Assert.IsNull(timeline.Observe(old));
        monitor.Select(session, next);
        await monitor.RefreshAsync();
        Assert.IsTrue(timeline.WaitingForTrack);
        Assert.AreEqual(0.0, monitor.Apply(next).Duration);

        report = new(true, current.Position, current.Duration, current.UpdatedAt, next.Title, next.Artist);
        clock.Now = current.UpdatedAt.AddMilliseconds(160);
        await monitor.RefreshAsync();
        Assert.IsFalse(timeline.WaitingForTrack);
        Assert.AreEqual(1.26, TaskbarExperiencePolicy.GetPosition(monitor.Apply(next), clock.Now), 0.001);
        Assert.AreEqual(current, timeline.Observe(old));
        Assert.AreEqual(current.Duration, monitor.Apply(next).Duration);
    }

    [TestMethod]
    public void FreshReaderMaySeeTheNextClockBeforeTheTitleChanges()
    {
        var timeline = new QQMusicTrackTimeline();
        var session = new object();
        var old = new QQMusicTrackTimeline.Reading(193.6, 200.6, Track.TimelineUpdatedAt);
        var next = new QQMusicTrackTimeline.Reading(0, 220.3, old.UpdatedAt.AddSeconds(6));
        timeline.Select(session, "前一首", "歌手");
        timeline.Observe(old);
        Assert.AreEqual(old, timeline.Observe(next));
        Assert.IsFalse(timeline.CanSeek(old.Duration));
        timeline.Select(session, "新曲", "歌手");
        Assert.IsTrue(timeline.CanSeek(next.Duration));
        Assert.IsFalse(timeline.CanSeek(old.Duration));
        Assert.AreEqual(next, timeline.Observe(old with { UpdatedAt = next.UpdatedAt.AddMilliseconds(10) }));
        Assert.AreEqual(next, timeline.Observe(next));
        Assert.AreEqual(next, timeline.Observe(old));

        timeline.Select(new object(), "其他会话", "歌手");
        Assert.IsNull(timeline.Observe(old));
    }

    [TestMethod]
    public void SameDurationSupportsMidTrackEntryLateOldHeartbeatAndIdenticalPosition()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        var old = new QQMusicTrackTimeline.Reading(48, 190, clock.Now);
        timeline.Select(session, "A", "歌手");
        timeline.Observe(old);
        timeline.Select(session, "B", "歌手");
        var next = old with { Position = 112, UpdatedAt = clock.Now.AddMilliseconds(300) };
        Assert.AreEqual(next, timeline.Observe(next));
        Assert.AreEqual(next, timeline.Observe(old with { Position = 49, UpdatedAt = clock.Now.AddSeconds(1) }));

        timeline.Select(session, "C", "歌手");
        Assert.IsNull(timeline.Observe(next));
        clock.Now += QQMusicTrackTimeline.HandoverWindow;
        Assert.IsNull(timeline.Observe(next));
        var current = next with { UpdatedAt = clock.Now };
        Assert.AreEqual(current, timeline.Observe(current));
    }

    [TestMethod]
    public void DurationCorrectionWithoutTitleChangeEventuallyReplacesTheOldClock()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var timeline = new QQMusicTrackTimeline(clock);
        timeline.Select(new object(), "同一首", "歌手");
        var old = new QQMusicTrackTimeline.Reading(46, 207, clock.Now);
        var corrected = old with { Position = 2, Duration = 213, UpdatedAt = clock.Now.AddSeconds(1) };
        timeline.Observe(old);
        Assert.AreEqual(old, timeline.Observe(corrected));
        clock.Now += QQMusicTrackTimeline.HandoverWindow;
        Assert.AreEqual(corrected, timeline.Observe(corrected));
        Assert.AreEqual(corrected, timeline.Observe(old));
    }

    [DataTestMethod]
    [DataRow(false, false, 0d)]
    [DataRow(true, false, 0d)]
    [DataRow(true, true, 0d)]
    [DataRow(false, true, 0.2d)]
    public void OldClockCannotReturnUnderTheNextTitleAfterItsDurationArrivedEarly(
        bool replaceSession, bool newHeartbeat, double oldMovement)
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var timeline = new QQMusicTrackTimeline(clock);
        var session = new object();
        var old = new QQMusicTrackTimeline.Reading(104.9, 271, clock.Now.AddMinutes(-45));
        timeline.Select(session, "话题", "莫文蔚");
        timeline.Observe(old);
        if (replaceSession)
        {
            timeline.Select(null, "生成发音卡片", "");
            session = new object();
            timeline.Select(session, "话题", "莫文蔚");
            Assert.AreEqual(old, timeline.Observe(old));
        }
        var next = new QQMusicTrackTimeline.Reading(0.1, 219.25, clock.Now);
        Assert.AreEqual(old, timeline.Observe(next));
        clock.Now += TimeSpan.FromSeconds(3.2);
        next = next with { Position = 3.5, UpdatedAt = clock.Now };
        Assert.AreEqual(next, timeline.Observe(next));
        if (replaceSession)
            session = new object();
        timeline.Select(session, "哎呦喂", "YangYang");
        clock.Now += TimeSpan.FromMilliseconds(50);
        var stale = newHeartbeat ? old with { Position = old.Position + oldMovement, UpdatedAt = clock.Now } : old;
        Assert.IsNull(timeline.Observe(stale));
        Assert.IsTrue(timeline.WaitingForTrack);
        clock.Now += QQMusicTrackTimeline.HandoverWindow;
        if (newHeartbeat)
            stale = stale with { UpdatedAt = clock.Now };
        Assert.IsNull(timeline.Observe(stale));
        Assert.AreEqual(next, timeline.Observe(next));
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.AreEqual(next, timeline.Observe(old));
        Assert.IsFalse(timeline.CanSeek(old.Duration));
        timeline.Select(session, "话题", "莫文蔚");
        var replay = old with { Position = 48, UpdatedAt = clock.Now };
        Assert.AreEqual(replay, timeline.Observe(replay));
    }

    [DataTestMethod]
    [DataRow("新歌", "莫文蔚")]
    [DataRow("话题", "其他歌手")]
    public async Task FreshReaderOnlyUpdatesTransportAndClockForTheSelectedSong(string title, string artist)
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var timeline = new QQMusicTrackTimeline(clock);
        var selected = Track with { Title = "话题", Artist = "莫文蔚", Position = 104.9, Duration = 271 };
        Sample? report = new(false, 3.5, 219.25, clock.Now, title, artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        var session = new object();
        monitor.Select(session, selected);
        timeline.Observe(new(selected.Position, selected.Duration, selected.TimelineUpdatedAt));
        Assert.IsTrue(await monitor.RefreshAsync(), "The catalog must be read even when the old session emits no event.");
        Assert.IsTrue(monitor.NeedsTrackRefresh);
        Assert.AreSame(session, monitor.StaleSession);
        Assert.IsFalse(monitor.HasSample);
        Assert.AreEqual(selected, monitor.Apply(selected));
        Assert.IsTrue(timeline.CanSeek(271));

        monitor.Select(session, selected with { Title = title, Artist = artist, Duration = 0, Position = 0 });
        Assert.IsFalse(monitor.NeedsTrackRefresh);
        Assert.IsNull(monitor.StaleSession);
        Assert.IsTrue(monitor.HasSample, "The new recording already has a complete first sample.");
        Assert.AreEqual(219.25, monitor.Apply(selected with { Title = title, Artist = artist }).Duration);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ThirdSongNeverPublishesTheParkedClockOfTheFirst(bool restamped)
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var session = new object();
        var timeline = new QQMusicTrackTimeline(clock);
        var first = Track with { Title = "哎呦喂", Artist = "YangYang", IsPlaying = false,
            Position = 63.893, Duration = 219.25, TimelineUpdatedAt = clock.Now.AddMinutes(-3) };
        var parked = new Sample(false, first.Position, first.Duration, first.TimelineUpdatedAt, first.Title, first.Artist);
        Sample? report = parked;
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        monitor.Select(session, first);
        await monitor.RefreshAsync();

        var second = first with { Title = "Chamomile", Artist = "Jeff Bernat",
            Position = 1.6, Duration = 152.7, TimelineUpdatedAt = clock.Now };
        report = new(true, second.Position, second.Duration, clock.Now, second.Title, second.Artist);
        await monitor.RefreshAsync();
        monitor.Select(session, second);
        Assert.AreEqual(second.Duration, monitor.Apply(second).Duration);

        clock.Now += TimeSpan.FromSeconds(8);
        var third = first with { Title = "电台情歌", Artist = "莫文蔚" };
        report = parked with { Title = third.Title, Artist = third.Artist, UpdatedAt = restamped ? clock.Now : parked.UpdatedAt };
        await monitor.RefreshAsync();
        monitor.Select(session, third);
        Assert.IsTrue(timeline.WaitingForTrack);
        Assert.AreEqual(0d, monitor.Apply(third).Duration);
        Assert.IsFalse(timeline.CanSeek(first.Duration));
        clock.Now += QQMusicTrackTimeline.HandoverWindow;
        if (restamped)
            report = report.Value with { Position = first.Position + 0.2, UpdatedAt = clock.Now };
        await monitor.RefreshAsync();
        Assert.AreEqual(0d, monitor.Apply(third).Duration);
        clock.Now += TimeSpan.FromMilliseconds(90);
        report = report.Value with { Playing = true, Position = 2, Duration = 248.4, UpdatedAt = clock.Now };
        await monitor.RefreshAsync();
        Assert.AreEqual(248.4, monitor.Apply(third).Duration);
        Assert.AreEqual(2d, monitor.Apply(third).Position);
        Assert.IsTrue(monitor.Apply(third).IsPlaying);
    }

    [TestMethod]
    public void ReturningFromBrowserChecksTheNewTitleEvenWithARecreatedWrapper()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var timeline = new QQMusicTrackTimeline(clock);
        var old = new QQMusicTrackTimeline.Reading(104.9, 271, clock.Now);
        timeline.Select(new object(), "话题", "莫文蔚");
        timeline.Observe(old);
        timeline.Select(null, "生成发音卡片", "");
        clock.Now += TimeSpan.FromMinutes(1);
        timeline.Select(new object(), "哎呦喂", "YangYang");
        Assert.IsNull(timeline.Observe(old));
        clock.Now += QQMusicTrackTimeline.HandoverWindow;
        Assert.IsNull(timeline.Observe(old));
        var next = new QQMusicTrackTimeline.Reading(20.5, 219.25, clock.Now);
        Assert.AreEqual(next, timeline.Observe(next));
        timeline.Select(new object(), "话题", "莫文蔚");
        Assert.AreEqual(old, timeline.Observe(old));
    }

    [TestMethod]
    public async Task PauseWhilePollingUsesTheLatestCatalogPositionOfTheSameTrack()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var session = new object();
        var pending = new TaskCompletionSource<Sample?>();
        var monitor = new QQMusicPlaybackMonitor(() => pending.Task, clock);
        monitor.Select(session, Track);
        var poll = monitor.RefreshAsync();
        var afterSeek = Track with { Position = 115, TimelineUpdatedAt = clock.Now.AddMilliseconds(-200) };
        monitor.Select(session, afterSeek);
        pending.SetResult(new(false, 0, 0, default, Track.Title, Track.Artist));
        Assert.IsTrue(await poll);
        var paused = monitor.Apply(afterSeek);
        Assert.IsFalse(paused.IsPlaying);
        Assert.AreEqual(115.2, paused.Position, 0.001);
    }

    [TestMethod]
    public void ReturningToPausedRecordingAfterAnUnconfirmedTitleRestoresItsExactClock()
    {
        var timeline = new QQMusicTrackTimeline();
        var session = new object();
        var paused = new QQMusicTrackTimeline.Reading(63.893, 219.25, DateTimeOffset.UtcNow.AddMinutes(-5));
        timeline.Select(session, "哎呦喂", "YangYang");
        Assert.AreEqual(paused, timeline.Observe(paused));
        timeline.Select(session, "房间里开始下起雨", "GS.L");
        Assert.IsNull(timeline.Observe(paused));
        timeline.Select(session, "哎呦喂", "YangYang");
        Assert.AreEqual(paused, timeline.Observe(paused));
        Assert.IsTrue(timeline.CanSeek(paused.Duration));
    }

    [TestMethod]
    public async Task MissingTimelineAndUnavailableFreshSessionPreserveTransportSemantics()
    {
        Sample? sample = new(false, 0, 0, default, Track.Title, Track.Artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(sample));
        var session = new object();
        var noTimeline = Track with { Position = 0, Duration = 0, TimelineUpdatedAt = default };
        monitor.Select(session, noTimeline);
        await monitor.RefreshAsync();
        Assert.IsFalse(monitor.Apply(noTimeline).IsPlaying);
        Assert.AreEqual(false, monitor.GetPlaying(session));
        Assert.IsNull(monitor.GetPlaying(new object()));

        // Missing or ambiguous QQ session: use the original catalog's own selected player.
        sample = null;
        await monitor.RefreshAsync();
        Assert.AreEqual(noTimeline, monitor.Apply(noTimeline));
        Assert.IsNull(monitor.GetPlaying(session));
    }

    [TestMethod]
    public async Task PendingReadCannotCrossASelectionTrackOrCommandChange()
    {
        var session = new object();
        foreach (var target in new[] { "other app", "new session", "new track", "new command" })
        {
            var pending = new TaskCompletionSource<Sample?>();
            var monitor = new QQMusicPlaybackMonitor(() => pending.Task);
            monitor.Select(session, Track);
            var read = monitor.RefreshAsync();
            Assert.IsFalse(await monitor.RefreshAsync());
            switch (target)
            {
                case "other app": monitor.Select(new object(), Track with { SourceId = "OtherPlayer" }); break;
                case "new session": monitor.Select(new object(), Track); break;
                case "new track": monitor.Select(session, Track with { Title = "告诉我" }); break;
                case "new command": monitor.Invalidate(); break;
            }
            pending.SetResult(new Sample(false, 0, 0, default, Track.Title, Track.Artist));
            Assert.IsFalse(await read, target);
            Assert.AreEqual(Track, monitor.Apply(Track), target);
        }
    }

    [TestMethod]
    public async Task RapidCommandReversalStartsANewReadWhileTheOldOneIsPending()
    {
        var oldRead = new TaskCompletionSource<Sample?>();
        var newRead = new TaskCompletionSource<Sample?>();
        var reads = new Queue<Task<Sample?>>([oldRead.Task, newRead.Task]);
        var monitor = new QQMusicPlaybackMonitor(() => reads.Dequeue());
        var session = new object();
        monitor.Select(session, Track);
        monitor.Invalidate();
        var first = monitor.RefreshAsync();
        monitor.Invalidate();
        var reversed = monitor.RefreshAsync();
        newRead.SetResult(new(false, 41, Track.Duration, DateTimeOffset.UtcNow, Track.Title, Track.Artist));
        Assert.IsTrue(await reversed);
        Assert.IsFalse(monitor.Apply(Track).IsPlaying);
        oldRead.SetResult(new(true, 39, Track.Duration, DateTimeOffset.UtcNow, Track.Title, Track.Artist));
        Assert.IsFalse(await first);
        Assert.IsFalse(monitor.Apply(Track).IsPlaying);
        Assert.AreEqual(41d, monitor.Apply(Track).Position);
    }

    [TestMethod]
    public async Task PauseAfterSeek_WithStalePrePauseSmtcReading_DoesNotRewindClockBackwards_Bug101()
    {
        // Reproduces real-world QQ Music pause/resume desync (BUG-101):
        // After a verified seek to 47.25s, playback runs 7.6s to ~54.85s, then user pauses and resumes.
        // Long-lived SMTC still reports a stale pre-pause reading (48.3s stamped 6.5s ago) with Playing=false.
        // The paused clock must freeze near ~54.8s instead of rewinding 6.5s back to 48.3s.
        var t0 = DateTimeOffset.Parse("2026-12-12T04:39:57.223+08:00");
        var clock = new TestClock(t0);
        var timeline = new QQMusicTrackTimeline(clock);
        var baseline = Track with
        {
            Title = "巴音布鲁克没有海",
            Artist = "沙一汀EL",
            IsPlaying = true,
            Position = 41.8,
            Duration = 187.7,
            TimelineUpdatedAt = t0.AddSeconds(-5)
        };
        Sample? report = new(true, 41.8, baseline.Duration, baseline.TimelineUpdatedAt, baseline.Title, baseline.Artist);
        var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock, timeline);
        var session = new object();
        monitor.Select(session, baseline);
        await monitor.RefreshAsync();

        // Seek confirmed to 47.25s at t0.
        Assert.IsTrue(monitor.ApplyConfirmedSeek(baseline, new(47.25, baseline.Duration, t0)));

        // 7.6s later user pauses; stale SMTC flips Playing=false but carries 48.3s stamped 6.5s earlier.
        clock.Now = t0.AddSeconds(7.6);
        var staleStamp = t0.AddSeconds(1.1);
        report = new(false, 48.3, baseline.Duration, staleStamp, baseline.Title, baseline.Artist);
        await monitor.RefreshAsync();

        var paused = monitor.Apply(baseline);
        Assert.IsFalse(paused.IsPlaying);
        Assert.IsTrue(paused.Position >= 54.0 && paused.Position <= 55.2,
            $"BUG-101 regression: pause rewound clock to stale pre-pause SMTC reading {paused.Position:F2}s instead of freezing near ~54.8s.");

        // 0.7s later user resumes; stale SMTC still holds 48.3s @ staleStamp — must resume from ~54.8s, never 48.3s!
        clock.Now = clock.Now.AddSeconds(0.7);
        report = report.Value with { Playing = true };
        await monitor.RefreshAsync();

        var resumed = monitor.Apply(baseline);
        Assert.IsTrue(resumed.IsPlaying);
        Assert.IsTrue(resumed.Position >= 54.0 && resumed.Position <= 55.2,
            $"BUG-101 regression: resume jumped back to stale {resumed.Position:F2}s instead of continuing from paused ~54.8s.");
    }

    [TestMethod]
    public async Task StalePauseHeartbeatsAndLateResumeKeepTheFrozenClock_Bug105()
    {
        var now = DateTimeOffset.Parse("2026-12-12T04:39:57.223+08:00");
        var clock = new TestClock(now);
        var baseline = Track with { Position = 20, TimelineUpdatedAt = now, PlaybackRate = 1.5 };
        Sample? report = new(true, 20, Track.Duration, now, Track.Title, Track.Artist);
        using var monitor = new QQMusicPlaybackMonitor(() => Task.FromResult(report), clock);
        monitor.Select(new object(), baseline);
        await monitor.RefreshAsync();

        clock.Now = now.AddSeconds(6);
        monitor.Invalidate();
        report = report.Value with { Playing = false, Position = 21.5, UpdatedAt = now.AddSeconds(1) };
        await monitor.RefreshAsync();
        Assert.AreEqual(29, monitor.Apply(baseline).Position, .001);
        clock.Now = now.AddSeconds(7);
        report = report.Value with { Position = 23, UpdatedAt = now.AddSeconds(2) };
        await monitor.RefreshAsync();
        Assert.AreEqual(29, monitor.Apply(baseline).Position, .001);

        clock.Now = now.AddSeconds(8);
        monitor.Invalidate();
        report = report.Value with { Playing = true, Position = 24.5, UpdatedAt = now.AddSeconds(3) };
        await monitor.RefreshAsync();
        Assert.AreEqual(29, monitor.Apply(baseline).Position, .001);
        clock.Now = now.AddSeconds(9);
        report = report.Value with { Position = 30.5, UpdatedAt = clock.Now };
        await monitor.RefreshAsync();
        Assert.AreEqual(30.5, monitor.Apply(baseline).Position, .001);
    }

    [TestMethod]
    public void InvalidateAndPlaybackInfoChanged_ReuseSubscribedManagerWithoutDroppingSkipEvents_Bug101_Bug105()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "AFMediaBar.slnx")))
            dir = dir.Parent;
        Assert.IsNotNull(dir);

        var monitorCode = File.ReadAllText(Path.Combine(dir.FullName, "src", "AFMediaBar", "Classes", "Services", "Media", "QQMusicPlaybackMonitor.cs"));
        var serviceCode = File.ReadAllText(Path.Combine(dir.FullName, "src", "AFMediaBar", "Classes", "Services", "Media", "MediaSessionService.cs"));

        // The earlier source test required a second manager on every transport transition.
        // Check the actual lifetime and keep BUG-101 pause/resume guarantees in the clock tests above.
        const string request = "GlobalSystemMediaTransportControlsSessionManager.RequestAsync()";
        var init = monitorCode.IndexOf("GetOrCreateManagerAsync()", StringComparison.Ordinal);
        var create = monitorCode.IndexOf(request, StringComparison.Ordinal);
        Assert.IsTrue(init >= 0 && create > init);
        Assert.AreEqual(create, monitorCode.LastIndexOf(request, StringComparison.Ordinal));
        var invalidate = monitorCode.IndexOf("public void Invalidate(", StringComparison.Ordinal);
        var reset = monitorCode.IndexOf("internal void ResetNativeConnection(", StringComparison.Ordinal);
        Assert.IsFalse(monitorCode[invalidate..reset].Contains("DetachActiveSession", StringComparison.Ordinal));
        Assert.IsFalse(monitorCode[invalidate..reset].Contains("ResetNativeManager", StringComparison.Ordinal));
        StringAssert.Contains(serviceCode, "_qqPlayback.Invalidate();");
    }
}
