using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Components;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证 QQ 同名录音切换时的交互与通知。 / Checks interactions and notifications across same-title QQ Music recordings.</summary>
[TestClass]
public sealed class QQMusicRecordingPresentationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private static MediaSnapshot Studio => MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = QQMusicPlaybackMonitor.SourceId, Title = "Song", Artist = "Singer",
        IsPlaying = true, CanPlayPause = true, CanSeek = true, PlaybackRate = 1, Position = 74, Duration = 200,
        TimelineUpdatedAt = Now, QQRecordingVersion = 1, QQAlbumTitle = "Studio", QQTrackNumber = 1
    };

    private static MediaSnapshot OtherEdition(bool differentAlbum) => Studio with
    {
        QQRecordingVersion = 2, QQAlbumTitle = differentAlbum ? "Live" : "Studio",
        QQTrackNumber = differentAlbum ? 1 : 2, Position = 72.2, TimelineUpdatedAt = Now.AddMilliseconds(200)
    };

    [DataTestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void Bug179_OldPlayOrPauseCannotCoverTheNextRecording(bool differentAlbum, bool playing)
    {
        var latch = new MediaPlaybackExpectation();
        var next = OtherEdition(differentAlbum) with { IsPlaying = playing };
        latch.Arm(Studio with { IsPlaying = playing }, !playing, Now);
        Assert.AreEqual(next, latch.Present(next));
        Assert.AreEqual(next, latch.Apply(next, false, next.TimelineUpdatedAt));
        Assert.IsFalse(latch.IsActive);
        latch.Arm(Studio, !playing, Now);
        var waiting = next with { Duration = 0, Position = 0, CanSeek = false, TimelineUpdatedAt = default };
        Assert.AreEqual(waiting, latch.Apply(waiting, true, Now));
        Assert.IsFalse(latch.IsActive);
    }

    [TestMethod]
    public void Bug179_OnlyTheSelectedRecordingKeepsItsPendingCommand()
    {
        var latch = new MediaPlaybackExpectation();
        var pending = Studio with { QQAlbumTitle = null, QQTrackNumber = 0, Duration = 0 };
        latch.Arm(pending, false, Now);
        Assert.IsFalse(latch.Apply(Studio, false, Now).IsPlaying);
        Assert.IsTrue(latch.IsActive);
        var anotherSource = Studio with { SourceId = "Other" };
        Assert.AreEqual(anotherSource, latch.Apply(anotherSource, false, Now));
        Assert.IsFalse(latch.IsActive);
        latch.Arm(Studio, false, Now);
        latch.Apply(MediaSnapshot.Disconnected, false, Now);
        Assert.IsFalse(latch.IsActive);
        Assert.AreEqual(Studio, latch.Apply(Studio, false, Now));
        latch.Arm(anotherSource, false, Now);
        Assert.IsFalse(latch.Apply(anotherSource with { QQRecordingVersion = 2 }, false, Now).IsPlaying);
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug180_CapsulePanelAndFocusRejectInteractionFromEarlierEdition(bool differentAlbum)
    {
        var next = OtherEdition(differentAlbum);
        var displayed = PlaybackIdentity.From(Studio);
        Assert.AreNotEqual(displayed, PlaybackIdentity.From(next));
        Assert.AreNotEqual(TaskBarMediaControl.BuildProgressTrackKey(Studio), TaskBarMediaControl.BuildProgressTrackKey(next));
        Assert.IsFalse(TaskbarFullPanelWindow.IsTimelineOnlyUpdate(Studio, next));
        Assert.IsFalse(FocusLyricsWindow.MatchesRecording(displayed, Studio.Duration, next));
        Assert.IsFalse(FocusLyricsWindow.MatchesRecording(displayed, 0, next with { Duration = 0 }));
        Assert.IsFalse(FocusLyricsWindow.MatchesRecording(displayed, 200, Studio with { SourceId = "Other" }));
        Assert.IsFalse(FocusLyricsWindow.MatchesRecording(displayed, 200, MediaSnapshot.Disconnected));
    }

    [TestMethod]
    public void Bug180_NormalProgressAndMetadataCompletionRemainOnTheFastPath()
    {
        var partial = Studio with { QQAlbumTitle = null, QQTrackNumber = 0 };
        var tick = Studio with { Position = 74.2, TimelineUpdatedAt = Now.AddMilliseconds(200) };
        Assert.IsTrue(TaskbarFullPanelWindow.IsTimelineOnlyUpdate(partial, tick));
        Assert.AreEqual(TaskBarMediaControl.BuildProgressTrackKey(partial), TaskBarMediaControl.BuildProgressTrackKey(tick));
        Assert.IsTrue(FocusLyricsWindow.MatchesRecording(PlaybackIdentity.From(partial), 0, tick));
        Assert.IsTrue(FocusLyricsWindow.MatchesRecording(PlaybackIdentity.From(tick), 200, partial));
        var other = Studio with { SourceId = "Other" };
        var otherTick = OtherEdition(true) with { SourceId = other.SourceId };
        Assert.IsTrue(TaskbarFullPanelWindow.IsTimelineOnlyUpdate(other, otherTick));
        Assert.AreEqual(TaskBarMediaControl.BuildProgressTrackKey(other), TaskBarMediaControl.BuildProgressTrackKey(otherTick));
        Assert.IsTrue(FocusLyricsWindow.MatchesRecording(PlaybackIdentity.From(other), 201.9, otherTick));
        Assert.IsFalse(FocusLyricsWindow.MatchesRecording(PlaybackIdentity.From(other), 202, otherTick));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug181_NotifyOnceWhenDifferentEditionStartsPlaying(bool differentAlbum)
    {
        var next = OtherEdition(differentAlbum);
        var policy = new TrackChangeNotificationPolicy();
        Assert.IsFalse(policy.ShouldNotify(Studio));
        Assert.IsTrue(policy.ShouldNotify(next, out var changed));
        Assert.IsTrue(changed);
        Assert.IsFalse(policy.ShouldNotify(next));
        Assert.IsFalse(policy.ShouldNotify(Studio with { IsPlaying = false }, out changed));
        Assert.IsTrue(changed);
        Assert.IsFalse(policy.ShouldNotify(Studio with { IsPlaying = false }, out changed));
        Assert.IsFalse(changed);
        Assert.IsTrue(policy.ShouldNotify(Studio));
        Assert.IsFalse(policy.ShouldNotify(Studio));
    }

    [TestMethod]
    public void Bug181_MissingDetailsDoNotEraseKnownEditionOrCreateFalseNotifications()
    {
        var policy = new TrackChangeNotificationPolicy();
        var partial = Studio with { QQAlbumTitle = null, QQTrackNumber = 0, Artist = "", QQRecordingVersion = null };
        Assert.IsFalse(policy.ShouldNotify(partial));
        Assert.IsFalse(policy.ShouldNotify(Studio));
        Assert.IsFalse(policy.ShouldNotify(Studio with { QQAlbumTitle = " STUDIO ", QQRecordingVersion = 2,
            Title = " song ", Artist = "singer" }));
        Assert.IsFalse(policy.ShouldNotify(MediaSnapshot.Disconnected));
        Assert.IsFalse(policy.ShouldNotify(Studio with { QQRecordingVersion = 3 }));
        Assert.IsFalse(policy.ShouldNotify(partial));
        Assert.IsTrue(policy.ShouldNotify(OtherEdition(true)));
        Assert.IsFalse(policy.ShouldNotify(partial));
        Assert.IsTrue(policy.ShouldNotify(OtherEdition(true) with { QQTrackNumber = 2 }));
    }

    [TestMethod]
    public void Bug181_PreviewAndOtherPlayersKeepExistingNotificationRules()
    {
        var policy = new TrackChangeNotificationPolicy();
        Assert.IsFalse(policy.ShouldNotify(Studio));
        var preview = Studio with { Title = "Next", QQAlbumTitle = null, QQTrackNumber = 0,
            Duration = 0, TimelineUpdatedAt = default };
        Assert.IsTrue(policy.ShouldNotify(preview));
        Assert.IsFalse(policy.ShouldNotify(OtherEdition(true) with { Title = "Next" }));
        var other = Studio with { SourceId = "Other" };
        Assert.IsTrue(policy.ShouldNotify(other));
        Assert.IsFalse(policy.ShouldNotify(OtherEdition(true) with { SourceId = "Other" }));
        Assert.IsTrue(policy.ShouldNotify(other with { Artist = "Other singer" }));
        Assert.IsTrue(policy.ShouldNotify(Studio));
    }
}
