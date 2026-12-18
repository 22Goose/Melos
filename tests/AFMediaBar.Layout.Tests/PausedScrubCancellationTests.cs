using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>用独立 WPF 控件验证暂停时撤销拖动。 / Cancel a scrub on paused playback using detached WPF controls.</summary>
[TestClass]
[DoNotParallelize]
public sealed class PausedScrubCancellationTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object owner, string name, object value) =>
        owner.GetType().GetField(name, Members)!.SetValue(owner, value);
    private static object? Get(object owner, string name) => owner.GetType().GetField(name, Members)!.GetValue(owner);
    private static void Invoke(object owner, string name, params object?[] args) =>
        owner.GetType().GetMethod(name, Members)!.Invoke(owner, args);

    private static T PausedWindow<T>() where T : Window
    {
        // Only create the controls used by progress and lyric rendering. No window handle, audio or player.
        var window = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        typeof(FrameworkElement).GetConstructor(Type.EmptyTypes)!.Invoke(window, null);
        foreach (var field in typeof(T).GetFields(Members))
        {
            if (!typeof(DependencyObject).IsAssignableFrom(field.FieldType) || field.FieldType.IsAbstract ||
                field.FieldType.GetConstructor(Type.EmptyTypes) is null) continue;
            if (field.FieldType == typeof(TextBlock) || field.FieldType == typeof(LyricScrollViewport) ||
                field.Name.Contains("Lyric", StringComparison.Ordinal) ||
                field.Name is "ProgressSlider" or "WideProgressSlider" or "PositionText" or "DurationText" or
                    "WidePositionText" or "WideDurationText" or "MelodyStage" or "InterludeRowShift" or
                    "BarProgressHitHost" or "BarProgressFill" or "SquareProgressHitHost" or "SquareProgressFill")
                field.SetValue(window, Activator.CreateInstance(field.FieldType));
        }
        Set(window, "_snapshot", MediaSnapshot.Disconnected with
        {
            IsConnected = true, IsPlaying = false, CanSeek = true, Duration = 120, Position = 11,
            Title = "Demo", SourceId = "Fake", Lyrics = new LyricsResult("test", new LyricDocument([
                new LyricLine(0, 30, "Current"), new LyricLine(30, 60, "Next"), new LyricLine(60, 120, "Preview")
            ], LyricsSyncType.LineSynced, "LRC"))
        });
        Set(window, "_seekConfirmation", new PanelSeekConfirmation());
        Set(window, "_lyricPresenter", new LyricLinePresenter());
        Set(window, "_isSeeking", true);
        foreach (var field in typeof(T).GetFields(Members).Where(f => f.FieldType == typeof(LyricScrollViewport)))
            ((LyricScrollViewport)field.GetValue(window)!).Child = (TextBlock)Get(window, field.Name[..^"Viewport".Length])!;
        return window;
    }

    [STATestMethod]
    public void Bug237_LostPointerCaptureRestoresBothClockAndLyricsWithoutAnotherTick()
    {
        var settings = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsEnabled = true });
            var panel = PausedWindow<TaskbarFullPanelWindow>();
            Set(panel, "_sections", TaskbarFullPanelSettings.Default);
            Set(panel, "_surfaceDisposed", true);
            panel.ProgressSlider.Maximum = 120;
            panel.ProgressSlider.Value = 86;
            Invoke(panel, "UpdateLyrics");
            Assert.AreEqual("Preview", panel.PanelCurrentLyric.Text);
            Invoke(panel, "ProgressSlider_LostMouseCapture", panel.ProgressSlider, null);
            Assert.AreEqual(11d, panel.ProgressSlider.Value);
            Assert.AreEqual("0:11", panel.PositionText.Text);
            Assert.AreEqual("Current", panel.PanelCurrentLyric.Text);
            Assert.AreEqual(30d, Get(panel, "_nextLyricSeekSeconds"));
        }
        finally { SettingsManager.Replace(settings); }
    }

    [STATestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow(true, false)]
    public void Bug237_PauseAwaitingConfirmationKeepsItsAnchorUntilASeekIsSubmitted(bool keyboard, bool cancelled)
    {
        var settings = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsEnabled = true });
            var panel = PausedWindow<TaskbarFullPanelWindow>();
            Set(panel, "_sections", TaskbarFullPanelSettings.Default);
            Set(panel, "_surfaceDisposed", true);
            panel.ProgressSlider.Maximum = 120;
            Set(panel, "_isSeeking", false);
            Set(panel, "_toggleLatched", true);
            Invoke(panel, "LatchPanelLyricPlayback", false);
            Assert.AreEqual("Current", panel.PanelCurrentLyric.Text);

            Set(panel, keyboard ? "_isKeyboardSeeking" : "_isSeeking", true);
            panel.ProgressSlider.Value = 86;
            Invoke(panel, "UpdateLyrics");
            Assert.AreEqual("Preview", panel.PanelCurrentLyric.Text);
            Assert.AreEqual(11d, Get(panel, "_panelLyricLatchedPosition"));

            var seek = (PanelSeekConfirmation)Get(panel, "_seekConfirmation")!;
            if (cancelled && !keyboard)
            {
                Invoke(panel, "ProgressSlider_LostMouseCapture", panel.ProgressSlider, null);
            }
            else
            {
                Set(panel, keyboard ? "_isKeyboardSeeking" : "_isSeeking", false);
                if (!cancelled)
                    seek.Begin((MediaSnapshot)Get(panel, "_snapshot")!, 86, DateTimeOffset.UtcNow);
                Invoke(panel, "UpdateProgress");
                Invoke(panel, "UpdateLyrics");
            }

            Assert.AreEqual(!cancelled, seek.IsPending);
            Assert.AreEqual(cancelled ? 11d : 86d, panel.ProgressSlider.Value);
            Assert.AreEqual(cancelled ? 11d : 86d, Get(panel, "_panelLyricLatchedPosition"));
            Assert.AreEqual(cancelled ? "Current" : "Preview", panel.PanelCurrentLyric.Text);
            if (cancelled)
                Assert.AreEqual(30d, Get(panel, "_nextLyricSeekSeconds"));
        }
        finally { SettingsManager.Replace(settings); }
    }

    [STATestMethod]
    public void Bug461_ChineseFirstKeepsOriginalTimingAndBilingualRowsAcrossPanelScrubs()
    {
        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsEnabled = true, LyricsLanguageMode = LyricsLanguageMode.TranslationFirst });
            var panel = PausedPanelPreview();
            var first = new LyricLine(10, 14, "First") { Translation = "第一句", Words = [new LyricWord(10, 14, "First")] };
            var snapshot = (MediaSnapshot)Get(panel, "_snapshot")!;
            Set(panel, "_snapshot", snapshot with
            {
                Lyrics = new LyricsResult("test", new LyricDocument([
                    first,
                    new LyricLine(30, 40, "Second") { Translation = "第二句" },
                    new LyricLine(40, 50, "Third") { Translation = "第三句" },
                    new LyricLine(50, 60, "Last") { Translation = "末句" }
                ], LyricsSyncType.MixedSynced, "LRC"))
            });

            void Preview(double seconds, string original, string translation)
            {
                panel.ProgressSlider.Value = seconds;
                Invoke(panel, "UpdateLyrics");
                Assert.AreEqual(original, panel.PanelCurrentLyric.Text);
                Assert.AreEqual(translation, panel.PanelTranslationLyric.Text);
                Assert.AreEqual(translation.Length == 0 ? Visibility.Collapsed : Visibility.Visible, panel.PanelTranslationLyric.Visibility);
            }

            Preview(12, "First", "第一句");
            Assert.AreSame(first, Get(panel, "_panelActiveTimingLine"));
            Assert.AreEqual("Second", panel.PanelNextLyric.Text);
            Assert.AreEqual("第二句", panel.PanelNextSubLyric.Text);
            Assert.AreEqual("Third", panel.PanelNext2Lyric.Text);
            Assert.AreEqual("第三句", panel.PanelNext2SubLyric.Text);
            Preview(23, "Second", "第二句");
            Preview(52, "Last", "末句");
            Assert.AreEqual("Third", panel.PanelPrevLyric.Text);
            Assert.AreEqual("第三句", panel.PanelPrevSubLyric.Text);
            Assert.AreEqual("Second", panel.PanelNext2Lyric.Text);
            Assert.AreEqual("第二句", panel.PanelNext2SubLyric.Text);

            SettingsManager.SetLyricsLanguageMode(LyricsLanguageMode.OriginalOnly);
            Preview(52, "Last", "");
            Assert.AreEqual(Visibility.Collapsed, panel.PanelNext2SubLyric.Visibility);
            SettingsManager.SetLyricsLanguageMode(LyricsLanguageMode.TranslationFirst);
            Preview(52, "Last", "末句");
            Assert.AreEqual(Visibility.Visible, panel.PanelNext2SubLyric.Visibility);
        }
        finally { SettingsManager.Replace(previous); }
    }

    [STATestMethod]
    public void Bug461_PausedPanelRestoresLateLyricsAtSamePositionAndClearsWhenWithdrawn()
    {
        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsEnabled = true });
            var panel = PausedPanelPreview();
            var snapshot = (MediaSnapshot)Get(panel, "_snapshot")!;
            Set(panel, "_surfaceDisposed", false);
            panel.ProgressSlider.Value = 27;
            void Paint(LyricsResult? lyrics, PanelMelodyStageMode expected)
            {
                Set(panel, "_snapshot", snapshot with { Lyrics = lyrics });
                Invoke(panel, "UpdateLyrics");
                Assert.AreEqual(expected, Get(panel, "_melodyMode"));
            }
            var doc = LyricsTextParser.Parse("[00:14.41]Opening\n[00:26.45]Here\n[00:30.35]Next", durationSeconds: 176);
            var timed = new LyricsResult("fixture", doc);
            Paint(null, PanelMelodyStageMode.NoLyrics);
            Paint(timed, PanelMelodyStageMode.Hidden);
            Assert.AreEqual("Here", panel.PanelCurrentLyric.Text);
            Assert.AreEqual(30.35d, Get(panel, "_nextLyricSeekSeconds"));
            Paint(new LyricsResult("LocalText", doc with { SyncType = LyricsSyncType.Unsynced }), PanelMelodyStageMode.Hidden);
            Assert.IsNull(Get(panel, "_nextLyricSeekSeconds"));
            Paint(null, PanelMelodyStageMode.NoLyrics);
            Assert.AreNotEqual("Here", panel.PanelCurrentLyric.Text);
            Paint(timed, PanelMelodyStageMode.Hidden);
            Assert.AreEqual("Here", panel.PanelCurrentLyric.Text);
        }
        finally { SettingsManager.Replace(previous); }
    }

    private static TaskbarFullPanelWindow PausedPanelPreview()
    {
        var panel = PausedWindow<TaskbarFullPanelWindow>();
        Set(panel, "_sections", TaskbarFullPanelSettings.Default);
        Set(panel, "_surfaceDisposed", true);
        Set(panel, "_hasAppliedInitialSnapshot", true);
        panel.ProgressSlider.Maximum = 120;
        panel.ProgressSlider.Value = 86;
        return panel;
    }

    [STATestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(false, true)]
    public void Bug273_ReversingPanelCloseKeepsOnlySubmittedSeeks(bool keyboard, bool submitted)
    {
        var panel = PausedPanelPreview();
        var snapshot = (MediaSnapshot)Get(panel, "_snapshot")!;
        Set(panel, "_isKeyboardSeeking", keyboard);
        Set(panel, "_isSeeking", !keyboard && !submitted);
        var seek = (PanelSeekConfirmation)Get(panel, "_seekConfirmation")!;
        if (submitted)
            seek.Begin(snapshot, 86, DateTimeOffset.UtcNow);

        Invoke(panel, "CancelPanelSeeking", false);
        Invoke(panel, "ApplySnapshot", snapshot);

        Assert.AreEqual(false, Get(panel, "_isSeeking"));
        Assert.AreEqual(false, Get(panel, "_isKeyboardSeeking"));
        Assert.AreEqual(submitted, seek.IsPending);
        Assert.AreEqual(submitted ? 86d : 11d, panel.ProgressSlider.Value);
        Assert.AreEqual(submitted ? 0 : 1, Get(panel, "_seekDispatchVersion"));
        Invoke(panel, "ApplySnapshot", snapshot with { Position = submitted ? 86 : 45, TimelineUpdatedAt = DateTimeOffset.UtcNow });
        Assert.AreEqual(submitted ? 86d : 45d, panel.ProgressSlider.Value);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug276_CoalescedSnapshotCancelsOnlyTheRetiredDrag(bool replacedByNewDrag)
    {
        var panel = PausedPanelPreview();
        var requests = new MediaSeekCoordinator();
        Set(panel, "_pointerSeekIntent", requests.Begin());
        // A → disconnected → A is broadcast before the panel gets to redraw.
        requests.Invalidate();
        if (replacedByNewDrag)
            Set(panel, "_pointerSeekIntent", requests.Begin());
        Invoke(panel, "ApplySnapshot", Get(panel, "_snapshot"));
        Assert.AreEqual(replacedByNewDrag, Get(panel, "_isSeeking"));
        Assert.AreEqual(replacedByNewDrag ? 86d : 11d, panel.ProgressSlider.Value);
        Assert.AreEqual(replacedByNewDrag, Get(panel, "_pointerSeekIntent") is not null);
    }

    [STATestMethod]
    public void Bug276_ReleaseBeforeRedrawDoesNotSupersedeANewerSeek()
    {
        var panel = PausedPanelPreview();
        var snapshot = (MediaSnapshot)Get(panel, "_snapshot")!;
        var requests = new MediaSeekCoordinator();
        Set(panel, "_pointerSeekIntent", requests.Begin());
        var seek = (PanelSeekConfirmation)Get(panel, "_seekConfirmation")!;
        seek.Begin(snapshot, 45, DateTimeOffset.UtcNow, requests.Begin());
        Invoke(panel, "ProgressSlider_MouseLeftButtonUp", panel.ProgressSlider,
            new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent
            });
        Assert.IsTrue(seek.IsPending);
        Assert.AreEqual(45d, panel.ProgressSlider.Value);
        Assert.AreEqual(0, Get(panel, "_seekDispatchVersion"));
    }

    [STATestMethod]
    [DataRow(DesktopCardStyle.PortraitVinyl)]
    [DataRow(DesktopCardStyle.FlagshipWidescreen)]
    [DataRow(DesktopCardStyle.MinimalLyricBar)]
    [DataRow(DesktopCardStyle.SquareSleeve)]
    public void Bug276_ImmediateSeekPermissionRestorationDoesNotReviveADesktopDrag(DesktopCardStyle style)
    {
        var card = PausedWindow<DesktopMusicCardWindow>();
        var track = (MediaSnapshot)Get(card, "_snapshot")!;
        Set(card, "_activeStyle", style);
        Set(card, "VolumeFeedbackMeter", new Grid());
        if (style is DesktopCardStyle.MinimalLyricBar or DesktopCardStyle.SquareSleeve)
            Set(card, "_activeHairlineProgressHost", style == DesktopCardStyle.MinimalLyricBar
                ? card.BarProgressHitHost : card.SquareProgressHitHost);

        Invoke(card, "HandleDesktopSeekSnapshotChange", track with { IsPlaying = true });
        Assert.AreEqual(true, Get(card, "_isSeeking"));
        Invoke(card, "HandleDesktopSeekSnapshotChange", track with { CanSeek = false });
        Invoke(card, "HandleDesktopSeekSnapshotChange", track);
        Assert.AreEqual(false, Get(card, "_isSeeking"));
        Assert.IsNull(Get(card, "_activeHairlineProgressHost"));
        Assert.AreEqual(1, Get(card, "_seekDispatchVersion"));
    }

    [STATestMethod]
    public void Bug276_HairlinePreviewClampsOnlyBeyondTheTrackEdges()
    {
        var card = PausedWindow<DesktopMusicCardWindow>();
        var host = card.BarProgressHitHost;
        host.Measure(new Size(240, 6));
        host.Arrange(new Rect(0, 0, 240, 6));
        foreach (var (x, expected) in new[] { (-36d, 0d), (0d, 0d), (172d, 172d), (240d, 240d), (335d, 240d) })
        {
            Invoke(card, "ApplyHairlineSeekPreview", host, x);
            Assert.AreEqual(expected, card.BarProgressFill.Width, 0.001);
            Assert.AreEqual(expected / 240, card.ProgressSlider.Value, 0.001);
        }
    }

    [STATestMethod]
    [DataRow(DesktopCardStyle.MinimalLyricBar, false)]
    [DataRow(DesktopCardStyle.SquareSleeve, false)]
    [DataRow(DesktopCardStyle.MinimalLyricBar, true)]
    [DataRow(DesktopCardStyle.SquareSleeve, true)]
    public void Bug238_CancelledHairlineRestoresThePausedProgressWithoutAnotherTick(
        DesktopCardStyle style, bool seekPermissionWithdrawn)
    {
        var card = PausedWindow<DesktopMusicCardWindow>();
        Set(card, "_activeStyle", style);
        Set(card, "_lyricsVisible", true);
        FrameworkElement host = style == DesktopCardStyle.MinimalLyricBar ? card.BarProgressHitHost : card.SquareProgressHitHost;
        FrameworkElement fill = style == DesktopCardStyle.MinimalLyricBar ? card.BarProgressFill : card.SquareProgressFill;
        host.Measure(new Size(240, 6));
        host.Arrange(new Rect(0, 0, 240, 6));
        Set(card, "_activeHairlineProgressHost", host);
        Invoke(card, "ApplyHairlineSeekPreview", host, 172d);
        Assert.AreEqual(172d, fill.Width, 0.001);
        if (seekPermissionWithdrawn)
        {
            var current = (MediaSnapshot)Get(card, "_snapshot")!;
            Set(card, "_snapshot", current with { CanSeek = false });
            Invoke(card, "HairlineProgress_MouseLeftButtonUp", host,
                new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonUpEvent
                });
        }
        else
        {
            Invoke(card, "HairlineProgress_LostMouseCapture", host, null);
        }
        Assert.AreEqual(22d, fill.Width, 0.001);
        Assert.IsNull(Get(card, "_activeHairlineProgressHost"));
        Assert.AreEqual(false, Get(card, "_isSeeking"));
    }
}
