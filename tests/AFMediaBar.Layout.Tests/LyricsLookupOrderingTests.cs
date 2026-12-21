using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Pages;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 验证歌词页分享取词的先后次序、取消隔离、换歌/改链接/离页重进与按钮可恢复性。
/// Verifies share-link lyric lookup ordering, cancellation isolation, track switching, link editing,
/// page unload/re-entry, and button recoverability on <see cref="LyricsPage"/> and <see cref="ShareLookupCancellationScope"/>.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LyricsLookupOrderingTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string SyntheticSodaLinkA = "https://music.douyin.com/qishui/share/track?track_id=100000000001";
    private const string SyntheticSodaLinkB = "https://music.douyin.com/qishui/share/track?track_id=100000000002";
    private const string SyntheticKugouLinkA = "https://www.kugou.com/song/#hash=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static readonly MediaSnapshot TrackA = MediaSnapshot.Disconnected with
    {
        IsConnected = true,
        SourceId = "SodaMusic.exe",
        Title = "Synthetic Track A",
        Artist = "Synthetic Artist A",
        ArtistCredits = ["Synthetic Artist A"],
        Duration = 180
    };

    private static readonly MediaSnapshot TrackB = MediaSnapshot.Disconnected with
    {
        IsConnected = true,
        SourceId = "SodaMusic.exe",
        Title = "Synthetic Track B",
        Artist = "Synthetic Artist B",
        ArtistCredits = ["Synthetic Artist B"],
        Duration = 210
    };

    private static readonly MediaSnapshot KugouTrackA = MediaSnapshot.Disconnected with
    {
        IsConnected = true,
        SourceId = "kgmusic.exe",
        Title = "Synthetic Track A",
        Artist = "Synthetic Artist A",
        Duration = 190
    };

    private static LyricsResult MakeLyrics(string marker) =>
        new(marker, new LyricDocument([new LyricLine(0, 5, marker), new LyricLine(5, 10, marker + "-2")],
            LyricsSyncType.LineSynced, marker));

    // Keep the actual page event handlers, input controls and playback generation. Replace only network I/O.
    private sealed class OfflinePage(LyricsViewModel model, MediaSessionService media, LyricsService lyrics)
        : LyricsPage(model, media, lyrics)
    {
        internal Func<MediaSnapshot, string, CancellationToken, Task<LyricsResult?>>? Fetch { get; set; }

        internal override Task<LyricsResult?> FetchShareLyricsAsync(
            MediaSnapshot before, string input, bool soda, bool kuwo, CancellationToken token) =>
            Fetch is { } fetch ? fetch(before, input, token) : base.FetchShareLyricsAsync(before, input, soda, kuwo, token);
    }

    private static Type DeclaringType(object target) => target is LyricsPage ? typeof(LyricsPage) : target.GetType();

    private static T Shell<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void SetField(object target, string name, object? value) =>
        DeclaringType(target).GetField(name, PrivateInstance)!.SetValue(target, value);

    private static object? GetField(object target, string name) =>
        DeclaringType(target).GetField(name, PrivateInstance)!.GetValue(target);

    private static object? InvokeMethod(object target, string name, params object?[] args) =>
        DeclaringType(target).GetMethod(name, PrivateInstance)!.Invoke(target, args);

    private static void DrainDispatcher() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);

    private sealed class SyntheticLookupInvocation(
        MediaSnapshot snapshot,
        string input,
        CancellationToken token,
        TaskCompletionSource<LyricsResult?> completion)
    {
        public MediaSnapshot Snapshot { get; } = snapshot;
        public string Input { get; } = input;
        public CancellationToken Token { get; } = token;
        public TaskCompletionSource<LyricsResult?> Completion { get; } = completion;
    }

    private sealed class OfflineLyricsPageHarness : IDisposable
    {
        private readonly SynchronizationContext? _originalSyncContext;
        private readonly Dispatcher _dispatcher;

        public OfflinePage Page { get; }
        public MediaSessionService Media { get; }
        public SharedLyricsPlayback Shared { get; }
        public ShareLookupCancellationScope Scope { get; }
        public List<SyntheticLookupInvocation> Invocations { get; } = [];
        public List<Exception> UnhandledExceptions { get; } = [];

        public OfflineLyricsPageHarness()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _originalSyncContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_dispatcher));
            _dispatcher.UnhandledException += OnDispatcherUnhandledException;

            Shared = new SharedLyricsPlayback();
            Media = Shell<MediaSessionService>();
            SetField(Media, "_publishGate", new object());
            SetField(Media, "_sharedLyrics", Shared);
            SetField(Media, "_lastResolvedSnapshot", MediaSnapshot.Disconnected);
            SetField(Media, "_lastSnapshot", MediaSnapshot.Disconnected);
            SetField(Media, "_dispatcher", _dispatcher);
            SetField(Media, "_sourceProviders", Array.Empty<IMediaSourceProvider>());
            SetField(Media, "_appleSnapshotTimer", new DispatcherTimer());
            SetField(Media, "_kugouTimelineTimer", new DispatcherTimer());
            SetField(Media, "_foobarTimelineTimer", new DispatcherTimer());
            SetField(Media, "_seekRequests", new MediaSeekCoordinator());

            Scope = new ShareLookupCancellationScope();
            Page = Shell<OfflinePage>();
            SongLyricsChoiceTests.AttachChoiceControls(Page);
            SetField(Page, "_mediaSessionService", Media);
            SetField(Page, "_lyricsService", new LyricsService());
            SetField(Page, "_shareLookupScope", Scope);

            Page.SystemAnimationWarningCard = new Border();
            Page.SystemAnimationWarningText = new TextBlock();
            Page.OpenVisualEffectsSettingsButton = new Wpf.Ui.Controls.Button();
            Page.SodaShareLink = new TextBox();
            Page.SodaShareButton = new Wpf.Ui.Controls.Button();
            Page.SodaShareStatus = new TextBlock();

            foreach (var suffix in new[] { "BadLink", "NeedPlayer", "NeedDuration", "Loading", "NoLyrics", "Retry", "Applied", "Mismatch" })
                Page.SodaShareStatus.Resources["Loc.Lyrics.SodaShare." + suffix] = suffix;

            Page.SodaShareLink.TextChanged += (s, e) => InvokeMethod(Page, "SodaShareLink_TextChanged", s, e);
            Page.SodaShareButton.Click += (s, e) => InvokeMethod(Page, "SodaShareButton_Click", s, e);

            Page.Fetch = (snapshot, input, token) =>
            {
                var tcs = new TaskCompletionSource<LyricsResult?>();
                Invocations.Add(new SyntheticLookupInvocation(snapshot, input, token, tcs));
                return tcs.Task;
            };
        }

        public void Publish(MediaSnapshot snapshot) => InvokeMethod(Media, "PublishDisplay", snapshot);
        public void LoadPage() => InvokeMethod(Page, "OnPageLoaded", new StackPanel(), new RoutedEventArgs());
        public void UnloadPage() => InvokeMethod(Page, "OnPageUnloaded", new StackPanel(), new RoutedEventArgs());
        public void ClickLookup() => Page.SodaShareButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        public Task ExecuteLookupDirectly() => (Task)InvokeMethod(Page, "ExecuteShareLookupAsync")!;

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            UnhandledExceptions.Add(e.Exception);
            e.Handled = true;
        }

        public void Dispose()
        {
            try
            {
                UnloadPage();
                DrainDispatcher();
            }
            finally
            {
                _dispatcher.UnhandledException -= OnDispatcherUnhandledException;
                SynchronizationContext.SetSynchronizationContext(_originalSyncContext);
                Scope.Dispose();
            }
        }
    }

    private sealed class DummyPresentationSource : PresentationSource
    {
        public override Visual RootVisual { get; set; } = new DrawingVisual();
        public override bool IsDisposed => false;
        protected override CompositionTarget? GetCompositionTargetCore() => null;
    }

    // --- Layer 1: ShareLookupCancellationScope deterministic ordering & callback resilience ---

    [TestMethod]
    public void Scope_BeginNext_ThrowingCallbackOnPrevious_StillStartsNextAndInvalidatesPrevious()
    {
        using var scope = new ShareLookupCancellationScope();
        var (tokenA, seqA) = scope.BeginNext();
        using var registration = tokenA.Register(() => throw new InvalidOperationException("synthetic callback fault"));

        var (tokenB, seqB) = scope.BeginNext();

        Assert.IsTrue(tokenA.IsCancellationRequested);
        Assert.IsFalse(scope.IsCurrent(seqA));
        Assert.IsFalse(tokenB.IsCancellationRequested);
        Assert.IsTrue(scope.IsCurrent(seqB));
        scope.Complete(seqB);
    }

    [TestMethod]
    public void Scope_CancelAll_ThrowingCallbackOnActive_StillInvalidatesSequence()
    {
        using var scope = new ShareLookupCancellationScope();
        var (tokenA, seqA) = scope.BeginNext();
        using var registration = tokenA.Register(() => throw new InvalidOperationException("synthetic callback fault"));

        scope.CancelAll();

        Assert.IsTrue(tokenA.IsCancellationRequested);
        Assert.IsFalse(scope.IsCurrent(seqA));
    }

    [TestMethod]
    public void Scope_BeginNext_CancelAllDuringReplacement_InvalidatesAllOutstandingWork()
    {
        using var scope = new ShareLookupCancellationScope();
        var (tokenA, seqA) = scope.BeginNext();
        using var registration = tokenA.Register(() => scope.CancelAll());

        var (tokenB, seqB) = scope.BeginNext();

        Assert.IsTrue(tokenA.IsCancellationRequested);
        Assert.IsFalse(scope.IsCurrent(seqA));
        Assert.IsTrue(tokenB.IsCancellationRequested, "Clearing input during replacement must invalidate the in-flight submit.");
        Assert.IsFalse(scope.IsCurrent(seqB));
        scope.Complete(seqB);
    }

    [TestMethod]
    public void Scope_OutOfOrderCompleteOnStaleSequence_DoesNotInvalidateCurrentRequest()
    {
        using var scope = new ShareLookupCancellationScope();
        var (tokenA, seqA) = scope.BeginNext();
        var (tokenB, seqB) = scope.BeginNext();

        scope.Complete(seqA);

        Assert.IsTrue(tokenA.IsCancellationRequested);
        Assert.IsFalse(scope.IsCurrent(seqA));
        Assert.IsFalse(tokenB.IsCancellationRequested);
        Assert.IsTrue(scope.IsCurrent(seqB));

        scope.CancelAll();
        Assert.IsTrue(tokenB.IsCancellationRequested);
        Assert.IsFalse(scope.IsCurrent(seqB));
    }

    private static void CompleteComparison(Task operation)
    {
        Assert.IsTrue(SpinWait.SpinUntil(() =>
        {
            DrainDispatcher();
            return operation.IsCompleted;
        }, TimeSpan.FromSeconds(5)), "Comparison did not settle");
        operation.GetAwaiter().GetResult();
    }

    [STATestMethod]
    public void ChoosingAnotherSourceSurvivesClockRefinementAndRestoresTheOriginalWithoutLeavingAPreference()
    {
        const string name = LyricsSourceCatalog.QQMusic;
        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsSource = new([name]) });
            using var host = new OfflineLyricsPageHarness();
            var alternative = MakeLyrics(name) with { TimingKey = name + ":mid:fixture" };
            var provider = new SongLyricsChoiceTests.Provider(name, _ => Task.FromResult<LyricsResult?>(alternative));
            SetField(host.Page, "_lyricsService", new LyricsService(provider));
            var song = TrackA with { SourceId = "Spotify.exe", Lyrics = MakeLyrics("original") };
            SetField(host.Media, "_lastResolvedSnapshot", song);
            host.Publish(song);
            host.LoadPage();
            Assert.AreEqual(0, provider.Calls);
            CompleteComparison((Task)InvokeMethod(host.Page, "CompareLyricsAsync")!);
            Assert.AreEqual(1, host.Page.ChoiceList.Items.Count);
            var pick = new Button { DataContext = host.Page.ChoiceList.Items[0] };
            song = song with { LyricsAlbum = "Late album" };
            SetField(host.Media, "_lastResolvedSnapshot", song);
            host.Publish(song);
            InvokeMethod(host.Page, "SelectLyrics_Click", pick, new RoutedEventArgs());
            Assert.AreSame(alternative, host.Media.CurrentSnapshot!.Lyrics);
            Assert.IsNotNull(SongLyricsChoice.Find(SettingsManager.Current, SongLyricsChoice.Request(song)));
            Assert.AreEqual(Visibility.Visible, host.Page.RestoreLyricsButton.Visibility);
            host.Publish(song with { Duration = song.Duration + 0.8 });
            InvokeMethod(host.Page, "RestoreLyrics_Click", host.Page.RestoreLyricsButton, new RoutedEventArgs());
            Assert.AreSame(song.Lyrics, host.Media.CurrentSnapshot!.Lyrics);
            Assert.AreEqual(0, SettingsManager.Current.SongLyricsChoices.Count);
            Assert.AreEqual(Visibility.Collapsed, host.Page.RestoreLyricsButton.Visibility);
            Assert.AreEqual(0, host.UnhandledExceptions.Count);
        }
        finally { SettingsManager.Replace(previous); }
    }

    [STATestMethod]
    [DataRow("track")]
    [DataRow("close")]
    [DataRow("unload")]
    [DataRow("disable")]
    [DataRow("newer")]
    public void LateComparisonCannotReplaceAnotherTrackOrClosedPanel(string interruption)
    {
        const string name = LyricsSourceCatalog.QQMusic;
        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsSource = new([name]) });
            using var host = new OfflineLyricsPageHarness();
            var pending = new TaskCompletionSource<LyricsResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var provider = new SongLyricsChoiceTests.Provider(name, _ => pending.Task);
            SetField(host.Page, "_lyricsService", new LyricsService(provider));
            host.Publish(TrackA);
            host.LoadPage();
            var lookup = (Task)InvokeMethod(host.Page, "CompareLyricsAsync")!;
            Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref provider.Calls) > 0, 3000));
            switch (interruption)
            {
                case "track": host.Publish(TrackB); break;
                case "close": CompleteComparison((Task)InvokeMethod(host.Page, "CompareLyricsAsync")!); break;
                case "unload": host.UnloadPage(); break;
                case "disable": SettingsManager.Current.LyricsSource = new([]); break;
                case "newer": host.Shared.Capture(); break;
            }
            pending.SetResult(MakeLyrics(name));
            CompleteComparison(lookup);
            Assert.AreEqual(0, host.Page.ChoiceList.Items.Count);
            Assert.AreEqual(Visibility.Collapsed, host.Page.ChoicePanel.Visibility);
            Assert.IsNull(host.Shared.ActiveChoice);
            Assert.AreEqual(0, host.UnhandledExceptions.Count);
        }
        finally { SettingsManager.Replace(previous); }
    }

    [STATestMethod]
    public void Bug618_LocalHeaderAndPlayerDefaultStayIndependentAcrossSeekAndRefresh()
    {
        const string source = "MusicPlayer2.exe";
        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings());
            using var host = new OfflineLyricsPageHarness();
            var player = LyricTimingPolicy.CreatePlayerKey(source);
            var document = LyricsTextParser.Parse("[offset:-1200]\n[00:15.00]First\n[00:22.00]Second", filterInfoLines: false);
            var raw = new LyricsResult("LocalEmbedded", document) { TimingKey = "LocalEmbedded:file:fixture" };
            var song = TrackA with { SourceId = source, SourceName = "MusicPlayer2", Lyrics = raw };
            SettingsManager.SetPlayerLyricTimingOffset(player, 3);
            host.Publish(song);
            var displayed = host.Media.CurrentSnapshot!.Lyrics!;
            Assert.AreEqual(15.9, displayed.Document.Lines[0].Start, 0.000001);
            foreach (double position in new[] { 1, 22, 115, 0, 16, 45 })
            {
                host.Publish(song with { Position = position });
                Assert.AreSame(displayed, host.Media.CurrentSnapshot!.Lyrics);
                Assert.AreSame(raw, host.Shared.CurrentLyrics);
            }
            LyricTimingPolicy.ApplyTrackEffectiveOffset(raw.TimingKey, player, -2);
            host.Publish(song);
            Assert.AreEqual(16.4, host.Media.CurrentSnapshot!.Lyrics!.Document.Lines[0].Start, 0.000001);
            LyricTimingPolicy.ApplyTrackEffectiveOffset(raw.TimingKey, player, 0);
            host.Publish(song);
            Assert.AreSame(raw, host.Media.CurrentSnapshot!.Lyrics);
            Assert.AreEqual(16.2, document.Lines[0].Start, 0.000001);
        }
        finally
        {
            SettingsManager.Replace(previous);
        }
    }

    // --- Layer 2: Real LyricsPage STA UI async ordering tests with TaskCompletionSource ---

    [STATestMethod]
    public void LyricsPage_BFinishesBeforeLateASuccess_PreservesBLyricsStatusAndButton()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        // Start A, then start B (via rapid second click).
        host.ClickLookup();
        Assert.AreEqual(1, host.Invocations.Count);
        Assert.AreEqual("Loading", host.Page.SodaShareStatus.Text);

        host.ClickLookup();
        Assert.AreEqual(2, host.Invocations.Count);
        var reqA = host.Invocations[0];
        var reqB = host.Invocations[1];
        Assert.IsTrue(reqA.Token.IsCancellationRequested, "Starting B must cancel A.");
        Assert.IsFalse(reqB.Token.IsCancellationRequested);

        // B completes FIRST with lyricsB.
        var lyricsA = MakeLyrics("stale-A");
        var lyricsB = MakeLyrics("fresh-B");
        reqB.Completion.SetResult(lyricsB);
        DrainDispatcher();

        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics);
        Assert.IsTrue(host.Media.HasActiveSharedLyrics);

        // A resolves LATE ignoring cancellation: must NOT overwrite lyricsB or status.
        reqA.Completion.SetResult(lyricsA);
        DrainDispatcher();

        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    [STATestMethod]
    public void LyricsPage_BFinishesBeforeLateAFailure_NeverOverwritesBOrCrashesDispatcher()
    {
        foreach (var faultKind in new[]
                 {
                     "OperationCanceledException",
                     "HttpRequestException",
                     "IOException",
                     "InvalidOperationException"
                 })
        {
            using var host = new OfflineLyricsPageHarness();
            host.Publish(TrackA);
            host.LoadPage();
            host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

            // Start A, then B; B succeeds with lyricsB.
            host.ClickLookup();
            host.ClickLookup();
            var reqA = host.Invocations[0];
            var reqB = host.Invocations[1];

            var lyricsB = MakeLyrics("fresh-B-" + faultKind);
            reqB.Completion.SetResult(lyricsB);
            DrainDispatcher();
            Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text, faultKind);
            Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics, faultKind);

            // Stale A throws late: must NOT overwrite Applied status, lyricsB, or crash async void click handler.
            reqA.Completion.SetException(CreateFault(faultKind));
            DrainDispatcher();

            Assert.AreEqual(0, host.UnhandledExceptions.Count, $"Stale {faultKind} must never escape async void click handler.");
            Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text, faultKind);
            Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics, faultKind);
            Assert.IsTrue(host.Page.SodaShareButton.IsEnabled, faultKind);

            // Also verify B ending in BadLink error is never overwritten by a late failing A.
            host.ClickLookup();
            var reqA2 = host.Invocations[2];
            host.Page.SodaShareLink.Text = "invalid-link";
            host.ClickLookup();
            Assert.AreEqual("BadLink", host.Page.SodaShareStatus.Text, faultKind);

            reqA2.Completion.SetException(CreateFault(faultKind));
            DrainDispatcher();

            Assert.AreEqual(0, host.UnhandledExceptions.Count, faultKind);
            Assert.AreEqual("BadLink", host.Page.SodaShareStatus.Text, faultKind);
            Assert.IsTrue(host.Page.SodaShareButton.IsEnabled, faultKind);
        }
    }

    [STATestMethod]
    public void LyricsPage_LinkEditedAndRestoredWhileInFlight_InvalidatesStaleAAndAllowsNewLookup()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        host.ClickLookup();
        var reqA = host.Invocations[0];
        Assert.AreEqual("Loading", host.Page.SodaShareStatus.Text);

        // Edit link to B and then back to the exact same link A: must cancel A and clear status.
        host.Page.SodaShareLink.Text = SyntheticSodaLinkB;
        Assert.IsTrue(reqA.Token.IsCancellationRequested);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);

        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);

        // Late A resolves with lyrics without resubmission: must NOT apply or set status.
        reqA.Completion.SetResult(MakeLyrics("stale-A"));
        DrainDispatcher();

        Assert.IsNull(host.Media.CurrentSnapshot?.Lyrics);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);

        // Resubmitting starts fresh B, which completes and applies cleanly.
        host.ClickLookup();
        var reqB = host.Invocations[1];
        Assert.IsFalse(reqB.Token.IsCancellationRequested);
        var lyricsB = MakeLyrics("resubmitted-B");
        reqB.Completion.SetResult(lyricsB);
        DrainDispatcher();

        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    [STATestMethod]
    public void LyricsPage_TrackSwitchWhileInFlight_ImmediatelyCancelsAAndBlocksLateSuccessOrError()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        host.ClickLookup();
        var reqA = host.Invocations[0];
        Assert.AreEqual("Loading", host.Page.SodaShareStatus.Text);

        // Ordinary playback ticks on the SAME song (position, play state, duration within +-2s) must NOT cancel A.
        host.Publish(TrackA with { Position = 24, IsPlaying = true, Duration = 181.5 });
        Assert.IsFalse(reqA.Token.IsCancellationRequested);
        Assert.AreEqual("Loading", host.Page.SodaShareStatus.Text);

        // Switching to Track B MUST immediately cancel A and show Mismatch.
        host.Publish(TrackB);
        Assert.IsTrue(reqA.Token.IsCancellationRequested,
            "Switching tracks while a share lookup is in flight must immediately cancel the stale lookup.");
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);

        // Late A resolving with lyrics or error must NOT apply to Track B or overwrite Mismatch with NoLyrics.
        reqA.Completion.SetResult(MakeLyrics("stale-track-A"));
        DrainDispatcher();
        Assert.IsNull(host.Media.CurrentSnapshot?.Lyrics);
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);

        // Repeat where stale A fails with HttpRequestException after track switch: Mismatch must NOT become NoLyrics.
        host.Publish(TrackA);
        host.ClickLookup();
        var reqA2 = host.Invocations[1];
        host.Publish(TrackB);
        Assert.IsTrue(reqA2.Token.IsCancellationRequested);
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);

        reqA2.Completion.SetException(new HttpRequestException("synthetic late network error"));
        DrainDispatcher();
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);
        Assert.IsNull(host.Media.CurrentSnapshot?.Lyrics);

        // Track switch A -> B -> A while lookup is in flight must NOT revive stale A, and a fresh click on A succeeds.
        host.Publish(TrackA);
        host.ClickLookup();
        var reqA3 = host.Invocations[2];
        host.Publish(TrackB);
        host.Publish(TrackA);
        Assert.IsTrue(reqA3.Token.IsCancellationRequested);
        Assert.AreEqual("", host.Page.SodaShareStatus.Text, "On returning to A the old link is usable again.");
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        reqA3.Completion.SetResult(MakeLyrics("revived-stale-A"));
        DrainDispatcher();
        Assert.IsNull(host.Media.CurrentSnapshot?.Lyrics);
        Assert.AreEqual("", host.Page.SodaShareStatus.Text, "The cancelled A must not publish a late result.");

        host.ClickLookup();
        var reqFreshA = host.Invocations[3];
        var freshLyrics = MakeLyrics("fresh-track-A");
        reqFreshA.Completion.SetResult(freshLyrics);
        DrainDispatcher();
        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(freshLyrics, host.Media.CurrentSnapshot?.Lyrics);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    [STATestMethod]
    public void LyricsPage_UnloadAndReenterWhileInFlight_RejectsStaleAAndAllowsNewLookup()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        // Start A, then leave page.
        host.ClickLookup();
        var reqA = host.Invocations[0];
        Assert.AreEqual("Loading", host.Page.SodaShareStatus.Text);

        host.UnloadPage();
        Assert.IsTrue(reqA.Token.IsCancellationRequested);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);
        Assert.IsNull(GetField(host.Media, "SnapshotChanged"), "Unloading must detach SnapshotChanged.");

        // Stray trigger while unloaded must be ignored and never leave Loading stuck.
        var ignoredTask = host.ExecuteLookupDirectly();
        Assert.IsTrue(ignoredTask.IsCompletedSuccessfully);
        Assert.AreEqual(1, host.Invocations.Count);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);

        // Re-enter the page before stale A finishes.
        host.LoadPage();
        Assert.IsNotNull(GetField(host.Media, "SnapshotChanged"), "Re-entering must re-attach SnapshotChanged.");

        // Stale A resolves AFTER re-entry (when _isUnloaded is false again): must still be rejected.
        reqA.Completion.SetResult(MakeLyrics("stale-before-unload"));
        DrainDispatcher();
        Assert.IsNull(host.Media.CurrentSnapshot?.Lyrics);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);

        // Fresh lookup B after re-entry completes normally and button stays enabled.
        host.ClickLookup();
        var reqB = host.Invocations[1];
        Assert.IsFalse(reqB.Token.IsCancellationRequested);
        var lyricsB = MakeLyrics("after-reenter-B");
        reqB.Completion.SetResult(lyricsB);
        DrainDispatcher();

        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    [STATestMethod]
    public void LyricsPage_OnPageUnloaded_StillClearsStatusAndDetachesListenersWhenCallbackThrows()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        host.ClickLookup();
        var reqA = host.Invocations[0];
        using var registration = reqA.Token.Register(() => throw new InvalidOperationException("synthetic unload callback fault"));

        host.UnloadPage();

        Assert.IsTrue(reqA.Token.IsCancellationRequested);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);
        Assert.IsNull(GetField(host.Media, "SnapshotChanged"));
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    [STATestMethod]
    public void LyricsPage_ManualCancelByClearingLinkOrReset_InvalidatesInFlightAndKeepsButtonRecoverable()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        host.ClickLookup();
        var reqA = host.Invocations[0];
        Assert.AreEqual("Loading", host.Page.SodaShareStatus.Text);

        // Manual cancel via clearing the input box.
        host.Page.SodaShareLink.Text = string.Empty;
        Assert.IsTrue(reqA.Token.IsCancellationRequested);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);

        reqA.Completion.SetException(new HttpRequestException("synthetic late cancel failure"));
        DrainDispatcher();
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);

        // User re-enters a valid link and triggers again: lookup B succeeds cleanly.
        host.Page.SodaShareLink.Text = SyntheticSodaLinkB;
        host.ClickLookup();
        var reqB = host.Invocations[1];
        var lyricsB = MakeLyrics("recovered-B");
        reqB.Completion.SetResult(lyricsB);
        DrainDispatcher();

        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsB, host.Media.CurrentSnapshot?.Lyrics);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    [STATestMethod]
    public void LyricsPage_RapidRepeatedStartsAndEnterKey_OnlyFinalRequestWinsAndUnexpectedCurrentFaultRecovers()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;

        // Rapid triple-start (A -> B -> C).
        host.ClickLookup();
        host.ClickLookup();
        host.ClickLookup();
        Assert.AreEqual(3, host.Invocations.Count);
        var reqA = host.Invocations[0];
        var reqB = host.Invocations[1];
        var reqC = host.Invocations[2];
        Assert.IsTrue(reqA.Token.IsCancellationRequested);
        Assert.IsTrue(reqB.Token.IsCancellationRequested);
        Assert.IsFalse(reqC.Token.IsCancellationRequested);

        // C finishes first; A then throws and B resolves with stale lyrics.
        var lyricsC = MakeLyrics("winner-C");
        reqC.Completion.SetResult(lyricsC);
        DrainDispatcher();
        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsC, host.Media.CurrentSnapshot?.Lyrics);

        reqA.Completion.SetException(new InvalidOperationException("synthetic late fault"));
        reqB.Completion.SetResult(MakeLyrics("stale-B"));
        DrainDispatcher();
        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsC, host.Media.CurrentSnapshot?.Lyrics);

        // Enter key triggers a new lookup cleanly; an unexpected failure offers another attempt and keeps the active lyrics.
        var keyArgs = new KeyEventArgs(Keyboard.PrimaryDevice, new DummyPresentationSource(), 0, Key.Enter)
        {
            RoutedEvent = Keyboard.KeyDownEvent
        };
        InvokeMethod(host.Page, "SodaShareLink_KeyDown", host.Page.SodaShareLink, keyArgs);
        Assert.IsTrue(keyArgs.Handled);
        Assert.AreEqual(4, host.Invocations.Count);

        host.Invocations[3].Completion.SetException(new InvalidOperationException("synthetic unexpected provider fault"));
        DrainDispatcher();

        Assert.AreEqual(0, host.UnhandledExceptions.Count);
        Assert.AreEqual("Retry", host.Page.SodaShareStatus.Text);
        Assert.AreSame(lyricsC, host.Media.CurrentSnapshot?.Lyrics, "A failed retry must preserve previously applied lyrics.");
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);

        // Pre-flight checks with default production fetcher (no providers) also recover and keep button enabled.
        host.Page.Fetch = null;
        host.Shared.Observe(KugouTrackA);
        host.Page.SodaShareLink.Text = SyntheticKugouLinkA;
        host.ClickLookup();
        DrainDispatcher();
        Assert.AreEqual("NoLyrics", host.Page.SodaShareStatus.Text);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
    }

    [STATestMethod]
    public void Bug382_RetryUsesTheSameButtonAndExpiresOnEditOrTrackChange()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        var button = host.Page.SodaShareButton;
        button.Resources["Loc.Lyrics.SodaShare.Action"] = "Get lyrics";
        button.Resources["Loc.Lyrics.SodaShare.RetryAction"] = "Try again";
        button.SetResourceReference(ContentControl.ContentProperty, "Loc.Lyrics.SodaShare.Action");
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        host.Invocations[0].Completion.SetException(new HttpRequestException());
        DrainDispatcher();
        Assert.AreEqual("Try again", button.Content);
        Assert.IsTrue(button.IsEnabled && !host.Page.SodaShareLink.IsReadOnly);
        host.ClickLookup();
        Assert.AreEqual("Get lyrics", button.Content);
        Assert.AreEqual(2, host.Invocations.Count);
        Assert.AreEqual(SyntheticSodaLinkA, host.Invocations[1].Input);
        host.Invocations[1].Completion.SetException(new IOException());
        DrainDispatcher();
        Assert.AreEqual("Try again", button.Content);
        host.Page.SodaShareLink.Text = SyntheticSodaLinkB;
        Assert.AreEqual("Get lyrics", button.Content);
        Assert.AreEqual("", host.Page.SodaShareStatus.Text);
        host.ClickLookup();
        host.Invocations[2].Completion.SetException(new TaskCanceledException());
        DrainDispatcher();
        Assert.AreEqual("Try again", button.Content);
        host.Publish(TrackB);
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);
        Assert.AreEqual("Get lyrics", button.Content);
        Assert.AreEqual(3, host.Invocations.Count);
    }

    private sealed class OfflineShareRequests : HttpMessageHandler
    {
        internal readonly List<Uri> Sent = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Sent.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    [STATestMethod]
    public void Bug390_FirstPasteAndReplacementBeforeTrackChangeRemainUsable()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        var link = host.Page.SodaShareLink;
        link.Text = SyntheticSodaLinkB;
        host.Publish(TrackB);
        host.ClickLookup();
        var first = host.Invocations.Single();
        Assert.AreEqual((TrackB.Title, SyntheticSodaLinkB), (first.Snapshot.Title, first.Input));
        link.Text = SyntheticSodaLinkA;
        Assert.IsTrue(first.Token.IsCancellationRequested);
        host.Publish(TrackA);
        host.ClickLookup();
        var second = host.Invocations[1];
        Assert.AreEqual((TrackA.Title, SyntheticSodaLinkA), (second.Snapshot.Title, second.Input));
        host.Publish(TrackA with { Position = 40, Duration = 181.2, IsPlaying = true });
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.IsFalse(second.Token.IsCancellationRequested);
        second.Completion.SetResult(null);
        first.Completion.SetResult(null);
        DrainDispatcher();
    }

    [STATestMethod]
    public void Bug390_ReentrantOldLinkIsBlockedAndOrdinaryEditingKeepsTheCaret()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        var link = host.Page.SodaShareLink;
        link.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        var first = host.Invocations.Single();
        using var registration = first.Token.Register(host.ClickLookup);
        host.Publish(TrackB);
        Assert.AreEqual(1, host.Invocations.Count);
        link.Select(4, 0);
        host.Publish(TrackB with { Position = 10 });
        Assert.AreEqual((4, 0), (link.SelectionStart, link.SelectionLength));
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);
        Assert.IsFalse(host.Page.SodaShareButton.IsEnabled);
        first.Completion.SetResult(null);
        DrainDispatcher();
    }

    [TestMethod]
    public void Bug390_RecordingIdentityIncludesTheSourceAndAnyConflictingKnownRecordingIds()
    {
        var song = TrackA with { SourceId = "cloudmusic.exe", NetEaseRecordingId = "123" };
        Assert.IsTrue(SharedLyricsPlayback.SamePlayback(song,
            song with { SourceId = "CLOUDMUSIC.EXE", Duration = 181, NetEaseRecordingId = null }));
        Assert.IsFalse(SharedLyricsPlayback.SamePlayback(song, song with { NetEaseRecordingId = "124" }));
        Assert.IsFalse(SharedLyricsPlayback.SamePlayback(TrackA, TrackA with { SourceId = "KwMusic.exe" }));
    }

    [STATestMethod]
    [DataRow("loading", true)]
    [DataRow("loading", false)]
    [DataRow("applied", true)]
    [DataRow("applied", false)]
    [DataRow("retry", true)]
    [DataRow("retry", false)]
    [DataRow("empty", true)]
    [DataRow("reopen", false)]
    public void Bug390_ChangedSongCannotResendAnUneditedShare(string state, bool enter)
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        var link = host.Page.SodaShareLink;
        link.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        var first = host.Invocations.Single();
        if (state is "applied" or "reopen") first.Completion.SetResult(MakeLyrics("A"));
        if (state == "retry") first.Completion.SetException(new HttpRequestException());
        if (state == "empty") first.Completion.SetResult(null);
        DrainDispatcher();
        if (state == "reopen") host.UnloadPage();
        host.Publish(TrackB);
        if (state == "reopen") host.LoadPage();

        var handler = new OfflineShareRequests();
        using var client = new HttpClient(handler);
        host.Page.Fetch = async (_, input, token) => (await SodaShareLyrics.FetchAsync(client, input, token))?.Lyrics;
        if (enter)
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, new DummyPresentationSource(), 0, Key.Enter)
                { RoutedEvent = Keyboard.KeyDownEvent };
            InvokeMethod(host.Page, "SodaShareLink_KeyDown", link, key);
            Assert.IsTrue(key.Handled);
        }
        else host.ClickLookup();
        DrainDispatcher();
        Assert.AreEqual(0, handler.Sent.Count, "Previous link reached HTTP after a song change.");
        Assert.AreEqual("Mismatch", host.Page.SodaShareStatus.Text);
        Assert.IsTrue(!host.Page.SodaShareButton.IsEnabled && link.IsEnabled && !link.IsReadOnly);
        Assert.AreEqual(SyntheticSodaLinkA, link.Text);
        Assert.AreEqual(link.Text, link.SelectedText);
        if (state == "loading")
        {
            Assert.IsTrue(first.Token.IsCancellationRequested);
            first.Completion.SetResult(MakeLyrics("late-A"));
            DrainDispatcher();
            Assert.IsFalse(host.Media.HasActiveSharedLyrics);
        }
        link.SelectedText = SyntheticSodaLinkB;
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        Assert.AreEqual("", host.Page.SodaShareStatus.Text);
        host.ClickLookup();
        DrainDispatcher();
        Assert.AreEqual(new Uri(SyntheticSodaLinkB), handler.Sent.Single());
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    private sealed class SyntheticSharePage(int status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            status == 0 ? throw new HttpRequestException("offline") :
            Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)status));
    }

    [STATestMethod]
    [DataRow(0, "Retry")]
    [DataRow(408, "Retry")]
    [DataRow(429, "Retry")]
    [DataRow(503, "Retry")]
    [DataRow(404, "NoLyrics")]
    public void Bug382_OnlyTransientFailuresOfferRetryAcrossShareProviders(int status, string expected)
    {
        using var host = new OfflineLyricsPageHarness();
        using var client = new HttpClient(new SyntheticSharePage(status));
        host.LoadPage();
        var failures = new List<string>();
        foreach (var (player, url) in new[]
        {
            ("SodaMusic.exe", SyntheticSodaLinkA),
            ("KwMusic.exe", "https://www.kuwo.cn/play_detail/123456"),
            ("kgmusic.exe", "https://t1.kugou.com/abc1234")
        })
        {
            host.Publish(TrackA with { SourceId = player });
            host.Page.SodaShareLink.Text = url;
            host.Page.Fetch = async (track, input, token) => player switch
            {
                "SodaMusic.exe" => (await SodaShareLyrics.FetchAsync(client, input, token))?.Lyrics,
                "KwMusic.exe" => await KuwoShareLyrics.FetchAsync(client, input, track, token),
                _ => await new KugouLyricsProvider().GetLyricsForShareAsync(
                    new LyricsRequest(track.Title, track.Artist, "", track.Duration, null, SourceAppId: player), input, token, client)
            };
            host.ClickLookup();
            DrainDispatcher();
            if (host.Page.SodaShareStatus.Text != expected)
                failures.Add(player + " " + host.Page.SodaShareStatus.Text);
        }
        Assert.AreEqual(0, failures.Count, string.Join(", ", failures));
    }

    [STATestMethod]
    public void Bug363_TransportErrorOffersRetryButSuccessfulEmptyResponseDoesNot()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        host.Invocations[0].Completion.SetException(new HttpRequestException("synthetic"));
        DrainDispatcher();
        Assert.AreEqual("Retry", host.Page.SodaShareStatus.Text);
        Assert.IsTrue(host.Page.SodaShareButton.IsEnabled);
        host.ClickLookup();
        host.Invocations[1].Completion.SetResult(null);
        DrainDispatcher();
        Assert.AreEqual("NoLyrics", host.Page.SodaShareStatus.Text);
    }

    [TestMethod]
    public void Bug362_ReentrantBegin_InnerRequestWins()
    {
        using var scope = new ShareLookupCancellationScope();
        var first = scope.BeginNext();
        (CancellationToken Token, long Sequence) inner = default;
        using var registration = first.Token.Register(() => inner = scope.BeginNext());
        var outer = scope.BeginNext();
        Assert.IsTrue(scope.IsCurrent(inner.Sequence) && !inner.Token.IsCancellationRequested &&
                      outer.Token.IsCancellationRequested && !scope.IsCurrent(outer.Sequence),
                      $"innerCurrent={scope.IsCurrent(inner.Sequence)}, innerCanceled={inner.Token.IsCancellationRequested}, outerCanceled={outer.Token.IsCancellationRequested}");
    }

    [STATestMethod]
    public void Bug362_ReentrantInputClear_DoesNotStartStaleLookup()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        var original = host.Invocations[0];
        using var registration = original.Token.Register(() => host.Page.SodaShareLink.Clear());
        host.ClickLookup();
        if (host.Invocations.Count == 2)
            host.Invocations[1].Completion.SetResult(MakeLyrics("obsolete-input"));
        original.Completion.SetResult(null);
        DrainDispatcher();
        Assert.IsTrue(host.Page.SodaShareLink.Text.Length == 0 && host.Invocations.Count == 1 &&
                      !host.Media.HasActiveSharedLyrics && host.Page.SodaShareStatus.Text.Length == 0,
                      $"inputLength={host.Page.SodaShareLink.Text.Length}, started={host.Invocations.Count}, active={host.Media.HasActiveSharedLyrics}, status={host.Page.SodaShareStatus.Text}");
    }

    [STATestMethod]
    public void Bug361_GenerationChangeWithinOriginalTolerance_InvalidatesInFlight()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        var lookup = host.Invocations[0];
        host.Publish(TrackA with { Duration = 181.75, Position = 1 });
        Assert.IsFalse(lookup.Token.IsCancellationRequested);
        host.Publish(TrackA with { Duration = 178.25, Position = 2 });
        string pending = host.Page.SodaShareStatus.Text;
        lookup.Completion.SetResult(null);
        DrainDispatcher();
        Assert.IsTrue(lookup.Token.IsCancellationRequested && host.Page.SodaShareStatus.Text == "Mismatch",
                      $"canceled={lookup.Token.IsCancellationRequested}, pending={pending}, final={host.Page.SodaShareStatus.Text}");
    }

    [STATestMethod]
    public void Bug361_ChangingTrackDuringApply_DoesNotReportApplied()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        bool nested = false;
        host.Media.SnapshotChanged += (_, snapshot) =>
        {
            if (!nested && snapshot.Lyrics is not null)
            {
                nested = true;
                host.Publish(TrackB);
            }
        };
        host.Invocations[0].Completion.SetResult(MakeLyrics("reenter-apply"));
        DrainDispatcher();
        Assert.IsTrue(nested && !host.Media.HasActiveSharedLyrics);
        Assert.AreNotEqual("Applied", host.Page.SodaShareStatus.Text, "Share was removed during apply; status should not report Applied.");
    }

    [STATestMethod]
    public void Bug362_ReentrantStartOnTrackChange_PreservesNewLoading()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        host.ClickLookup();
        var a = host.Invocations[0];
        using var registration = a.Token.Register(() =>
        {
            host.Page.SodaShareLink.Text = SyntheticSodaLinkB;
            host.ClickLookup();
        });
        host.Publish(TrackB);
        Assert.AreEqual(2, host.Invocations.Count);
        var b = host.Invocations[1];
        Assert.AreEqual(SyntheticSodaLinkB, b.Input);
        Assert.AreEqual(TrackB.Title, b.Snapshot.Title);
        Assert.IsFalse(b.Token.IsCancellationRequested);
        var pending = host.Page.SodaShareStatus.Text;
        b.Completion.SetResult(MakeLyrics("b"));
        a.Completion.SetResult(null);
        DrainDispatcher();
        Assert.AreEqual("Applied", host.Page.SodaShareStatus.Text);
        Assert.AreEqual("Loading",pending,"Track change callback overwrote the newer pending status.");
    }

    [STATestMethod]
    public void Bug361_QueuedResponseAfterEditing_DoesNotPublish()
    {
        using var host = new OfflineLyricsPageHarness();
        host.Publish(TrackA);
        host.LoadPage();
        host.Page.SodaShareLink.Text = SyntheticSodaLinkA;
        CancellationToken request = default;
        var completion = new TaskCompletionSource<LyricsResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Page.Fetch = (_, _, token) =>
        {
            request = token;
            return completion.Task;
        };
        var lookup = host.ExecuteLookupDirectly();
        completion.SetResult(MakeLyrics("stale-before-dispatch"));
        Assert.IsFalse(lookup.IsCompleted, "Pending continuation must still be queued.");
        host.Page.SodaShareLink.Clear();
        DrainDispatcher();
        Assert.IsTrue(lookup.IsCompletedSuccessfully);
        Assert.IsTrue(request.IsCancellationRequested);
        Assert.IsFalse(host.Media.HasActiveSharedLyrics);
        Assert.AreEqual(string.Empty, host.Page.SodaShareStatus.Text);
        Assert.AreEqual(0, host.UnhandledExceptions.Count);
    }

    private static Exception CreateFault(string kind) => kind switch
    {
        "OperationCanceledException" => new OperationCanceledException("synthetic canceled"),
        "HttpRequestException" => new HttpRequestException("synthetic http failure"),
        "IOException" => new IOException("synthetic io failure"),
        "InvalidOperationException" => new InvalidOperationException("synthetic unexpected fault"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
