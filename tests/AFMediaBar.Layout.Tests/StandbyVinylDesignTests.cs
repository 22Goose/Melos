using System.Windows;
using System.Xml.Linq;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Settings;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Services;
using AFMediaBar.Components;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Views.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证待机唱片的实际绘制、复用与回退。 / Checks the rendered standby label and its fallback.</summary>
[TestClass, DoNotParallelize]
public sealed class StandbyVinylDesignTests
{
    [STATestMethod]
    public void CardPreviewKeepsMonochromeFallbackAndPreservesUserColors()
    {
        var preview = new CardSettingsPreview();
        var layout = CardPreviewLayout.ForDesktop(DesktopCardSettings.Default);
        var vinyl = (Viewbox)preview.FindName("Vinyl");
        var artwork = (ImageBrush)preview.FindName("ArtworkBrush");
        var cover = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 20, 40, 225, 255 }, 4);
        preview.Update(layout, PlayerVisualTheme.SolidColor, Brushes.Maroon, Brushes.White, cover, "Test", null);
        Assert.AreSame(cover, artwork.ImageSource);
        Assert.AreEqual(Visibility.Collapsed, vinyl.Visibility);
        if (!SystemParameters.HighContrast)
            Assert.AreSame(Brushes.Maroon, ((Border)preview.FindName("Surface")).Background);

        preview.Update(layout, PlayerVisualTheme.Default, Brushes.Maroon, Brushes.White, null, null, null);
        Assert.IsNull(artwork.ImageSource);
        Assert.AreEqual(Visibility.Visible, vinyl.Visibility);
        preview.Measure(new Size(500, 110));
        preview.Arrange(new Rect(0, 0, 500, 110));
        preview.UpdateLayout();
        var body = (Grid)preview.FindName("Body");
        Assert.IsTrue(body.ActualHeight > 64 && body.ActualWidth > 24);
        Assert.IsInstanceOfType<VinylPlaceholder>(preview.FindName("SampleRecord"));
        if (!SystemParameters.HighContrast) AssertNeutral(body);
    }

    [STATestMethod]
    public void LargePreviewLabelsFitAlongsideTheCardAtBothWidths()
    {
        var layout = CardPreviewLayout.ForPanel(TaskbarFullPanelSettings.Full, FullPanelPresentationSettings.Default, true);
        var preview = new CardSettingsPreview();
        preview.Resources["Loc." + layout.TitleKey] = "Panoramic cover";
        preview.Resources["Loc." + layout.HintKey] = "Select a part to edit.";
        preview.Update(layout, PlayerVisualTheme.Default, Brushes.Black, Brushes.White, null, null, null);
        preview.FitPageHeight(300);
        var heading = (TextBlock)preview.FindName("LayoutTitle");
        var hint = (TextBlock)preview.FindName("Hint");
        heading.FontSize = 28;
        hint.FontSize = 24;
        Assert.AreEqual("Panoramic cover", heading.Text);
        Assert.AreEqual("Select a part to edit.", hint.Text);
        foreach (int width in new[] { 500, 396, 500 })
        {
            preview.Measure(new Size(width, double.PositiveInfinity));
            preview.Arrange(new Rect(0, 0, width, preview.DesiredSize.Height));
            preview.UpdateLayout();
            var stage = (FrameworkElement)preview.FindName("Stage");
            double right = stage.TranslatePoint(new Point(stage.ActualWidth, 0), preview).X;
            foreach (var label in new[] { heading, hint })
            {
                var origin = label.TranslatePoint(new Point(), preview);
                Assert.IsTrue(origin.X >= right && origin.X + label.ActualWidth <= width);
                Assert.IsTrue(origin.Y >= 0 && origin.Y + label.ActualHeight <= preview.ActualHeight);
            }
        }
    }

    [STATestMethod]
    public void DefaultThemeSampleIsNeutralWithoutArtwork()
    {
        var sample = new PanelThemeSwatch();
        sample.Measure(new Size(80, 40));
        sample.Arrange(new Rect(0, 0, 80, 40));
        AssertNeutral(sample);
    }

    [STATestMethod]
    [DataRow("StandbySleeveVisual", 256, 128.0)]
    [DataRow("SquareStandbySleeve", 272, 112.5)]
    [DataRow("WideStandbySleeve", 236, 105.0)]
    public void Bug418_BlankSleeveBalancesTheRecordWithinItsOwnContentArea(string name, int size, double center)
    {
        var (width, pixels) = RenderDesktopSleeve(name, size, playing: true, highContrast: false);
        // Measure the bright paper label through the spindle, independent of the rotation mark.
        int sampleX = (int)(width * 0.44);
        var label = Enumerable.Range(0, width).Where(y => pixels[(y * width + sampleX) * 4] > 140).ToArray();
        Assert.IsTrue(label.Length > 50, name);
        Assert.AreEqual(center, (label.First() + label.Last() + 1) / 4.0, 1.5, name);
        if (name == "SquareStandbySleeve")
        {
            // The utility row ends at 36 DIP. The tonearm and platter must leave this strip clear.
            int brightest = Enumerable.Range(0, 72 * width).Max(i => pixels[i * 4]);
            Assert.IsTrue(brightest < 95, "Hardware crosses the toolbar.");
        }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug423_WideSleeveLeavesBothSourceAndTitleClear(bool playing)
    {
        // System-color outlines expose the actual geometry without depending on the chosen contrast colors.
        var (width, pixels) = RenderDesktopSleeve("WideStandbySleeve", 236, playing, highContrast: true);
        int stride = width * 4;
        var background = pixels.AsSpan(0, stride - 16); // Omit the right divider.
        for (int y = 0; y < width; y++)
        {
            if (y < 26 * 2 || y >= 184 * 2)
                Assert.IsTrue(pixels.AsSpan(y * stride, background.Length).SequenceEqual(background),
                    $"Turntable overlaps text at {y / 2.0} DIP.");
        }
    }

    private static (int Width, byte[] Pixels) RenderDesktopSleeve(string name, int size, bool playing, bool highContrast)
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Windows/DesktopMusicCardWindow.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var node = XDocument.Load(path).Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
        var tag = new XElement(XName.Get(nameof(StandbySleeveArt), "clr-namespace:AFMediaBar.Components;assembly=AFMediaBar"),
            node.Attributes().Where(a => a.Name.Namespace == XNamespace.None));
        var sleeve = (StandbySleeveArt)System.Windows.Markup.XamlReader.Parse(tag.ToString());
        sleeve.IsConnected = true;
        sleeve.IsPlaying = playing;
        sleeve.TonearmEngagement = playing ? 1 : 0.35;
        sleeve.HighContrastMode = highContrast;
        sleeve.Measure(new Size(size, size));
        sleeve.Arrange(new Rect(0, 0, size, size));
        int width = size * 2;
        var image = new RenderTargetBitmap(width, width, 192, 192, PixelFormats.Pbgra32);
        image.Render(sleeve);
        var pixels = new byte[width * width * 4];
        image.CopyPixels(pixels, width * 4, 0);
        return (width, pixels);
    }

    [STATestMethod]
    [DataRow(false, false, false, 0.0)]
    [DataRow(true, false, false, 0.35)]
    [DataRow(true, true, false, 1.0)]
    [DataRow(true, true, true, 1.0)]
    public void Bug402_RealSleeveStaysNeutralWithTheArmParkedOrPlaying(
        bool connected, bool playing, bool focus, double engagement)
    {
        var sleeve = new StandbySleeveArt
        {
            IsConnected = connected,
            IsPlaying = playing,
            UseFocusPalette = focus,
            TonearmEngagement = engagement,
            SheenAngle = playing ? 58 : 0
        };
        sleeve.Measure(new Size(224, 224));
        sleeve.Arrange(new Rect(0, 0, 224, 224));
        sleeve.UpdateLayout();
        AssertNeutral(sleeve);
    }

    [TestMethod]
    public void Bug402_DefaultStageDoesNotBorrowColorWithoutACover()
    {
        var stage = PanelColorFieldPolicy.Resolve(null, Colors.OrangeRed, Colors.Blue);
        foreach (var property in typeof(PanelColorFieldPolicy.ColorFieldPalette).GetProperties())
        {
            if (property.GetValue(stage) is Color c)
                Assert.IsTrue(c.R == c.G && c.G == c.B, $"{property.Name} was {c}.");
        }

        var custom = PanelColorFieldPolicy.Resolve(null, Colors.OrangeRed, Colors.Blue, followArtwork: false);
        Assert.AreNotEqual(custom.Orb1Core.R, custom.Orb1Core.B, "An explicitly selected accent must keep its hue.");
    }

    private static void AssertNeutral(FrameworkElement element)
    {
        var size = element.RenderSize;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(2 * size.Width), (int)Math.Ceiling(2 * size.Height),
            192, 192, PixelFormats.Pbgra32);
        var frame = new DrawingVisual();
        using (var dc = frame.RenderOpen())
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(size));
        bitmap.Render(frame);
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        int light = 0, dark = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] != pixels[i + 1] || pixels[i] != pixels[i + 2])
                Assert.Fail($"Colored fallback pixel at {i % stride / 4}, {i / stride}.");
            if (pixels[i + 3] < 200) continue;
            if (pixels[i] > 190) light++;
            if (pixels[i] < 60) dark++;
        }
        Assert.IsTrue(light > 25 && dark > 300, "The image must contain both the label and the disc.");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug323_DemoUsesGraysWithoutDesaturatingAnActualCover(bool dark)
    {
        var original = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings();
            var demo = CapsuleAlbumPreview.Create(null, dark, 90);
            static bool Neutral(Color color) => color.R == color.G && color.G == color.B;
            Assert.IsTrue(((GradientBrush)demo.Backdrop).GradientStops.All(s => Neutral(s.Color)));
            foreach (var brush in new[] { demo.Border, demo.Ink, demo.Bar })
                Assert.IsTrue(Neutral(((SolidColorBrush)brush).Color));
            var art = BitmapSource.Create(40, 40, 96, 96, PixelFormats.Bgra32, null,
                Enumerable.Repeat(0xFF1FBBA4u, 40 * 40).ToArray(), 40 * 4);
            art.Freeze();
            var track = CapsuleAlbumPreview.Create(art, dark, 90);
            Assert.IsTrue(((GradientBrush)track.Backdrop).GradientStops.Any(s => !Neutral(s.Color)));
        }
        finally
        {
            SettingsManager.Current = original;
        }
    }

    [STATestMethod]
    [DataRow(28)]
    [DataRow(48)]
    public void Bug323_GrayscaleLabelAndSpindleStayCenteredAtEveryDesktopScale(int dip)
    {
        var disc = new VinylPlaceholder();
        disc.ApplyAppearance(highContrast: false);
        disc.Measure(new Size(dip, dip));
        disc.Arrange(new Rect(0, 0, dip, dip));
        disc.UpdateLayout();

        foreach (int dpi in new[] { 96, 120, 144, 168, 192 })
        {
            int size = dip * dpi / 96;
            var bitmap = new RenderTargetBitmap(size, size, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(disc);
            byte[] pixels = new byte[size * size * 4];
            bitmap.CopyPixels(pixels, size * 4, 0);
            int center = 4 * (size / 2 * size + size / 2);
            Assert.IsTrue(pixels[center + 3] > 245 && pixels[center + 2] < 95, $"Spindle at {size}px");
            int label = 0, x = 0, y = 0;
            for (int p = 0; p < size * size; p++)
            {
                int i = p * 4;
                Assert.IsTrue(pixels[i] == pixels[i + 1] && pixels[i] == pixels[i + 2], $"Tint at {size}px, pixel {p}");
                if (pixels[i] < 170) continue;
                label++;
                x += p % size;
                y += p / size;
            }
            Assert.IsTrue(label > size * size * .067 && label < size * size * .105, $"Label pixels: {label} at {size}px");
            Assert.AreEqual((size - 1) / 2d, (double)x / label, .25);
            Assert.AreEqual((size - 1) / 2d, (double)y / label, .25);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug315_NeutralRimSeparatesTheRecordFromBothTaskbars(bool dark)
    {
        var rim = (SolidColorBrush)VinylPlaceholder.RimBrush(dark, false, false);
        Assert.AreEqual(rim.Color.R, rim.Color.G);
        Assert.AreEqual(rim.Color.R, rim.Color.B);
        foreach (var backdrop in new[] { CapsuleContrastPolicy.ReferenceTaskbar(true), CapsuleContrastPolicy.ReferenceTaskbar(false) })
        {
            Assert.AreEqual(backdrop.R, backdrop.G);
            Assert.AreEqual(backdrop.R, backdrop.B);
            var edge = CapsuleContrastPolicy.Composite(rim.Color, backdrop);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(edge, backdrop) >= 3);
        }
    }

    [STATestMethod]
    public void Bug315_RemountReusesOneFrozenDrawingAndRestoresTheConnectedCover()
    {
        var preview = new VinylPlaceholder();
        preview.ApplyAppearance(highContrast: false);
        var record = (DrawingBrush)preview.PlaceholderDiscSurface.Fill;
        Assert.IsTrue(record.IsFrozen);
        var disc = new VinylPlaceholder();
        var slot = new Border();
        for (int i = 0; i < 8; i++)
        {
            slot.Child = disc;
            disc.ApplyAppearance(highContrast: false);
            slot.Measure(new Size(28, 28));
            slot.Arrange(new Rect(0, 0, 28, 28));
            Assert.AreSame(record, disc.PlaceholderDiscSurface.Fill);
            Assert.IsFalse(disc.IsHitTestVisible);
            disc.ApplyAppearance(highContrast: true);
            Assert.AreNotSame(record, disc.PlaceholderDiscSurface.Fill);
            disc.ApplyAppearance(highContrast: false);
            Assert.AreSame(record, disc.PlaceholderDiscSurface.Fill);
            Assert.AreEqual(1, disc.Children.Count);
            slot.Child = null;
        }
    }

    [STATestMethod]
    public void Bug315_ContrastStandbyUsesSystemPairsWithoutAGradientOrPrintedMark()
    {
        var disc = new VinylPlaceholder();
        disc.ApplyAppearance(highContrast: true);
        var contrast = (DrawingBrush)disc.PlaceholderDiscSurface.Fill;
        Assert.IsTrue(contrast.IsFrozen);
        var layers = ((DrawingGroup)contrast.Drawing).Children.Cast<GeometryDrawing>().ToArray();
        Assert.AreEqual(6, layers.Length);
        Assert.AreSame(SystemColors.WindowTextBrush, layers[0].Brush);
        Assert.AreSame(SystemColors.WindowBrush, layers[1].Pen.Brush);
        Assert.AreSame(SystemColors.WindowBrush, layers[2].Pen.Brush);
        Assert.AreSame(SystemColors.WindowBrush, layers[3].Brush);
        Assert.AreSame(SystemColors.HighlightBrush, layers[4].Brush);
        Assert.AreSame(SystemColors.HighlightTextBrush, layers[5].Brush);
        disc.ApplyAppearance(highContrast: true);
        Assert.AreSame(contrast, disc.PlaceholderDiscSurface.Fill);
        Assert.AreEqual(1, disc.Children.Count);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug327_NeutralCapsuleHasNoTintInAnyProgressOrPlaybackState(bool dark)
    {
        var accent = CapsuleContrastPolicy.CoverlessAccent;
        static void Gray(Color c) => Assert.IsTrue(c.R == c.G && c.G == c.B, c.ToString());
        Gray(accent);
        var (primary, secondary, core, scrim) = CapsuleGlowPolicy.ResolveKineticStagePalette(accent, null, false, dark);
        foreach (var color in new[] { primary, secondary, core, scrim }) Gray(color);
        foreach (bool focus in new[] { true, false })
        {
            var rail = CapsuleGlowPolicy.ResolveProgressRailPalette(accent, null, dark, false, focus);
            foreach (var color in new[] { rail.Tail, rail.Body, rail.Tip, rail.TrackStart, rail.TrackEnd,
                rail.TipSheen, rail.RimStart, rail.RimEnd, rail.GlowStart, rail.GlowEnd }) Gray(color);
        }
        foreach (bool playing in new[] { true, false })
        foreach (bool hover in new[] { true, false })
            Gray(CapsuleGlowPolicy.ResolveBackgroundColor(true, playing, hover, dark));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug327_MissingCoverSharesThePreviewAndReleasesThePreviousColor(bool dark)
    {
        var original = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings();
            var real = new TaskBarMediaControl();
            real.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            real.ApplyAdaptiveForegroundDecision(new PlayerForegroundDecision(dark, false));
            var preview = new VinylPlaceholder();
            preview.ApplyAppearance(SystemParameters.HighContrast);
            var disc = (VinylPlaceholder)real.FindName("SongImagePlaceholderEmblem");
            var slot = (Border)real.FindName("SongImageBorder");
            var art = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null,
                Enumerable.Repeat(0xFF1FBBA4u, 32 * 32).ToArray(), 128);
            art.Freeze();
            var track = MediaSnapshot.Disconnected with { IsConnected = true, Title = "Test", SourceId = "local.fixture" };
            foreach (bool playing in new[] { true, false })
            {
                real.UpdateSongInfo(track with { Artwork = art, IsPlaying = playing });
                Assert.AreNotEqual(Visibility.Visible, disc.Visibility);
                if (!SystemParameters.HighContrast)
                    Assert.AreNotEqual(CapsuleContrastPolicy.CoverlessAccent, real.GetEffectiveAccentColor());

                real.UpdateSongInfo(track with { IsPlaying = playing });
                real.ApplyAppearanceSettings();
                Assert.AreEqual(Visibility.Visible, disc.Visibility);
                Assert.AreSame(preview.PlaceholderDiscSurface.Fill, disc.PlaceholderDiscSurface.Fill);
                Assert.AreSame(VinylPlaceholder.RimBrush(dark, SystemParameters.HighContrast, false), slot.BorderBrush);
                if (!SystemParameters.HighContrast)
                    Assert.AreEqual(CapsuleContrastPolicy.CoverlessAccent, real.GetEffectiveAccentColor());
            }
        }
        finally { SettingsManager.Current = original; }
    }

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void Bug332_TrackAndIdleReuseTheRecordAndTransparentArtworkNeverShowsIt(bool dark, bool highContrast)
    {
        var track = new VinylPlaceholder();
        var idle = new VinylPlaceholder();
        var frame = new Border { Child = track };
        DisplayModesPage.ApplyPreviewCover(new Border { Child = idle }, idle, null, dark, highContrast);
        var art = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, new byte[64], 16);
        for (int i = 0; i < 2; i++)
        {
            DisplayModesPage.ApplyPreviewCover(frame, track, null, dark, highContrast);
            Assert.IsNull(frame.Background);
            Assert.AreEqual(Visibility.Visible, track.Visibility);
            Assert.AreSame(idle.PlaceholderDiscSurface.Fill, track.PlaceholderDiscSurface.Fill);
            Assert.AreSame(VinylPlaceholder.RimBrush(dark, highContrast, false), frame.BorderBrush);

            DisplayModesPage.ApplyPreviewCover(frame, track, art, dark, highContrast);
            Assert.AreEqual(Visibility.Collapsed, track.Visibility);
            var brush = (ImageBrush)frame.Background;
            Assert.AreSame(art, brush.ImageSource);
            Assert.AreEqual(Stretch.UniformToFill, brush.Stretch);
            DisplayModesPage.ApplyPreviewCover(frame, track, art, !dark, highContrast);
            Assert.AreSame(brush, frame.Background);
        }
    }

    [STATestMethod]
    public void Bug366_SwappingAndRemovingArtworkClearsDetachedCapsuleBrushes()
    {
        var disc = new VinylPlaceholder();
        var frame = new Border { Child = disc };
        var first = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        var second = first.Clone();
        var external = new ImageBrush(first);
        void Show(ImageSource? cover) => DisplayModesPage.ApplyPreviewCover(frame, disc, cover, true, false);

        Show(first);
        var old = (ImageBrush)frame.Background;
        Show(second);
        Assert.IsNull(old.ImageSource);
        var latest = (ImageBrush)frame.Background;
        Assert.AreSame(second, latest.ImageSource);
        Show(null);
        Assert.IsNull(latest.ImageSource);
        Assert.IsNull(frame.Background);
        Assert.AreEqual(Visibility.Visible, disc.Visibility);
        Assert.AreSame(first, external.ImageSource);
    }

    [STATestMethod]
    public void Bug366_CardDropsArtworkAndTrackLabelsBeforeItIsRenderedAgain()
    {
        var preview = new CardSettingsPreview();
        var layout = CardPreviewLayout.ForDesktop(DesktopCardSettings.Default);
        var art = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, new byte[64], 16);
        var brush = (ImageBrush)((Border)preview.FindName("Artwork")).Background;
        var vinyl = (Viewbox)preview.FindName("Vinyl");
        for (int i = 0; i < 2; i++)
        {
            preview.Update(layout, PlayerVisualTheme.Default, Brushes.Black, Brushes.White, art, "A", "B");
            Assert.AreSame(art, brush.ImageSource);
            Assert.AreEqual(Visibility.Collapsed, vinyl.Visibility);
            preview.ReleaseMedia();
            Assert.IsNull(brush.ImageSource);
            Assert.AreEqual(Visibility.Visible, vinyl.Visibility);
            Assert.AreEqual("", ((TextBlock)preview.FindName("Heading")).Text);
            Assert.AreEqual("", ((TextBlock)preview.FindName("Detail")).Text);
            Assert.AreEqual("", System.Windows.Automation.AutomationProperties.GetHelpText(
                (Button)preview.FindName("Caption")));
        }
    }

    [STATestMethod]
    public void Bug366_RetainedThemeDrawingReleasesItsCoverWhileOffscreen()
    {
        var swatch = new PanelThemeSwatch();
        var art = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
        swatch.Source = art;
        swatch.Measure(new Size(80, 40));
        swatch.Arrange(new Rect(0, 0, 80, 40));
        var drawing = VisualTreeHelper.GetDrawing(swatch);
        var brush = BrushesIn(drawing).Single();
        Assert.AreSame(art, brush.ImageSource);
        swatch.Source = null;
        Assert.IsNull(brush.ImageSource);

        static IEnumerable<ImageBrush> BrushesIn(Drawing item)
        {
            if (item is GeometryDrawing { Brush: ImageBrush image }) yield return image;
            if (item is DrawingGroup group)
                foreach (Drawing child in group.Children)
                    foreach (var brush in BrushesIn(child))
                        yield return brush;
        }
    }

    [TestMethod]
    public void Bug323_OnlyTheRealRecordRemainsInTheStandbyPreview()
    {
        var sample = new CapsulePreviewLayout([TaskbarRestComponent.Artwork], false, false, true);
        Assert.IsTrue(sample.IsRecordOnly);
        Assert.IsFalse((sample with { Vertical = true }).IsRecordOnly);
        Assert.IsFalse((sample with { Idle = false }).IsRecordOnly);
        Assert.IsFalse((sample with { Parts = [] }).IsRecordOnly);
        Assert.IsFalse((sample with { Parts = [TaskbarRestComponent.Volume] }).IsRecordOnly);
        Assert.IsFalse((sample with { Parts = [TaskbarRestComponent.Artwork, TaskbarRestComponent.Volume] }).IsRecordOnly);

        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/DisplayModesPage.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var elements = XDocument.Load(path).Descendants().ToList();
        Assert.IsFalse(elements.Any(e => (string?)e.Attribute(x + "Name") == "IdleContext"));
        var material = elements.Single(e => (string?)e.Attribute(x + "Key") == "MaterialReference");
        foreach (var stop in material.Elements())
        {
            var color = (Color)ColorConverter.ConvertFromString(stop.Attribute("Color")!.Value);
            Assert.AreEqual(color.R, color.G);
            Assert.AreEqual(color.R, color.B);
        }
    }
}
