using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证延迟搜索和手工歌词绑定的生命周期。 / Checks delayed lyric lookups and manual share lifetimes.</summary>
[TestClass]
public sealed class LyricsRecordingBoundaryTests
{
    private static readonly LyricsResult Imported = new("Share", LyricsTextParser.Parse("[00:01.00]Imported"));
    private static readonly LyricsResult Native = new("Player", LyricsTextParser.Parse("[00:02.00]Original"));

    private sealed class Provider : ILyricsProvider
    {
        public string SourceName => LyricsSourceCatalog.QQMusic;
        internal List<LyricsRequest> Calls { get; } = [];

        public Task<LyricsResult?> GetLyricsAsync(LyricsRequest request, CancellationToken token)
        {
            Calls.Add(request);
            return Task.FromResult<LyricsResult?>(request.DurationSeconds == 200 ? Native : null);
        }
    }

    [TestMethod]
    [DataRow(QQMusicPlaybackMonitor.SourceId)]
    [DataRow("foobar2000.exe")]
    public async Task Bug193_EndOfTrackDelayKeepsKnownDurationAndDoesNotPoisonTheCache(string source)
    {
        var provider = new Provider();
        var builder = new MediaSnapshotBuilder(new LyricsService(provider));
        try
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            builder.EnrichmentCompleted += () => completed.TrySetResult();
            LyricsResult? Read(double position) => builder.GetLyrics("session", source, "Song", "Artist", "Album", position, 200, false);
            Assert.IsNull(Read(199));
            Assert.AreEqual(0, provider.Calls.Count);
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(200d, provider.Calls.Single().DurationSeconds);
            Assert.AreSame(Native, Read(25));
            Assert.AreEqual(1, provider.Calls.Count);
        }
        finally { builder.DisposeStandaloneLyrics(); }
    }

    [TestMethod]
    public void Bug193_UnconfirmedHandoverCannotReadTheOutgoingDurationEntry()
    {
        var provider = new Provider();
        var builder = new MediaSnapshotBuilder(new LyricsService(provider));
        try
        {
            LyricsResult? Read(bool waiting) => builder.GetLyrics("session", QQMusicPlaybackMonitor.SourceId,
                "Song", "Artist", "Album", 25, 200, waiting);
            Assert.AreSame(Native, Read(false));
            Assert.IsNull(Read(true));
            Assert.AreSame(Native, Read(false));
            Assert.AreEqual(1, provider.Calls.Count);
        }
        finally { builder.DisposeStandaloneLyrics(); }
    }

    [TestMethod]
    [DataRow("KuGou.exe", false)]
    [DataRow("SodaMusic.exe", true)]
    [DataRow("KwMusic.exe", true)]
    public void Bug194_DurationDriftAndReturnCannotReviveAnOldShare(string source, bool alreadyImported)
    {
        var song = MediaSnapshot.Disconnected with
        {
            IsConnected = true, SourceId = source, Title = "Song", Artist = "Singer", Lyrics = Native, Duration = 200
        };
        var playback = new SharedLyricsPlayback();
        playback.Observe(song);
        var (initial, generation) = playback.Capture();
        if (alreadyImported) Assert.IsTrue(playback.TryApply(initial, generation, Imported));
        Assert.AreSame(alreadyImported ? Imported : Native, playback.Observe(song with { Duration = 202 }).Lyrics);
        Assert.AreSame(Native, playback.Observe(song with { Duration = 203 }).Lyrics);
        playback.Observe(song with { Duration = 201 });
        Assert.AreSame(Native, playback.Observe(song).Lyrics);
        Assert.IsFalse(playback.TryApply(initial, generation, Imported));
        var (current, newGeneration) = playback.Capture();
        Assert.IsTrue(playback.TryApply(current, newGeneration, Imported));
        Assert.AreSame(Imported, playback.Observe(song).Lyrics);
        Assert.AreSame(Native, playback.Observe(song with { SourceId = "AnotherPlayer" }).Lyrics);
    }

    [TestMethod]
    public void Bug194_ImportStartedAfterAClockCorrectionUsesItsOwnOriginalDuration()
    {
        var song = MediaSnapshot.Disconnected with
        {
            IsConnected = true, SourceId = "KuGou.exe", Title = "Song", Artist = "Singer", Lyrics = Native, Duration = 200
        };
        var playback = new SharedLyricsPlayback();
        playback.Observe(song);
        var (first, firstGeneration) = playback.Capture();
        Assert.IsTrue(playback.TryApply(first, firstGeneration, Imported));
        Assert.AreSame(Imported, playback.Observe(song with { Duration = 202 }).Lyrics);
        var (initial, generation) = playback.Capture();
        Assert.IsFalse(playback.TryApply(first, firstGeneration, Native));

        foreach (var duration in new[] { 200, 199, 200, 202 })
        {
            Assert.AreSame(Imported, playback.CurrentLyrics);
            Assert.AreSame(Imported, playback.Observe(song with { Duration = duration }).Lyrics);
        }
        Assert.IsFalse(playback.TryApply(initial, generation, Native));
        Assert.AreSame(Imported, playback.CurrentLyrics);
        var (current, newGeneration) = playback.Capture();
        Assert.IsTrue(playback.TryApply(current, newGeneration, Native));
        Assert.AreSame(Native, playback.Observe(song).Lyrics);
    }
}
