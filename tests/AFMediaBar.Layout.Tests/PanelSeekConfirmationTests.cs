using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class PanelSeekConfirmationTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 8, 0, 0, TimeSpan.Zero);
    private static MediaSnapshot Track(bool playing = false) => MediaSnapshot.Disconnected with
    {
        IsConnected = true, CanSeek = true, IsPlaying = playing, SourceId = "player", Title = "Song", Artist = "Artist",
        Position = 20, Duration = 240, TimelineUpdatedAt = Now - TimeSpan.FromSeconds(1)
    };

    [TestMethod]
    public void StaleTimelineCannotPullTheReleasedThumbBack()
    {
        var state = new PanelSeekConfirmation();
        var track = Track();
        state.Begin(track, 120, Now);
        var held = state.Read(track with { SourceName = "Artwork refresh" }, Now + TimeSpan.FromSeconds(1));
        Assert.IsTrue(held.IsHolding);
        Assert.AreEqual(120, held.Position);
        Assert.AreEqual(PanelSeekOutcome.Waiting, held.Outcome);
    }

    [TestMethod]
    public void FreshMatchingTimelineConfirmsButFreshWrongPositionDoesNot()
    {
        var state = new PanelSeekConfirmation();
        var track = Track();
        state.Begin(track, 120, Now);
        Assert.IsTrue(state.Read(track with { TimelineUpdatedAt = Now }, Now).IsHolding);
        var confirmed = state.Read(track with { Position = 120, TimelineUpdatedAt = Now }, Now + TimeSpan.FromMilliseconds(300));
        Assert.IsFalse(confirmed.IsHolding);
        Assert.AreEqual(PanelSeekOutcome.Confirmed, confirmed.Outcome);
        Assert.AreEqual(120, confirmed.Position);
        Assert.IsFalse(state.IsPending);
    }

    [TestMethod]
    public void UnchangedTimestampDoesNotConfirmEvenWhenItsOldPositionCoincides()
    {
        var state = new PanelSeekConfirmation();
        var track = Track();
        state.Begin(track, 20, Now);
        Assert.IsTrue(state.Read(track, Now + TimeSpan.FromMilliseconds(100)).IsHolding);
    }

    [TestMethod]
    public void PlayingHoldAdvancesAtPlaybackRateAndPauseKeepsItsCurrentPosition()
    {
        var state = new PanelSeekConfirmation();
        var track = Track(true) with { PlaybackRate = 2 };
        state.Begin(track, 100, Now);
        Assert.AreEqual(102, state.Read(track, Now + TimeSpan.FromSeconds(1)).Position);
        Assert.AreEqual(104, state.Read(track with { IsPlaying = false }, Now + TimeSpan.FromSeconds(2)).Position);
        Assert.AreEqual(104, state.Read(track with { IsPlaying = false }, Now + TimeSpan.FromSeconds(3)).Position);
    }

    [TestMethod]
    public void UnconfirmedRequestTimesOutOnceAndRestoresActualPosition()
    {
        var state = new PanelSeekConfirmation();
        var track = Track();
        state.Begin(track, 160, Now);
        var timedOut = state.Read(track, Now + PanelSeekConfirmation.ConfirmationTimeout);
        Assert.IsFalse(timedOut.IsHolding);
        Assert.AreEqual(20, timedOut.Position);
        Assert.AreEqual(PanelSeekOutcome.TimedOut, timedOut.Outcome);
        Assert.AreEqual(PanelSeekOutcome.None, state.Read(track, Now + TimeSpan.FromSeconds(10)).Outcome);
    }

    [TestMethod]
    public void NewTrackOrLostSeekCapabilityCancelsAnOldRequest()
    {
        foreach (var next in new[] { Track() with { Title = "Next song" }, Track() with { SourceId = "other" },
            Track() with { Artist = "Other artist" }, Track() with { Duration = 100 }, Track() with { CanSeek = false },
            MediaSnapshot.Disconnected })
        {
            var state = new PanelSeekConfirmation();
            state.Begin(Track(), 160, Now);
            var result = state.Read(next, Now + TimeSpan.FromMilliseconds(100));
            Assert.AreEqual(PanelSeekOutcome.ContextChanged, result.Outcome);
            Assert.IsFalse(result.IsHolding);
        }
    }

    [TestMethod]
    public void OldCompletionOrFailureCannotClearANewerRequest()
    {
        var state = new PanelSeekConfirmation();
        var old = state.Begin(Track(), 60, Now);
        var current = state.Begin(Track(), 160, Now + TimeSpan.FromMilliseconds(100));
        Assert.IsFalse(state.Fail(old));
        Assert.AreEqual(160, state.Read(Track(), Now + TimeSpan.FromMilliseconds(200)).Position);
        Assert.IsTrue(state.Fail(current));
        Assert.IsFalse(state.IsPending);
    }

    [TestMethod]
    public void CloseCancellationAndInvalidRangesNeverLeaveAHold()
    {
        var state = new PanelSeekConfirmation();
        var request = state.Begin(Track(), 160, Now);
        state.Cancel();
        Assert.IsFalse(state.Fail(request));
        Assert.IsFalse(state.Read(Track(), Now).IsHolding);
        Assert.AreEqual(0, state.Begin(Track() with { Duration = double.NaN }, 50, Now));
        Assert.AreEqual(0, state.Begin(Track() with { CanSeek = false }, 50, Now));
        Assert.AreEqual(0, state.Begin(MediaSnapshot.Disconnected, 50, Now));
    }

    [TestMethod]
    public void TargetsStayInsideTheTrackIncludingBothEndpoints()
    {
        foreach (var (target, expected) in new[] { (-20d, 0d), (300d, 240d), (double.NaN, 0d) })
        {
            var state = new PanelSeekConfirmation();
            state.Begin(Track(), target, Now);
            Assert.AreEqual(expected, state.Read(Track(), Now).Position);
        }
    }

    [TestMethod]
    public void BufferedAsyncSeekStartingAtTargetConfirmsWhileUnseekedTrajectoryDoesNot()
    {
        // Player buffers 1.4s during an online seek to 100s and begins playback at 100.0s at T0+1.4s.
        var state = new PanelSeekConfirmation();
        var track = Track(playing: true);
        state.Begin(track, 100, Now);
        var buffered = state.Read(
            track with { Position = 100.0, TimelineUpdatedAt = Now + TimeSpan.FromMilliseconds(1400) },
            Now + TimeSpan.FromMilliseconds(1400));
        Assert.IsFalse(buffered.IsHolding);
        Assert.AreEqual(PanelSeekOutcome.Confirmed, buffered.Outcome);
        Assert.AreEqual(100.0, buffered.Position, 1e-6);

        // 2x playback rate with 0.8s buffering must also confirm.
        var fastState = new PanelSeekConfirmation();
        var fastTrack = Track(playing: true) with { PlaybackRate = 2.0 };
        fastState.Begin(fastTrack, 120, Now);
        var fastConfirmed = fastState.Read(
            fastTrack with { Position = 120.0, TimelineUpdatedAt = Now + TimeSpan.FromMilliseconds(800) },
            Now + TimeSpan.FromMilliseconds(800));
        Assert.AreEqual(PanelSeekOutcome.Confirmed, fastConfirmed.Outcome);

        // Unseeked natural playback continuing near 20s + 1.4s must NOT falsely confirm a jump to 100s.
        var unseekedState = new PanelSeekConfirmation();
        unseekedState.Begin(track, 100, Now);
        var unseeked = unseekedState.Read(
            track with { Position = 22.4, TimelineUpdatedAt = Now + TimeSpan.FromMilliseconds(1400) },
            Now + TimeSpan.FromMilliseconds(1400));
        Assert.IsTrue(unseeked.IsHolding);
        Assert.AreEqual(PanelSeekOutcome.Waiting, unseeked.Outcome);
    }

    [TestMethod]
    public void PeekReportsTimeoutWithoutConsumingPendingState()
    {
        var state = new PanelSeekConfirmation();
        var track = Track();
        state.Begin(track, 160, Now);

        var peeked = state.Peek(track, Now + PanelSeekConfirmation.ConfirmationTimeout);
        Assert.AreEqual(PanelSeekOutcome.TimedOut, peeked.Outcome);
        Assert.IsTrue(state.IsPending, "Peek must never clear _pending before UpdateProgress consumes TimedOut.");

        var consumed = state.Read(track, Now + PanelSeekConfirmation.ConfirmationTimeout);
        Assert.AreEqual(PanelSeekOutcome.TimedOut, consumed.Outcome);
        Assert.IsFalse(state.IsPending);
    }

    [TestMethod]
    public void SmallSeeksRequireDirectionalMovementBeyondNaturalPlayback_Bug104()
    {
        var observed = Now.AddMilliseconds(150);
        foreach (var playing in new[] { false, true })
        foreach (var direction in new[] { -1, 1 })
        foreach (var step in new[] { .25, .5, .75, 1, 1.2, 1.25, 1.26, 1.5, 2, 2.5, 3 })
        {
            var state = new PanelSeekConfirmation();
            var track = Track(playing) with { TimelineUpdatedAt = Now };
            var target = 20 + direction * step;
            var natural = 20 + (playing ? .15 : 0);
            var context = $"playing={playing} target={target}";
            state.Begin(track, target, Now);
            var heartbeat = track with { Position = natural, TimelineUpdatedAt = observed };
            Assert.AreEqual(PanelSeekOutcome.Waiting, state.Read(heartbeat, observed).Outcome, context);
            Assert.AreEqual(PanelSeekOutcome.Waiting,
                state.Read(heartbeat with { Position = natural - direction * .1 }, observed).Outcome, context);
            Assert.AreEqual(PanelSeekOutcome.Confirmed,
                state.Read(heartbeat with { Position = natural + direction * step }, observed).Outcome, context);
        }
    }

    [TestMethod]
    public void NaturalTrajectoryUsesTransportClockAndCanPauseDuringHold_Bug104()
    {
        var state = new PanelSeekConfirmation();
        var track = Track(true) with { TimelineUpdatedAt = Now, PlaybackRate = 2 };
        state.Begin(track, 19, Now);
        var paused = track with { IsPlaying = false, Position = 20.5, TimelineUpdatedAt = Now.AddSeconds(.25) };
        Assert.IsTrue(state.Read(paused, paused.TimelineUpdatedAt).IsHolding);
        var stillPaused = paused with { TimelineUpdatedAt = Now.AddSeconds(2) };
        Assert.IsTrue(state.Read(stillPaused, stillPaused.TimelineUpdatedAt).IsHolding);
        Assert.AreEqual(PanelSeekOutcome.Confirmed, state.Read(
            stillPaused with { Position = 19.5 }, stillPaused.TimelineUpdatedAt).Outcome);

        state.Begin(track, 20, Now);
        Assert.AreEqual(PanelSeekOutcome.Confirmed, state.Read(paused, paused.TimelineUpdatedAt).Outcome);
        state.Begin(track with { Position = 239.9 }, 240, Now);
        Assert.AreEqual(PanelSeekOutcome.Waiting, state.Read(
            paused with { Position = 240 }, paused.TimelineUpdatedAt).Outcome);
    }

    [TestMethod]
    public void NativePlayerReadbacksRejectStaticOrNaturalSmallSeeks_Bug104()
    {
        var elapsed = TimeSpan.FromMilliseconds(150);
        foreach (var direction in new[] { -1, 1 })
        foreach (var playing in new[] { false, true })
        {
            var target = 20 + direction;
            var natural = 20 + (playing ? .15 : 0);
            foreach (var observed in new[] { 20, natural })
            {
                Assert.IsFalse(KugouClientControls.IsSeekClockConfirmed(20, target, 240, playing, elapsed, observed));
                Assert.IsFalse(NetEaseProgress.IsSeekReadbackConfirmed(20, target, 240, observed, !playing, elapsed));
                Assert.IsFalse(KuwoClientControls.IsSeekConfirmed(20, target, 240, playing, elapsed, observed));
            }
            Assert.IsFalse(QQMusicSeekConfirmation.IsNativeClockConfirmed(20, target, 240, playing, Now, 20, Now + elapsed));
            Assert.IsTrue(QQMusicSeekConfirmation.IsNativeClockConfirmed(20, target, 240, playing, Now, target, Now + elapsed));
            Assert.IsTrue(KugouClientControls.IsSeekClockConfirmed(20, target, 240, playing, elapsed, target));
            Assert.IsTrue(NetEaseProgress.IsSeekReadbackConfirmed(20, target, 240, target, !playing, elapsed));
            Assert.IsTrue(KuwoClientControls.IsSeekConfirmed(20, target, 240, playing, elapsed, target));
        }
    }

    [TestMethod]
    public async Task SupersededSeekDoesNotCompleteOrSendFromAnotherWindow_Bug104()
    {
        var order = new MediaSeekCoordinator();
        var first = order.Begin();
        var confirmation = new PanelSeekConfirmation();
        confirmation.Begin(Track(), 80, Now, first);
        var finish = new TaskCompletionSource<SeekDispatchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<bool>? nativeIsCurrent = null;
        var started = order.RunAsync(first, null, active =>
        {
            nativeIsCurrent = active;
            return finish.Task;
        }, default);
        Assert.IsTrue(nativeIsCurrent!());

        int sends = 0;
        Task<SeekDispatchResult> Send(Func<bool> current)
        {
            ++sends;
            Assert.IsTrue(current());
            return Task.FromResult(SeekDispatchResult.PendingAsync);
        }
        var stale = order.RunAsync(order.Begin(), null, Send, default);
        var latest = order.RunAsync(order.Begin(), null, Send, default);
        Assert.IsFalse(nativeIsCurrent());
        Assert.AreEqual(0, sends);
        Assert.AreEqual(PanelSeekOutcome.ContextChanged,
            confirmation.Read(Track(), Now.AddSeconds(6)).Outcome, "A replaced seek must not time out in another window.");
        finish.SetResult(SeekDispatchResult.Verified);
        Assert.AreEqual(SeekDispatchResult.Failed, await started);
        Assert.AreEqual(SeekDispatchResult.Failed, await stale);
        Assert.AreEqual(SeekDispatchResult.PendingAsync, await latest);
        Assert.AreEqual(1, sends);
    }

    [TestMethod]
    public async Task DelayedKeyboardSeekCannotOverrideANewerClick_Bug104()
    {
        var order = new MediaSeekCoordinator();
        var firstKey = order.Begin();
        var repeatedKey = order.Begin();
        var clicked = order.Begin();
        var sends = new List<string>();
        Task<SeekDispatchResult> Send(MediaSeekCoordinator.Request intent, string origin) =>
            order.RunAsync(intent, null, _ =>
            {
                sends.Add(origin);
                return Task.FromResult(SeekDispatchResult.PendingAsync);
            }, default);

        Assert.AreEqual(SeekDispatchResult.PendingAsync, await Send(clicked, "desktop"));
        // The panel's key-repeat timers expire after the click. Neither key may reclaim the player.
        Assert.AreEqual(SeekDispatchResult.Failed, await Send(firstKey, "first key"));
        Assert.AreEqual(SeekDispatchResult.Failed, await Send(repeatedKey, "next key"));
        Assert.IsTrue(clicked.IsCurrent);
        CollectionAssert.AreEqual(new[] { "desktop" }, sends);

        // Pin the WPF ordering as well: the request must exist before waiting for key repeats.
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "src", "AFMediaBar", "Views", "Windows", "TaskbarFullPanelWindow.Interactions.cs")));
        var input = source.IndexOf("private void ProgressSlider_ValueChanged", StringComparison.Ordinal);
        var reserve = source.IndexOf("_mediaSessionService.BeginSeekRequest()", input, StringComparison.Ordinal);
        var debounce = source.IndexOf("await Task.Delay(", input, StringComparison.Ordinal);
        var hold = source.IndexOf("_seekConfirmation.Begin(", input, StringComparison.Ordinal);
        Assert.IsTrue(input >= 0 && reserve > input && debounce > reserve && hold > debounce,
            "Key repeat delay must follow intent registration and precede transport confirmation.");
    }

    [TestMethod]
    public async Task RecordingReplacementOrClosedOwnerCannotReviveAQueuedSeek_Bug104()
    {
        var order = new MediaSeekCoordinator();
        var first = order.Begin();
        order.Invalidate();
        bool sent = false;
        Task<SeekDispatchResult> Send(Func<bool> _)
        {
            sent = true;
            return Task.FromResult(SeekDispatchResult.Verified);
        }

        Assert.AreEqual(SeekDispatchResult.Failed, await order.RunAsync(first, null, Send, default));
        Assert.AreEqual(SeekDispatchResult.Failed, await order.RunAsync(order.Begin(), () => false, Send, default));
        Assert.IsFalse(sent);
        Assert.AreEqual(SeekDispatchResult.Verified, await order.RunAsync(order.Begin(), () => true, Send, default));
    }
}
