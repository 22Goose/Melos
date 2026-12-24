using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Components;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>原生胶囊与面板的视觉约束。 / Visual invariants for the native capsule and expanded player.</summary>
[TestClass]
public sealed class MelosSuiteTests
{
    [TestMethod]
    [DataRow(1600, 800, 1024, 512)]
    [DataRow(100, 200, 100, 200)]
    [DataRow(768, 1024, 768, 1024)]
    [DataRow(960, 960, 960, 960)]
    [DataRow(1024, 2048, 512, 1024)]
    public void FocusCoverIsBoundedAndKeepsItsAspectRatio(int width, int height, int expectedWidth, int expectedHeight)
    {
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
            new byte[width * height * 4], width * 4);
        source.Freeze();
        var data = FocusLyricsWindow.EncodeSleeve(source);
        const string prefix = "data:image/jpeg;base64,";
        StringAssert.StartsWith(data, prefix);
        using var bytes = new System.IO.MemoryStream(Convert.FromBase64String(data[prefix.Length..]));
        var decoded = BitmapFrame.Create(bytes, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.AreEqual(expectedWidth, decoded.PixelWidth);
        Assert.AreEqual(expectedHeight, decoded.PixelHeight);
    }

    [TestMethod]
    public void RevealStartsAtCapsuleEvenOnClampedSecondaryMonitors()
    {
        foreach (var edge in Enum.GetValues<TaskbarEdge>())
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
        foreach (double position in new[] { 0, .12, .5, .8, 1 })
        {
            bool side = edge is TaskbarEdge.Left or TaskbarEdge.Right;
            var card = new Rect(-2304, -432, 636 * scale, 224 * scale);
            var seed = new Rect(card.Left + (side ? 0 : 332 * scale * position),
                                card.Top + (side ? 188 * scale * position : 0),
                                (side ? 36 : 304) * scale, 36 * scale);
            var pivot = TaskbarPopupPlacement.PanelPivot(seed, card, edge);
            Assert.AreEqual(side ? (edge == TaskbarEdge.Left ? 0 : 1) : position, pivot.X, .00001);
            Assert.AreEqual(side ? position : (edge == TaskbarEdge.Top ? 0 : 1), pivot.Y, .00001);
        }
    }

    [TestMethod]
    public void CompanionCalmsWithoutDimmingPastTenMinutes()
    {
        Assert.AreEqual(0d, TaskBarMediaControl.CompanionDepth(30));
        Assert.AreEqual(.2, TaskBarMediaControl.CompanionDepth(60), 1e-8);
        Assert.AreEqual(1d, TaskBarMediaControl.CompanionDepth(600));
        Assert.AreEqual(1d, TaskBarMediaControl.CompanionDepth(28800));
        double previous = 0;
        for (int s = 0; s <= 600; s++)
        {
            double value = TaskBarMediaControl.CompanionDepth(s);
            Assert.IsTrue(value >= previous && value - previous < .011);
            previous = value;
        }
    }

    [TestMethod]
    public void PrimaryActionHasLegibleInkOnBothPaperAndNightCovers()
    {
        foreach (var color in new[] { Colors.Wheat, Colors.OrangeRed, Colors.Teal, Colors.Black, Colors.White })
        foreach (bool day in new[] { false, true })
        {
            var raw = PanelColorFieldPolicy.BuildFromColor(color, null, day, true);
            var surface = PanelColorFieldPolicy.FinishAlbumSurface(raw);
            Assert.AreEqual(raw.IsLightSurface, surface.IsLightSurface);
            foreach (var stop in new[] { surface.OrbButtonStart, surface.OrbButtonEnd })
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(stop, surface.OrbButtonInk) >= 7);
        }
    }

    [TestMethod]
    public void Bug458_BilingualEdgeRowsStayInOrderAndSeekToTheVisibleLine()
    {
        var document = LyricsTextParser.Parse("[00:01]First\n[00:04]Second\n[00:07]Third\n[00:10]Last",
            "[00:01]第一句\n[00:04]第二句\n[00:07]第三句\n[00:10]最后一句");
        var lines = document.Lines;
        Assert.AreEqual(4, lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            var rows = TaskbarFullPanelWindow.ResolveContextLyricLines(document, lines[i], lines[i].Start);
            Assert.AreSame(i == 0 ? null : lines[i - 1], rows.Previous);
            Assert.AreSame(i == 3 ? null : lines[i + 1], rows.Next);
            Assert.AreSame(i == 0 ? lines[2] : i == 3 ? lines[1] : null, rows.Edge);
        }
    }

    [TestMethod]
    [DataRow("[00:01]Single")]
    [DataRow("[00:01]First\n[00:02]Second")]
    public void Bug458_ShortSongsHaveNoDuplicateEdgeRow(string lyrics)
    {
        var document = LyricsTextParser.Parse(lyrics, null);
        Assert.IsTrue(document.Lines.Count > 0);
        foreach (var line in document.Lines)
            Assert.IsNull(TaskbarFullPanelWindow.ResolveContextLyricLines(document, line, line.Start).Edge);
    }
}
