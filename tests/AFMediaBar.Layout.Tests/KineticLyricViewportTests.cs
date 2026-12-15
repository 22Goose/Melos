using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class KineticLyricViewportTests
{
    private const string LongLine = "明月几时有把酒问青天不知天上宫阙今夕是何年我欲乘风归去又恐琼楼玉宇高处不胜寒";
    private const string NextLine = "春江潮水连海平海上明月共潮生滟滟随波千万里";

    [STATestMethod]
    public void Bug480_PausedSeekDoesNotSlideTheNewLineOutOfViewAfterChangingDisplays()
    {
        var stage = CreateStage();
        var root = new Grid { UseLayoutRounding = true, Children = { stage } };
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 1 })
        {
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            stage.SetLine(LongLine, false);
            stage.SetProgress(0.8, true, true, 0.65);
            Arrange(root, 300);
            Assert.IsTrue(stage.CurrentLineWidth > 500);

            // The jump sets the next line and its position in one turn. A paused
            // player will not deliver a later frame to correct the offset.
            stage.SetLine(NextLine, false);
            stage.SetProgress(0.75, true, true, 0.65);
            Arrange(root, 300);
            var start = FirstToken(stage).TranslatePoint(default, stage).X;
            var end = start + stage.CurrentLineWidth;
            Assert.AreEqual(stage.ActualWidth - 10, end, 1, $"Scale {scale}: start={start}, end={end}");
            Assert.AreEqual(0.75, stage.Progress);
        }
    }

    [STATestMethod]
    public void Bug480_NarrowLyricViewportKeepsTheEdgeFadeWithinItsBounds()
    {
        var stage = CreateStage();
        var root = new Grid { Children = { stage } };
        VisualTreeHelper.SetRootDpi(root, new DpiScale(1.5, 1.5));
        stage.SetLine(LongLine, false);
        stage.SetProgress(0.4, true, true, 0.65);
        foreach (double width in new[] { 300, 82, 48, 300 })
        {
            Arrange(root, width);
            var mask = (LinearGradientBrush)stage.OpacityMask;
            Assert.AreEqual(stage.ActualWidth, mask.EndPoint.X, 0.01);
            Assert.IsTrue(mask.GradientStops.All(stop => stop.Offset is >= 0 and <= 1));
        }
    }

    [STATestMethod]
    public void Bug480_TrimmedChineseLyricsUseDisplayedOffsetsAndRetainWordTiming()
    {
        var line = new LyricLine(0, 4, "　月光 ")
        {
            Words = [new LyricWord(0, 3, "月"), new LyricWord(3, 4, "光")]
        };
        var content = LyricLanguagePresentationPolicy.ResolveLine(line, LyricsLanguageMode.Bilingual);
        var stage = CreateStage();
        stage.SetLine(content.PrimaryText, false, content.TimingLine);
        Arrange(stage, 300);
        Assert.AreEqual("月", FirstToken(stage).Text);
        Assert.AreEqual(0.5, stage.ResolveProgress(line, 3)!.Value, 0.01);
    }

    private static KineticLyricPresenter CreateStage() => new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        LyricFontFamily = AppearanceSettings.CreateFontFamily(AppearanceSettings.Default.ResolvePlayerFontFamilySource("Microsoft YaHei UI"))
    };

    private static void Arrange(FrameworkElement root, double width)
    {
        var bounds = new Size(width, 48);
        root.Measure(bounds);
        root.Arrange(new Rect(bounds));
        root.UpdateLayout();
    }

    private static TextBlock FirstToken(DependencyObject parent)
    {
        while (parent is not TextBlock)
            parent = VisualTreeHelper.GetChild(parent, 0);
        return (TextBlock)parent;
    }
}
