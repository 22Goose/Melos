using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class SharedLyricsPlaybackTests
{
    private static readonly MediaSnapshot Raw = MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = "KuGou.exe", Title = "Song (Studio)", Artist = "Singer", Duration = 0
    };

    private static readonly KugouClientState Clock = new(18, 231, DateTimeOffset.UnixEpoch, MediaRepeatMode.All, true);
    private static readonly LyricsResult Import = new("share", LyricDocument.Empty);

    [TestMethod]
    public void KugouUsesTheVerifiedClientClockForBothLookupAndApplication()
    {
        var playback = new SharedLyricsPlayback();
        playback.Observe(MediaSessionService.WithKugouTimeline(Raw, null));
        var (unverified, early) = playback.Capture();
        Assert.AreEqual(0d, unverified.Duration);
        Assert.IsFalse(playback.TryApply(unverified, early, Import));

        playback.Observe(MediaSessionService.WithKugouTimeline(Raw, Clock));
        var (playing, generation) = playback.Capture();
        Assert.AreEqual(0d, Raw.Duration);
        Assert.AreEqual(231d, playing.Duration);
        Assert.AreEqual(18d, playing.Position);
        Assert.IsTrue(playing.CanSeek);
        var request = new LyricsRequest(playing.Title, playing.Artist, "", playing.Duration, null, SourceAppId: playing.SourceId);
        Assert.IsTrue(KugouShareLyrics.MatchesRecording(request, playing.Title, playing.Artist, 231000));
        Assert.IsFalse(KugouShareLyrics.MatchesRecording(request, playing.Title, playing.Artist, 234000));

        // During lookup SMTC starts reporting its own usable clock for the same song.
        var hydrated = Raw with { Duration = 231, Position = 21, CanSeek = true };
        playback.Observe(MediaSessionService.WithKugouTimeline(hydrated, Clock));
        Assert.IsTrue(playback.TryApply(playing, generation, Import));
        var result = playback.Observe(MediaSessionService.WithKugouTimeline(hydrated, Clock));
        Assert.AreSame(Import, result.Lyrics);
        Assert.AreEqual(21d, result.Position);
        Assert.AreSame(Import, playback.Observe(MediaSessionService.WithKugouTimeline(Raw, Clock)).Lyrics);
    }

    [TestMethod]
    public void OldRequestsCannotReviveAfterChangingRecordingOrLosingTheClientClock()
    {
        var song = MediaSessionService.WithKugouTimeline(Raw, Clock);
        foreach (var other in new[]
        {
            MediaSnapshot.Disconnected, Raw,
            song with { Title = "Song (Live)" }, song with { Artist = "Cover" },
            song with { SourceId = "SodaMusic.exe" }, song with { Duration = 235 }
        })
        {
            var playback = new SharedLyricsPlayback();
            playback.Observe(song);
            var (before, generation) = playback.Capture();
            Assert.IsTrue(playback.TryApply(before, generation, Import));
            Assert.AreSame(Import, playback.Observe(song).Lyrics);
            Assert.IsNull(playback.Observe(other).Lyrics);
            Assert.IsNull(playback.Observe(song).Lyrics);
            Assert.IsFalse(playback.TryApply(before, generation, Import));
        }
    }

    [TestMethod]
    public void PlaybackRequiresTheSameCreditsEvenWhenDisplayTextLooksIdentical()
    {
        var playback = new SharedLyricsPlayback();
        var song = Raw with { SourceId = "SodaMusic.exe", Artist = "A, B", ArtistCredits = ["A", "B"], Duration = 120 };
        playback.Observe(song);
        var (before, generation) = playback.Capture();
        playback.Observe(song with { ArtistCredits = ["A", "B"] });
        Assert.IsTrue(playback.TryApply(before, generation, Import));
        Assert.IsNull(playback.Observe(song with { ArtistCredits = ["A, B"] }).Lyrics);
        Assert.IsFalse(playback.TryApply(before, generation, Import));
    }

    [TestMethod]
    public void SmallSuccessiveDurationChangesCannotDriftAwayFromTheVerifiedRecording()
    {
        var playback = new SharedLyricsPlayback();
        playback.Observe(Raw with { Duration = 231 });
        var (song, generation) = playback.Capture();
        Assert.IsTrue(playback.TryApply(song, generation, Import));
        Assert.AreSame(Import, playback.Observe(song with { Duration = 233 }).Lyrics);
        Assert.IsNull(playback.Observe(song with { Duration = 234 }).Lyrics);
        Assert.IsFalse(playback.TryApply(song, generation, Import));
    }
}
