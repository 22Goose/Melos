using System;
using System.IO;
using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class ArtworkRecoveryTests
{
    private sealed class Clock : TimeProvider
    {
        private long _milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public void Advance(long milliseconds) => _milliseconds += milliseconds;
    }

    [STATestMethod]
    public void MissingArtworkRetriesOnTheNextPollAfterCooldownAndSuccessStaysCached()
    {
        var clock = new Clock();
        var cache = new ProviderArtworkCache(clock);
        Assert.IsTrue(cache.TryBeginLoad("A"));
        cache.Record("A", null);
        cache.EndLoad("A");

        for (var tick = 0; tick < 150; tick++)
        {
            Assert.IsNull(cache.Get("A"));
            Assert.IsFalse(cache.TryBeginLoad("A"));
            clock.Advance(100);
        }

        Assert.IsTrue(cache.TryBeginLoad("A"));
        Assert.IsFalse(cache.TryBeginLoad("A"));
        var image = new DrawingImage();
        cache.Record("A", image);
        cache.EndLoad("A");
        clock.Advance(600_000);
        Assert.AreSame(image, cache.Get("A"));
        Assert.IsFalse(cache.TryBeginLoad("A"));
    }

    [TestMethod]
    public void MissesArePerTrackAndDoNotDelayAnInterruptedRequest()
    {
        var clock = new Clock();
        var cache = new ProviderArtworkCache(clock);
        Assert.IsTrue(cache.TryBeginLoad("A"));
        Assert.IsTrue(cache.TryBeginLoad("B"));
        cache.EndLoad("A"); // cancelled on track change
        cache.Record("B", null);
        cache.EndLoad("B");
        Assert.IsTrue(cache.TryBeginLoad("A"));
        cache.EndLoad("A");
        Assert.IsFalse(cache.TryBeginLoad("B"));
        clock.Advance(15_000);
        Assert.IsTrue(cache.TryBeginLoad("B"));
        cache.Record("B", null);
        cache.EndLoad("B");
        clock.Advance(14_999);
        Assert.IsFalse(cache.TryBeginLoad("B"));
        clock.Advance(1);
        Assert.IsTrue(cache.TryBeginLoad("B"));
    }

    [STATestMethod]
    public void LateArtworkCannotReplaceANewerTrackOrPlaybackPosition_Bug111()
    {
        var state = new ProviderSnapshotState();
        var cache = new ProviderArtworkCache();
        var first = MediaSnapshot.Disconnected with { IsConnected = true, Title = "A", Position = 12 };
        var second = first with { Title = "B", Position = 2 };
        var image = new DrawingImage();

        Assert.IsTrue(state.TryCommit(null));
        Assert.IsFalse(state.TryCommit(null));
        Assert.IsTrue(state.TryCommit(first));
        Assert.IsTrue(cache.TryBeginLoad("A"));

        // The callback has validated A. The poll publishes B before the callback can commit.
        var captured = state.Current!;
        Assert.IsTrue(state.TryCommit(second));
        Assert.IsTrue(cache.Record("A", image));
        Assert.IsFalse(state.TryCommit(captured with { Artwork = image }, captured));
        cache.EndLoad("A");
        Assert.AreSame(second, state.Current);
        Assert.IsNull(state.Current!.Artwork);
        Assert.IsNull(cache.Get("B"));
        Assert.AreSame(image, cache.Get("A"));

        // A later poll for the same song must not roll back to the old position either.
        var advanced = second with { Position = 44 };
        Assert.IsTrue(state.TryCommit(advanced));
        Assert.IsFalse(state.TryCommit(second with { Artwork = image }, second));
        Assert.IsTrue(state.TryCommit(advanced with { Artwork = image }, advanced));
        Assert.AreEqual(44d, state.Current!.Position);
        Assert.AreSame(image, state.Current.Artwork);
    }

    [TestMethod]
    public void AllPollingProvidersCaptureBeforeValidationAndCommitConditionally_Bug111()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "src", "AFMediaBar.slnx")))
            root = root.Parent;
        Assert.IsNotNull(root);
        var directory = Path.Combine(root.FullName, "src", "AFMediaBar", "Classes", "Services", "Media");
        foreach (var provider in new[] { "AimpMediaProvider", "BodianMusicMediaProvider", "FoobarBeefwebProvider",
                     "KuwoMusicMediaProvider", "LxMusicMediaProvider", "NetEaseMediaProvider" })
        {
            var source = File.ReadAllText(Path.Combine(directory, provider + ".cs"));
            var start = source.IndexOf("private async Task LoadArtworkAsync(", StringComparison.Ordinal);
            var capture = source.IndexOf("var current = _snapshots.Current;", start, StringComparison.Ordinal);
            var validate = source.IndexOf("version == _version", start, StringComparison.Ordinal);
            var end = source.IndexOf("_artworkCache.EndLoad(", start, StringComparison.Ordinal);
            Assert.IsTrue(start < capture && capture < validate && validate < end, provider);
            var callback = source[start..end];
            StringAssert.Contains(callback, "}, current);", provider);
            StringAssert.Contains(source, "_snapshots.TryCommit(snapshot, expected)", provider);
            Assert.IsFalse(callback.Contains("SignalWake(", StringComparison.Ordinal), provider);
        }
    }

    [STATestMethod]
    public void PruningKeepsOnlyTheStillActiveInFlightRequest_Bug111()
    {
        var cache = new ProviderArtworkCache();
        Assert.IsTrue(cache.TryBeginLoad("A"));
        Assert.IsTrue(cache.TryBeginLoad("B"));
        cache.TrimToActive("B");
        Assert.IsFalse(cache.Record("A", null));
        Assert.IsTrue(cache.Record("B", new DrawingImage()));
        cache.EndLoad("A");
        cache.EndLoad("B");
        Assert.AreEqual(1, cache.Count);
        Assert.IsNotNull(cache.Get("B"));
        Assert.IsTrue(cache.TryBeginLoad("A"), "An obsolete miss must not postpone a new request.");
        cache.EndLoad("A");
    }

    [STATestMethod]
    public void IdlePruningKeepsOnlyActiveEntryAndDoesNotForgetAnInFlightRequest()
    {
        var cache = new ProviderArtworkCache();
        for (int i = 0; i < 6; i++)
            cache.Record(i.ToString(), new DrawingImage());
        Assert.AreEqual(4, cache.Count);
        Assert.IsNull(cache.Get("1"));
        cache.TrimToActive("3");
        Assert.AreEqual(1, cache.Count);
        Assert.IsNotNull(cache.Get("3"));
        Assert.IsNull(cache.Get("5"));

        Assert.IsTrue(cache.TryBeginLoad("pending"));
        cache.Clear();
        Assert.AreEqual(0, cache.Count);
        Assert.IsFalse(cache.TryBeginLoad("pending"));
        cache.Record("pending", new DrawingImage());
        Assert.AreEqual(0, cache.Count, "BUG-111: an image finishing after DisplayOff cannot repopulate the cleared cache.");
        cache.EndLoad("pending");
        Assert.IsTrue(cache.TryBeginLoad("pending"));
    }
}
