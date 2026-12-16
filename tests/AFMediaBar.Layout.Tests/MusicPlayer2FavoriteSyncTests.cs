using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.QQMusic;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class MusicPlayer2FavoriteSyncTests
{
    private static readonly MediaSnapshot Track = MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = "MusicPlayer2.exe", SourceName = "MusicPlayer2",
        Title = "Song", Artist = "Artist", Duration = 200
    };

    [TestMethod]
    public async Task Bug498_OnlyFavoriteFileChangesTriggerReadsAndCancellationReleasesDirectory()
    {
        var root = Directory.CreateTempSubdirectory("melos-498-");
        using var cancel = new CancellationTokenSource();
        var path = Path.Combine(root.FullName, "favourite.playlist");
        var other = Path.Combine(root.FullName, "another.playlist");
        int reads = 0;
        bool? liked = null;
        var watch = MusicPlayer2ClientControls.WatchFavoritePlaylistAsync(path, () =>
        {
            liked = File.Exists(path) && MusicPlayer2ClientControls.IsTrackInPlaylist(File.ReadAllLines(path), Track);
            Interlocked.Increment(ref reads);
        }, cancel.Token);
        try
        {
            Assert.AreEqual(1, reads);
            File.WriteAllText(other, @"D:\Music\Artist - Song.mp3");
            await Task.Delay(350);
            Assert.AreEqual(1, reads);
            File.Move(other, path);
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 2, 3000));
            Assert.AreEqual(true, liked);
            File.WriteAllText(path, @"D:\Music\Artist - Other.mp3");
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 3, 3000));
            Assert.AreEqual(false, liked);
            File.WriteAllText(path, @"D:\Music\Artist - Song.mp3");
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 4, 3000));
            Assert.AreEqual(true, liked);
            File.Delete(path);
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 5, 3000));
            Assert.AreEqual(false, liked);
        }
        finally
        {
            cancel.Cancel();
            try { await watch.WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (OperationCanceledException) when (watch.IsCanceled) { }
            root.Delete(true);
        }
    }

    [TestMethod]
    public async Task Bug498_LockedPlaylistIsNotAnEmptyLibrary()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "Song.mp3");
            Task<string[]> read;
            using (var writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                read = MusicPlayer2ClientControls.ReadPlaylistLinesAsync(path, default);
                Assert.IsFalse(read.IsCompleted);
            }
            CollectionAssert.AreEqual(new[] { "Song.mp3" }, await read);
        }
        finally { File.Delete(path); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Bug498_ChangesDuringReadOrWriteAreCoalescedAndNeverToggle(bool userToggle)
    {
        var original = SettingsManager.Current;
        var first = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            SettingsManager.Current = new AppSettings();
            var session = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
            using var service = new QQMusicFavoriteService(session, Dispatcher.CurrentDispatcher);
            void Set(string name, object value) => typeof(QQMusicFavoriteService)
                .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(service, value);
            void Select(MediaSnapshot track) => typeof(MediaSessionService)
                .GetProperty(nameof(session.CurrentSnapshot))!.SetValue(session, track);
            Select(Track);
            using var source = new CancellationTokenSource();
            var token = source.Token;
            int calls = 0, writes = 0;
            Set("_state", new QQMusicFavoriteState(QQMusicFavoritePhase.Ready, Liked: false));
            Set("_clientTrack", Track);
            Set("_resolveCts", source);
            Set("_resolvedTrackKey", QQMusicFavoriteService.BuildClientFavoriteResolveKey(Track, false, false));
            Set("_nextClientRead", long.MaxValue);
            Set("_applyPlayerFavorite", new ApplyPlayerFavorite((_, target, _) =>
            {
                if (target.HasValue) Interlocked.Increment(ref writes);
                return Interlocked.Increment(ref calls) == 1 ? first.Task : Task.FromResult<bool?>(true);
            }));
            if (userToggle) await service.ToggleLikeAsync();
            else service.OnMusicPlayer2PlaylistChanged(token);
            for (int i = 0; i < 10; i++) service.OnMusicPlayer2PlaylistChanged(token);
            first.SetResult(false);
            Assert.IsTrue(SpinWait.SpinUntil(() => service.CurrentState.Liked == true, 3000));
            Assert.AreEqual(2, calls);
            Assert.AreEqual(userToggle ? 1 : 0, writes);

            Select(Track with { Title = "Next" });
            service.OnMusicPlayer2PlaylistChanged(token);
            Select(Track);
            service.Prune(MemoryPruneLevel.DisplayOff);
            Assert.IsTrue(token.IsCancellationRequested);
            Assert.AreEqual(QQMusicFavoritePhase.Disabled, service.CurrentState.Phase);
            service.OnMusicPlayer2PlaylistChanged(token);
            service.ResetAndRefresh();
            Assert.AreEqual(QQMusicFavoritePhase.Disabled, service.CurrentState.Phase);
            Assert.AreEqual(2, calls);
            SettingsManager.Current.QQMusicFavorite = new(false, null);
            service.Prune(MemoryPruneLevel.None);
            Assert.AreEqual(QQMusicFavoritePhase.Disabled, service.CurrentState.Phase);
        }
        finally
        {
            first.TrySetCanceled();
            SettingsManager.Current = original;
        }
    }
}
