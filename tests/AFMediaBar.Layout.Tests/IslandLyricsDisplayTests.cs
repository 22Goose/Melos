using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证灵动岛双行歌词与语言设置。 / Checks two-line lyrics and language preferences on the dynamic island.</summary>
[TestClass]
[DoNotParallelize]
public sealed class IslandLyricsDisplayTests
{
    private static readonly MediaSnapshot Song = MediaSnapshot.Disconnected with
    {
        IsConnected = true, SourceId = "Test", Title = "Title", Artist = "Artist", Position = 2, Duration = 25,
        Lyrics = new LyricsResult("Test", LyricsTextParser.Parse(
            "[00:01]First\n[00:05]Second\n[00:10]Echo\n[00:15]Echo\n[00:20]Last",
            "[00:01]第一句\n[00:10]Echo\n[00:15]回声\n[00:20]末句",
            "[00:01]One\n[00:05]Two\n[00:10]Three"))
    };

    private AppSettings _previous = null!;

    [TestInitialize]
    public void Initialize()
    {
        _previous = SettingsManager.Current;
        SettingsManager.Replace(new AppSettings
        {
            WindowMode = WindowMode.DynamicIsland, LyricsEnabled = true, TwoLineLyricsEnabled = true
        });
    }

    [TestCleanup]
    public void Cleanup() => SettingsManager.Replace(_previous);

    // Present the primary line on the single-line surface first, so assertions do not
    // depend on the timing of a line replacement animation in a detached WPF control.
    private static TaskBarMediaControl CreateIsland(MediaSnapshot song)
    {
        var control = new TaskBarMediaControl();
        control.UpdateSongInfo(song);
        control.ApplyLayout(WindowMode.DynamicIsland, LayoutOrientation.Horizontal);
        control.UpdateSongInfo(song);
        return control;
    }

    private static void CheckRows(TaskBarMediaControl control, string primary, string secondary)
    {
        Assert.AreEqual(primary, ((TextBlock)control.FindName("SongLyrics")).Text);
        Assert.AreEqual(secondary, ((TextBlock)control.FindName("SongLyricsSecondary")).Text);
        Assert.AreEqual(secondary == "" ? Visibility.Collapsed : Visibility.Visible,
            ((Border)control.FindName("SongLyricsSecondaryContainer")).Visibility);
    }

    [STATestMethod]
    public void Bug600_ArtworkClipFollowsIslandLayoutInBothOrientations()
    {
        SettingsManager.Current.CapsulePlacement = CapsuleHost.Island;
        var control = CreateIsland(Song);
        foreach (var orientation in new[] { LayoutOrientation.Horizontal, LayoutOrientation.Vertical })
        {
            control.ApplyLayout(WindowMode.DynamicIsland, orientation);
            control.UpdateSongInfo(Song);
            var disc = control.SongImageBorder;
            var clip = control.SongImageBorderClip;
            Assert.AreEqual(disc.Width, clip.RadiusX * 2, 0.01);
            Assert.AreEqual(disc.Height, clip.RadiusY * 2, 0.01);
            Assert.AreEqual(new Point(disc.Width / 2, disc.Height / 2), clip.Center);
        }
    }

    [STATestMethod]
    public void HorizontalCapsuleKeepsTheTwoRowsInsideTheTaskbarAndRestoresSingleLine()
    {
        SettingsManager.Current.WindowMode = WindowMode.Taskbar;
        SettingsManager.SetCapsuleNextLinePreviewEnabled(true);
        var control = new TaskBarMediaControl();
        foreach (var scale in new[] { 100, 125, 70, 100 })
        {
            control.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal, 100, scale);
            control.ApplyPrimaryLength(400);
            control.UpdateSongInfo(Song);
            control.ApplyTaskbarExperienceSettings();
            control.Measure(new Size(400, 60));
            control.Arrange(new Rect(0, 0, 400, 60));
            control.UpdateLayout();
            CheckRows(control, "First", "第一句");
            var main = (Border)control.FindName("SongLyricsContainer");
            var secondary = (Border)control.FindName("SongLyricsSecondaryContainer");
            Assert.AreEqual(1, Grid.GetRowSpan(main));
            Assert.IsTrue(main.ActualHeight > 0 && secondary.ActualHeight > 0);
            Assert.AreEqual(main.ActualHeight, secondary.ActualHeight, 1);
            Assert.IsTrue(main.ActualHeight + secondary.ActualHeight <= control.CurrentLayout!.Canvas.Height - 3);
            Assert.IsTrue(control.SongLyrics.ActualHeight <= main.ActualHeight + 1);
            Assert.IsTrue(control.SongLyricsSecondary.ActualHeight <= secondary.ActualHeight + 1);
        }
        double dualSize = control.SongLyrics.FontSize;
        SettingsManager.SetLyricsSecondaryLineSettings(new([LyricsSecondaryLineMode.Romanization]));
        control.UpdateSongInfo(Song);
        CheckRows(control, "First", "One");
        SettingsManager.SetLyricsSecondaryLineSettings(new([LyricsSecondaryLineMode.NextLine]));
        control.UpdateSongInfo(Song);
        CheckRows(control, "First", "Second");
        SettingsManager.SetTwoLineLyricsEnabled(false);
        control.UpdateSongInfo(Song);
        CheckRows(control, "First\u2002–\u2002Second", "");
        Assert.IsTrue(control.SongLyrics.FontSize > dualSize);
    }

    [STATestMethod]
    public void Bug203_OriginalOnlySuppressesBothTranslatedRowsOnTheSamePausedLine()
    {
        var control = CreateIsland(Song);
        CheckRows(control, "First", "第一句");
        SettingsManager.SetLyricsLanguageMode(LyricsLanguageMode.OriginalOnly);
        control.UpdateSongInfo(Song);
        CheckRows(control, "First", "Second");
        SettingsManager.SetLyricsSecondaryLineSettings(new([LyricsSecondaryLineMode.Romanization]));
        control.UpdateSongInfo(Song);
        CheckRows(control, "First", "");
        SettingsManager.SetLyricsLanguageMode(LyricsLanguageMode.Bilingual);
        control.UpdateSongInfo(Song);
        CheckRows(control, "First", "One");
        SettingsManager.SetLyricsSecondaryLineSettings(new([]));
        control.UpdateSongInfo(Song);
        CheckRows(control, "First", "");
    }

    [STATestMethod]
    public void Bug461_OnlyTheCapsulePrefersChineseEvenWhenSwitchingWhilePaused()
    {
        SettingsManager.SetTwoLineLyricsEnabled(false);
        SettingsManager.SetLyricsLanguageMode(LyricsLanguageMode.TranslationFirst);
        var control = new TaskBarMediaControl();
        control.UpdateSongInfo(Song);
        CheckRows(control, "第一句\u2002–\u2002Second", "");
        SettingsManager.SetTwoLineLyricsEnabled(true);
        control.ApplyLayout(WindowMode.DynamicIsland, LayoutOrientation.Horizontal);
        CheckRows(control, "First", "第一句");
        SettingsManager.SetTwoLineLyricsEnabled(false);
        control.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
        CheckRows(control, "第一句\u2002–\u2002Second", "");
        SettingsManager.SetCapsuleNextLinePreviewEnabled(false);
        control.UpdateSongInfo(Song);
        CheckRows(control, "第一句", "");

        SettingsManager.SetTwoLineLyricsEnabled(true);
        CheckRows(CreateIsland(Song with { Position = 6 }), "Second", "Two");
        CheckRows(CreateIsland(Song with { Position = 16 }), "Echo", "回声");
        CheckRows(CreateIsland(Song with { Position = 21 }), "Last", "末句");
    }

    [STATestMethod]
    public void Bug203_DuplicateTranslationsAreSkippedButRepeatedChorusLinesAreRetained()
    {
        var echo = Song with { Position = 11 };
        var control = CreateIsland(echo);
        CheckRows(control, "Echo", "Three");
        SettingsManager.SetLyricsSecondaryLineSettings(new([LyricsSecondaryLineMode.NextLine]));
        control.UpdateSongInfo(echo);
        CheckRows(control, "Echo", "Echo");
    }

    [STATestMethod]
    [DataRow(LayoutOrientation.Horizontal)]
    [DataRow(LayoutOrientation.Vertical)]
    public void Bug205_SecondRowKeepsItsViewportThroughResizeAndModeChanges(LayoutOrientation orientation)
    {
        var control = CreateIsland(Song);
        var main = (Border)control.FindName("SongLyricsContainer");
        var secondary = (Border)control.FindName("SongLyricsSecondaryContainer");
        var text = (TextBlock)control.FindName("SongLyricsSecondary");
        var primary = (TextBlock)control.FindName("SongLyrics");
        var title = (TextBlock)control.FindName("SongTitle");
        var surface = (Grid)control.FindName("SongInfoSurface");
        control.DesiredSizeChanged += (_, args) => control.ApplyPrimaryLength(args.Request.PrimaryLength);
        foreach (var scale in new[] { 100, 125, 70, 100 })
        {
            SettingsManager.Current.LayoutLengthScalePercent = scale;
            SettingsManager.Current.LayoutThicknessScalePercent = scale;
            control.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            control.UpdateSongInfo(Song);
            Assert.AreEqual(Visibility.Visible, secondary.Visibility);
            Assert.AreEqual("第一句", text.Text);
            control.ApplyLayout(WindowMode.DynamicIsland, orientation);
            foreach (var dual in new[] { true, false, true })
            {
                SettingsManager.SetTwoLineLyricsEnabled(dual);
                control.UpdateSongInfo(Song);
                control.RefreshDesiredSize();
                var canvas = control.CurrentLayout!.Canvas;
                control.Measure(new Size(canvas.Width, canvas.Height));
                control.Arrange(new Rect(0, 0, canvas.Width, canvas.Height));
                control.UpdateLayout();
                Assert.AreEqual(dual ? 1 : 2, Grid.GetRowSpan(main));
                Assert.AreEqual(dual ? Visibility.Visible : Visibility.Collapsed, secondary.Visibility);
                Assert.IsTrue(main.ActualHeight + 1 >= primary.ActualHeight);
                if (!dual)
                {
                    Assert.AreEqual(title.FontSize, primary.FontSize);
                    continue;
                }
                Assert.AreEqual("第一句", text.Text);
                Assert.IsTrue(main.ActualWidth > 0 && secondary.ActualWidth > 0);
                Assert.AreEqual(main.ActualWidth, secondary.ActualWidth, 1.0);
                Assert.IsTrue(secondary.ActualHeight >= text.FontSize - 1);
                Assert.AreEqual(primary.FontSize, text.FontSize);
                Assert.IsTrue(secondary.ActualHeight + 1 >= text.ActualHeight);
                Assert.IsTrue(main.ActualHeight + secondary.ActualHeight <= surface.ActualHeight + 1);
            }
        }
    }

    [STATestMethod]
    public void Bug547_LargestTextKeepsIslandMetadataAndBothLyricLinesInBounds()
    {
        var control = CreateIsland(Song);
        var first = (TextBlock)control.FindName("SongLyrics");
        var second = (TextBlock)control.FindName("SongLyricsSecondary");
        double small = 0;
        foreach (int percent in new[] { 80, 300, 80 })
        {
            SettingsManager.Current.TaskbarExperience = SettingsManager.Current.TaskbarExperience with
                { MediaFontSizePercent = percent };
            control.ApplyLayout(WindowMode.DynamicIsland, LayoutOrientation.Horizontal);
            foreach (int rows in new[] { 1, 2, 0, 1 })
            {
                SettingsManager.SetTwoLineLyricsEnabled(rows == 2);
                SettingsManager.Current.LyricsEnabled = rows != 0;
                control.UpdateSongInfo(rows == 0 ? Song with { Lyrics = null } : Song);
                control.RefreshDesiredSize();
                control.Measure(new Size(420, 100));
                control.Arrange(new Rect(0, 0, 420, 100));
                control.UpdateLayout();
                if (rows == 0)
                {
                    foreach (string name in new[] { "SongTitle", "SongArtist" })
                    {
                        var line = (TextBlock)control.FindName(name);
                        Assert.IsTrue(line.FontSize * line.FontFamily.LineSpacing <=
                            ((Border)control.FindName(name + "Container")).Height + 1);
                    }
                    continue;
                }
                Assert.IsTrue(first.FontSize * first.FontFamily.LineSpacing <=
                    ((Border)control.FindName("SongLyricsContainer")).Height + 1);
                if (rows == 2) Assert.AreEqual(first.FontSize, second.FontSize);
                else if (percent == 300) Assert.IsTrue(first.FontSize > small);
                else if (small > 0) Assert.AreEqual(small, first.FontSize);
                else small = first.FontSize;
            }
        }
    }

    [STATestMethod]
    public void Bug205_ShortVerticalLyricsCannotShrinkTheNextLayoutPass()
    {
        var song = Song with
        {
            Lyrics = new LyricsResult("Test", LyricsTextParser.Parse("[00:01]I\n[00:03]We", "[00:01]我\n[00:03]我们"))
        };
        var control = CreateIsland(song);
        control.DesiredSizeChanged += (_, args) => control.ApplyPrimaryLength(args.Request.PrimaryLength);
        control.ApplyLayout(WindowMode.DynamicIsland, LayoutOrientation.Vertical);
        var primary = (TextBlock)control.FindName("SongLyrics");
        var secondary = (TextBlock)control.FindName("SongLyricsSecondary");
        var title = (TextBlock)control.FindName("SongTitle");
        var panel = (Grid)control.FindName("SongInfoSurface");
        foreach (var dual in new[] { true, false, true })
        {
            SettingsManager.SetTwoLineLyricsEnabled(dual);
            control.UpdateSongInfo(song);
            for (var i = 0; i < 3; i++)
            {
                control.RefreshDesiredSize();
                Assert.AreEqual(title.FontSize, primary.FontSize);
                Assert.IsTrue(panel.Height + 1 >= primary.FontSize * primary.FontFamily.LineSpacing * (dual ? 2 : 1));
            }
            if (dual) Assert.AreEqual("我", secondary.Text);
        }
    }
}
