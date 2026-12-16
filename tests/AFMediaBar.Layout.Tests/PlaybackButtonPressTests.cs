using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PlaybackButtonPressTests
{
    private sealed class Source : PresentationSource
    {
        public override Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    private static readonly MediaSnapshot First = MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = QQMusicPlaybackMonitor.SourceId, Title = "Song", Artist = "Artist",
        QQRecordingVersion = 7
    };

    private static void Show(MediaSessionService media, int version, MediaSnapshot snapshot)
    {
        typeof(MediaSessionService).GetField("_transportSourceVersion", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(media, version);
        typeof(MediaSessionService).GetProperty(nameof(MediaSessionService.CurrentSnapshot))!.SetValue(media, snapshot);
    }

    private static void PreviewDown(UIElement button, bool pointer)
    {
        if (pointer)
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
        else
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, new Source(), 0, Key.Space)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static void Release(UIElement button, bool pointer)
    {
        InputEventArgs args = pointer
            ? new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
            : new KeyEventArgs(Keyboard.PrimaryDevice, new Source(), 1, Key.Space);
        args.RoutedEvent = pointer ? Mouse.PreviewMouseUpEvent : Keyboard.PreviewKeyUpEvent;
        button.RaiseEvent(args);
        if (args.Handled) return;
        args.RoutedEvent = pointer ? Mouse.MouseUpEvent : Keyboard.KeyUpEvent;
        button.RaiseEvent(args);
    }

    [STATestMethod]
    [DataRow(false, "AB", false, false)]
    [DataRow(true, "AB", false, false)]
    [DataRow(false, "ABA", false, false)]
    [DataRow(true, "ABA", false, false)]
    [DataRow(false, "next", true, false)]
    [DataRow(true, "next", true, false)]
    [DataRow(false, "recording", true, false)]
    [DataRow(true, "recording", true, false)]
    [DataRow(false, "netease", true, false)]
    [DataRow(true, "netease", true, false)]
    [DataRow(false, "clock", true, true)]
    [DataRow(true, "clock", true, true)]
    [DataRow(false, "output", true, true)]
    [DataRow(true, "output", true, true)]
    public void Bug262_ReleaseTargetsOriginalSelectionAndFreshInvocationRemainsValid(
        bool pointer, string change, bool player, bool recording)
    {
        var media = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
        var first = change == "netease"
            ? First with { SourceId = NetEaseMediaProvider.MemoryPlayerSourceId, QQRecordingVersion = null, NetEaseRecordingId = "A" }
            : First;
        Show(media, 1, first);
        var root = new Grid();
        var button = new Button();
        root.Children.Add(button);
        using var monitor = new AudioMonitorService();
        monitor.ReportDefaultOutput("A");
        var guard = new PlaybackButtonPress(root, media, monitor);
        var observed = new List<(bool Player, bool Recording, bool Volume)>();
        void Observe() => observed.Add((guard.SamePlayer, guard.SameRecording, guard.SameVolume));
        button.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => Observe()), true);
        button.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => Observe()), true);
        button.Click += (_, _) => Observe();
        PreviewDown(button, pointer);
        if (change is "AB" or "ABA") Show(media, 2, First with { SourceId = "B" });
        if (change == "ABA") Show(media, 3, First);
        if (change == "next") Show(media, 1, First with { Title = "Next" });
        if (change == "recording") Show(media, 1, First with { QQRecordingVersion = 8 });
        if (change == "netease") Show(media, 1, first with { NetEaseRecordingId = "B" });
        if (change == "clock") Show(media, 1, First with { Duration = 182, Position = 20 });
        if (change == "output")
        {
            monitor.ReportDefaultOutput("B");
            monitor.ReportDefaultOutput("A");
        }
        Release(button, pointer);
        Assert.AreEqual((player, recording, player && change != "output"), observed.Single());
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual((true, true, true), observed[1]);
        PreviewDown(button, pointer);
        Release(button, pointer);
        Assert.AreEqual((true, true, true), observed[2]);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug501_RetryCannotBecomeAToggleBetweenPressAndRelease(bool pointer)
    {
        var media = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
        Show(media, 1, First);
        var root = new Grid();
        var button = new Button();
        root.Children.Add(button);
        var state = new QQMusicFavoriteState(QQMusicFavoritePhase.Error);
        var guard = new PlaybackButtonPress(root, media, favorite: () => state);
        var allowed = new List<bool>();
        button.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => allowed.Add(guard.SameFavorite)), true);
        button.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => allowed.Add(guard.SameFavorite)), true);
        PreviewDown(button, pointer);
        state = new QQMusicFavoriteState(QQMusicFavoritePhase.Ready, Liked: true);
        Release(button, pointer);
        PreviewDown(button, pointer);
        Release(button, pointer);
        CollectionAssert.AreEqual(new[] { false, true }, allowed);
    }

    [STATestMethod]
    public void Bug262_HandledSliderReleaseDoesNotBlockAnUnrelatedCommandAfterAPlayerChange()
    {
        var media = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
        Show(media, 1, First);
        var root = new Grid();
        var slider = new Slider();
        root.Children.Add(slider);
        var guard = new PlaybackButtonPress(root, media);
        slider.PreviewMouseLeftButtonUp += (_, e) => e.Handled = true;
        PreviewDown(slider, true);
        Release(slider, true);
        Show(media, 2, First with { SourceId = "B" });
        Assert.IsTrue(guard.SamePlayer);
        Assert.IsTrue(guard.SameRecording);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug426_ReleaseKeepsThePressedLyricTimesButCannotReviveMissingTargets(bool pointer)
    {
        var media = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
        var source = First with { Duration = 120, CanSeek = true };
        Show(media, 1, source);
        var root = new Grid();
        var button = new Button();
        root.Children.Add(button);
        var before = new PlaybackButtonPress.LyricTargets(0, 20, 30);
        var shifted = new PlaybackButtonPress.LyricTargets(10, 30, 40);
        var live = before;
        var guard = new PlaybackButtonPress(root, media, lyrics: selected =>
            selected.CanSeek && PanelSeekConfirmation.SameTrack(source, selected) ? live : default);
        var observed = new List<PlaybackButtonPress.LyricTargets>();
        void Observe() => observed.Add(guard.LyricsForClick);
        button.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => Observe()), true);
        button.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => Observe()), true);
        button.Click += (_, _) => Observe();

        void Check(PlaybackButtonPress.LyricTargets from, PlaybackButtonPress.LyricTargets to,
            PlaybackButtonPress.LyricTargets expected, Action? between = null)
        {
            observed.Clear();
            Show(media, 1, source);
            live = from;
            PreviewDown(button, pointer);
            live = to;
            between?.Invoke();
            Release(button, pointer);
            Assert.AreEqual(expected, observed.Single());
            Show(media, 3, source);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(to, observed[1]); // Direct invoke has no pending release.
        }

        Check(before, shifted, before);
        Check(before, new(0.5, 20.5, 30.5), before);
        Check(before, new(10, null, null), new(0, null, null));
        Check(new(null, 20, null), shifted, new(null, 20, null));
        Check(before, shifted, default, () => Show(media, 1, source with { CanSeek = false }));
        Check(before, shifted, default, () => Show(media, 1, source with { QQRecordingVersion = 8 }));
        Check(before, shifted, default, () => Show(media, 3, source)); // Another player was selected and switched back.
    }
}
