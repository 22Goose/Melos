using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class NativeSnapshotReadsTests
{
    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug120_FourHoursOfOneHzTimelineCannotStarveSlowAppleMetadata(bool regularMetadata)
    {
        // Virtual time, not a claim about the Windows service's CPU or COM allocations.
        const int seconds = 4 * 60 * 60;
        const int readDelayMs = 1700;
        var start = DateTimeOffset.UnixEpoch;
        var interval = MediaSessionService.ResolveAppleSnapshotPollInterval(true, MemoryPruneLevel.None, 1);
        var reads = new NativeSnapshotReads();
        var metadata = new SessionMetadataRead<string>();
        var pending = new Queue<(long Ticket, int Revision, string Track, int Due)>();
        int started = 0, peak = 0, published = 0, first = -1, deliveredEvents = 0;
        var tracks = new HashSet<string>();
        for (int ms = 0; ms < seconds * 1000 + readDelayMs; ms += 100)
        {
            var now = start.AddMilliseconds(ms);
            while (pending.TryPeek(out var item) && item.Due <= ms)
            {
                pending.Dequeue();
                if (reads.IsCurrent(item.Ticket) && metadata.SeedFromExternalRead(item.Track, now, item.Revision))
                {
                    if (first < 0) first = ms;
                    published++;
                    tracks.Add(item.Track);
                }
                reads.End(item.Ticket);
            }

            if (ms % 1000 != 0 || ms >= seconds * 1000) continue;
            var track = (ms / 180_000).ToString();
            if (regularMetadata && ms % 8000 == 0)
            {
                metadata.Invalidate();
                Assert.IsTrue(metadata.TryBeginRead(false, now, out var revision));
                Assert.IsTrue(metadata.TryComplete(revision, track, now));
                deliveredEvents++;
                tracks.Add(track);
            }

            bool watchdog = ms > 0 && ms % interval.TotalMilliseconds == 0 &&
                MediaSessionService.ShouldRunAppleWatchdogRefresh(now, metadata.CompletedAt, interval);
            // The timeline event and watchdog are separate, even on coincident ticks.
            if (metadata.Value is null) Request(watchdogTick: false);
            if (watchdog) Request(watchdogTick: true);

            void Request(bool watchdogTick)
            {
                if (reads.TryBeginSnapshot(metadata, refreshMetadata: watchdogTick, appleTimerPoll: watchdogTick) is not { } ticket)
                    return;
                pending.Enqueue((ticket, metadata.Revision, track, ms + readDelayMs));
                started++;
                peak = Math.Max(peak, pending.Count);
            }
        }

        Console.WriteLine($"timeline={seconds}, metadataEvents={deliveredEvents}, reads={started}, " +
            $"published={published}, peak={peak}, firstReadMs={first}, uniqueTracks={tracks.Count}");
        Assert.AreEqual(80, tracks.Count);
        Assert.AreEqual(regularMetadata ? 0 : 1, peak);
        Assert.AreEqual(regularMetadata ? -1 : readDelayMs, first);
        Assert.AreEqual(started, published);
        Assert.IsTrue(regularMetadata ? started == 0 : started <= seconds / interval.TotalSeconds + 1);
        Assert.AreEqual(0, pending.Count);
    }

    [TestMethod]
    public void Bug120_PendingReadFromRetiredSourceCannotBlockNewSource()
    {
        var reads = new NativeSnapshotReads();
        var old = new SessionMetadataRead<string>();
        var current = new SessionMetadataRead<string>();
        var late = reads.TryBeginSnapshot(old, false, false)!.Value;
        var fresh = reads.TryBeginSnapshot(current, true, true);
        Assert.IsNotNull(fresh);
        reads.End(late);
        Assert.IsTrue(reads.IsCurrent(fresh.Value));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug120_LateWatchdogCannotUndoANewerTitle(bool receivedMediaEvent)
    {
        var now = DateTimeOffset.UnixEpoch;
        var current = new SessionMetadataRead<string>();
        var revision = current.Revision;
        if (receivedMediaEvent) current.Invalidate(); // A menu lookup can also start without a preceding event.
        Assert.IsTrue(current.TryBeginRead(false, now, out var changed));
        Assert.IsTrue(current.TryComplete(changed, "B", now));
        Assert.IsFalse(current.SeedFromExternalRead("A", now.AddSeconds(1), revision));
        Assert.AreEqual("B", current.Value);
    }

    [TestMethod]
    public void PollSlowerThanTimerStillPublishesWithoutOverlapping()
    {
        var reads = new NativeSnapshotReads();
        long? pending = null;
        int started = 0, published = 0, peakPending = 0, inFlight = 0;
        int due = -1;
        for (int now = 0; now <= 15_000; now += 50)
        {
            if (pending is { } done && now == due)
            {
                if (reads.IsCurrent(done)) published++;
                reads.End(done);
                pending = null;
                inFlight--;
            }
            if (now < 15_000 && now % 1250 == 0 && reads.TryBeginPoll() is { } read)
            {
                pending = read;
                started++;
                peakPending = Math.Max(peakPending, ++inFlight);
                due = now + 1700;
            }
        }
        Assert.AreEqual(6, started);
        Assert.AreEqual(6, published);
        Assert.AreEqual(1, peakPending);
    }

    [TestMethod]
    public void TrackChangeAndCommandSupersedeSlowPollAndOlderCompletionsCannotUnlockThem()
    {
        var reads = new NativeSnapshotReads();
        var slow = reads.TryBeginPoll()!.Value;
        var changedTrack = reads.Begin();
        var command = reads.Begin();
        Assert.IsFalse(reads.IsCurrent(slow));
        Assert.IsFalse(reads.IsCurrent(changedTrack));
        Assert.IsTrue(reads.IsCurrent(command));
        reads.End(changedTrack);
        reads.End(slow);
        Assert.IsNull(reads.TryBeginPoll());
        reads.End(command);
        Assert.IsNotNull(reads.TryBeginPoll());
    }

    [TestMethod]
    public void ReconnectCanPollImmediatelyAndLateReturnsCannotPublishOrUnlockTheNewRead()
    {
        var reads = new NativeSnapshotReads();
        var retired = reads.Begin();
        reads.Invalidate();
        var fresh = reads.TryBeginPoll()!.Value;
        reads.End(retired);
        Assert.IsFalse(reads.IsCurrent(retired));
        Assert.IsTrue(reads.IsCurrent(fresh));
        Assert.IsNull(reads.TryBeginPoll());
        reads.End(fresh);
        Assert.IsNotNull(reads.TryBeginPoll());
    }
}
