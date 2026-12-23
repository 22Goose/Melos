using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AFMediaBar.Components;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class PanelColorFieldPolicyTests
{
    [TestMethod]
    [DataRow(0x162731, 14)]
    [DataRow(0x16587D, 24)]
    public void Bug464_DarkPortraitKeepsCoherentBlueTypeEvenOnSmallThumbnails(int rgb, int letters)
    {
        var print = Rgb(rgb);
        var art = CreateArtwork((x, y) =>
            y == 31 && Math.Abs(x - 18) * 2 < letters ? print :
            x is >= 11 and < 24 && y is >= 8 and < 24 ? Rgb(0xBC906D) : Rgb(0x1A1A1A));
        var raw = PanelColorFieldPolicy.Resolve(art, Colors.Tan);
        Assert.IsNotNull(raw.PrintInk);
        var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, raw.PrintInk);
        Assert.IsFalse(field.IsLightSurface);
        Assert.IsNull(field.AccentHighlight);
        foreach (var stop in new[] { field.FieldStart, field.FieldMid, field.FieldEnd,
                     field.Orb1Core, field.Orb2Core, field.Orb3Core, field.LyricSung })
        {
            Assert.IsTrue(stop.B > stop.R + 22, $"Expected clean blue, got {stop}.");
            Assert.IsTrue(OklchColor.HueDistance(OklchColor.FromColor(print).H, OklchColor.FromColor(stop).H) < 16);
        }
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricSung, field.Orb2Core) >= 5);
    }

    [TestMethod]
    public void Bug464_MarginalNoiseOrAFullWarmBackdropCannotChooseTheInk()
    {
        var warm = Rgb(0xBD895D);
        foreach (bool full in new[] { false, true })
        {
            var art = CreateArtwork((x, y) => y == 31 && (full || x % 2 == 0) ? Rgb(0x206AAF) :
                full || (x is >= 11 and < 24 && y is >= 8 and < 24) ? warm : Rgb(0x171717));
            var raw = PanelColorFieldPolicy.Resolve(art, Colors.Gray);
            Assert.IsNull(raw.PrintInk);
            Assert.IsTrue(raw.FieldMid.R > raw.FieldMid.B);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug465_PaperFrameCarriesItsPrintedInkButAnOpenSkyDoesNot(bool frame)
    {
        var paper = Rgb(0xE6DCCC);
        var red = Rgb(0xAD3334);
        var art = CreateArtwork((x, y) =>
            y is >= 2 and <= 5 && x is >= 14 and < 22 ? red :
            y < 10 || (frame && (x < 4 || x >= 32 || y >= 27)) ? paper :
            x < 17 ? Rgb(0xC79050) : Rgb(0x493A2C));
        var raw = PanelColorFieldPolicy.Resolve(art, Colors.Gray);
        Assert.AreEqual(frame, raw.IsLightSurface);
        Assert.AreEqual(frame, raw.PrintInk.HasValue);
        if (!frame) return;

        var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, raw.PrintInk);
        Assert.IsTrue(field.FieldMid.R > field.FieldMid.B + 12);
        Assert.IsTrue(field.LyricSung.R > field.LyricSung.G + 50);
        Assert.IsTrue(OklchColor.HueDistance(OklchColor.FromColor(field.LyricSung).H, OklchColor.FromColor(red).H) < 10);
        foreach (var stop in new[] { field.FieldStart, field.FieldMid, field.FieldEnd, field.Orb1Core, field.Orb2Core, field.Orb3Core })
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricSung, stop) >= 5.8);
    }

    [TestMethod]
    public void Bug460_WarmProgressPigmentColorsWordsWithoutRepaintingDarkBlueField()
    {
        var navy = Rgb(0x1B2633);
        var ember = Rgb(0xE34825);
        var sleeve = CreateArtwork((_, y) => y switch
        {
            < 7 => navy,
            >= 15 and < 19 => ember,
            _ => Rgb(0x111113)
        });
        var raw = PanelColorFieldPolicy.Resolve(sleeve, Colors.Gray);
        var rail = CapsuleGlowPolicy.ExtractArtworkProgressColors(sleeve);
        Assert.IsTrue(rail is { IsChromatic: true });
        var pigment = rail.Value.Primary;
        var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, pigment);
        var body = OklchColor.FromColor(field.FieldMid);
        Assert.IsTrue(field.AccentSeparation > .35, "Keep the complementary wash local on both cards.");
        Assert.IsTrue(body.C > .043 && OklchColor.HueDistance(body.H, OklchColor.FromColor(navy).H) < 15,
            $"Expected navy, got {field.FieldMid}, pigment {pigment}");
        Assert.IsTrue(OklchColor.HueDistance(OklchColor.FromColor(pigment).H, OklchColor.FromColor(ember).H) < 15);
        Assert.IsTrue(OklchColor.FromColor(field.LyricSung).C > .09);
        foreach (var ink in new[] { field.LyricSung, field.LyricPeak, field.LyricHalo, field.LyricUnsung, field.LyricContext })
            Assert.IsTrue(OklchColor.HueDistance(OklchColor.FromColor(ink).H, OklchColor.FromColor(pigment).H) < 6, $"{ink}");

        var cold = PanelColorFieldPolicy.FinishAlbumSurface(raw, navy);
        Assert.AreEqual(field.FieldMid, cold.FieldMid);
        Assert.IsTrue(cold.LyricSung.B > cold.LyricSung.R + 40);
        var soft = PanelColorFieldPolicy.Soften(field);
        Assert.IsTrue(soft.LyricSung.R > soft.LyricSung.B);
    }

    [TestMethod]
    public void Bug653_GoldenSleevesKeepDaylightAndDarkPhotographsKeepTheirDepth()
    {
        foreach (int rgb in new[] { 0xF5D232, 0xFFEE55, 0xCFA336, 0xFFFF00 })
        {
            var art = CreateArtwork(rgb);
            var seed = Rgb(rgb);
            var raw = PanelColorFieldPolicy.ResolveCardStage(art, seed, null, PlayerVisualTheme.Default, false);
            var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, seed);
            Assert.IsTrue(field.IsLightSurface, $"Expected daylight for {seed}");
            var mid = OklchColor.FromColor(field.FieldMid);
            Assert.IsTrue(mid is { L: > .90, C: > .035, H: >= 65 and <= 110 }, $"{mid}");
            Assert.IsTrue(OklchColor.FromColor(field.LyricSung).H is >= 40 and <= 65);
            CheckPaperContrast(field);
            var caption = PanelColorFieldPolicy.ResolvePaperCaption(field, seed, null, field.FieldStart);
            Assert.IsNotNull(caption);
            Assert.IsTrue(OklchColor.FromColor(caption.Value.Title).H is >= 40 and <= 65);
            Assert.IsNotNull(field.PaperRailInk);
            Assert.IsTrue(OklchColor.FromColor(field.PaperRailInk.Value).H is >= 40 and <= 65);
            Assert.AreEqual(PanelColorFieldPolicy.Resolve(art, seed),
                PanelColorFieldPolicy.ResolveCardStage(art, seed, null, PlayerVisualTheme.Default, true));
        }

        var night = CreateArtwork((x, y) => x < 11 ? Rgb(0xFFDF20) : Rgb(0x111110));
        Assert.IsFalse(PanelColorFieldPolicy.ResolveCardStage(night, Colors.Gold, null, PlayerVisualTheme.Default, false).IsLightSurface);
    }

    [TestMethod]
    public void Bug653_LimeAndPinkStayDistinctFromGoldenPaperAndWhiteStaysNeutral()
    {
        foreach (int rgb in new[] { 0xBCCC11, 0xF889BC, 0xFFFBDE, 0xF6F6F7 })
        {
            var seed = Rgb(rgb);
            var raw = PanelColorFieldPolicy.ResolveCardStage(CreateArtwork(rgb), seed, null, PlayerVisualTheme.Default, false);
            var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, seed);
            Assert.IsTrue(field.IsLightSurface, $"{seed}");
            var tint = OklchColor.FromColor(field.FieldMid);
            var ink = OklchColor.FromColor(field.LyricSung);
            Assert.IsTrue(rgb switch
            {
                0xBCCC11 => tint.H is > 113 and < 140 && ink.H > 110,
                0xF889BC => field.UsesCloudPink && ink.L > .90 && ink.C is > .025 and < .075 && OklchColor.HueDistance(ink.H, 0) < 12,
                0xFFFBDE => tint.L > .94 && tint.C > .01,
                _ => tint.C < .01 && ink.C < .01
            }, $"{seed}: {tint}, {ink}");
            if (field.UsesCloudPink) CheckCloudPink(field);
            else CheckPaperContrast(field);
        }
    }

    [TestMethod]
    public void Bug693_NeutralPhotographsStaySilverWithoutOverridingColoredStock()
    {
        PanelColorFieldPolicy.ColorFieldPalette Card(BitmapSource cover)
        {
            var raw = PanelColorFieldPolicy.ResolveCardStage(cover, Colors.Gray, null, PlayerVisualTheme.Default, false);
            return PanelColorFieldPolicy.FinishAlbumSurface(raw);
        }

        var portrait = CreateArtwork((x, y) => x + y < 36 ? Rgb(0x39383F) : Rgb(0xCAC9CC));
        var dark = Card(portrait);
        var light = Card(CreateArtwork(0xF4F4F6));
        Assert.IsTrue(dark.UsesSilverLight && !dark.IsLightSurface);
        Assert.IsTrue(light.UsesSilverLight && light.IsLightSurface);
        Assert.IsTrue(dark.FieldEnd.G < dark.FieldMid.G && dark.FieldMid.G < dark.Orb1Core.G);
        Assert.IsTrue(Card(CreateArtwork(0x252525)).Orb1Core.G < dark.Orb1Core.G);
        CheckPaperContrast(dark);
        CheckPaperContrast(light);
        foreach (int rgb in new[] { 0xFCB7CD, 0xFFE087, 0x41301A, 0x334578 })
            Assert.IsFalse(Card(CreateArtwork(rgb)).UsesSilverLight);
        Assert.IsFalse(Card(CreateArtwork((x, y) => y < 10 ? Rgb(0xEB1141) : Rgb(0x888888))).UsesSilverLight);
        Assert.IsFalse(PanelColorFieldPolicy.ResolveCardStage(portrait, Colors.Gray, null, PlayerVisualTheme.Default, true).UsesSilverLight);
        Assert.IsFalse(PanelColorFieldPolicy.ResolveCardStage(portrait, Colors.Gray, null, PlayerVisualTheme.SolidColor, false).UsesSilverLight);
    }

    [STATestMethod]
    public void Bug693_OnePassLightKeepsItsGradientAndReleasesTheVeilOnThemeChange()
    {
        _ = Application.ResourceAssembly;
        var raw = PanelColorFieldPolicy.ResolveCardStage(CreateArtwork(0x787878), Colors.Gray, null, PlayerVisualTheme.Default, false);
        var field = PanelColorFieldPolicy.FinishAlbumSurface(raw);
        var tile = new System.Windows.Shapes.Rectangle();
        var orbs = new Canvas();
        Assert.IsTrue(SilverLightEffect.Sync(tile, orbs, field, true, true));
        Assert.AreEqual(0d, orbs.Opacity);
        Assert.AreEqual(1d, tile.Opacity);
        var effect = (SilverLightEffect)tile.Effect;
        var size = new Size(360, 160);
        tile.Measure(size);
        tile.Arrange(new Rect(size));
        tile.UpdateLayout();
        foreach (int scale in new[] { 1, 2 })
        {
            int w = 360 * scale, h = 160 * scale;
            var target = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            int[] Draw(double x, double y)
            {
                effect.Move(x, y);
                var pixels = new int[w * h];
                target.Clear();
                target.Render(tile);
                target.CopyPixels(pixels, w * 4, 0);
                return pixels;
            }
            var first = Draw(0, 0);
            var next = Draw(.8, .6);
            int x = w * 9 / 10;
            int top = first[h / 8 * w + x] >> 8 & 255;
            int bottom = first[h * 7 / 8 * w + x] >> 8 & 255;
            Assert.IsTrue(top > bottom + 24 && bottom >= 5, $"top={top}, bottom={bottom}");
            Assert.IsFalse(first.SequenceEqual(next));
            CollectionAssert.AreEqual(first, Draw(0, 0));
            // Broad regions must not collapse into visible, constant 8-bit stripes.
            int mixed = 0;
            for (int y = h / 4; y < h / 2; y++)
            {
                int i = y * w + w / 2;
                if (first.AsSpan(i, 12).ContainsAnyExcept(first[i])) mixed++;
            }
            Assert.IsTrue(mixed > h / 8, $"mixed={mixed}");
        }

        Assert.IsFalse(SilverLightEffect.Sync(tile, orbs, field, true, false));
        Assert.IsNull(tile.Effect);
        Assert.AreEqual(0d, orbs.Opacity);
        Assert.IsTrue(SilverLightEffect.Sync(tile, orbs, field, true, true));
        Assert.IsFalse(SilverLightEffect.Sync(tile, orbs, field, false, true));
        Assert.IsNull(tile.Effect);
        Assert.AreEqual(0d, tile.Opacity);
        Assert.AreEqual(1d, orbs.Opacity);
    }

    [STATestMethod]
    public void Bug694_AlbumSmoothingSoftensStepsWithoutRecoloringOrDoublePainting()
    {
        _ = Application.ResourceAssembly;
        var ink = new SolidColorBrush(Color.FromRgb(32, 64, 128));
        var layer = new Grid { IsHitTestVisible = false };
        var surface = new Border { Background = ink, Child = layer };
        // An exaggerated quantization step behind the lyrics. Only red changes.
        layer.Children.Add(new Border
        {
            Width = 80,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = new SolidColorBrush(Color.FromRgb(44, 64, 128))
        });
        AlbumLightEffect.Sync(surface, layer, true);
        var effect = layer.Effect;
        AlbumLightEffect.Sync(surface, layer, true);
        Assert.IsInstanceOfType<AlbumLightEffect>(effect);
        Assert.AreSame(effect, layer.Effect);
        Assert.AreSame(ink, layer.Background);
        Assert.AreSame(Brushes.Transparent, surface.Background);

        var size = new Size(160, 80);
        surface.Measure(size);
        surface.Arrange(new Rect(size));
        surface.UpdateLayout();
        foreach (int scale in new[] { 1, 2 })
        {
            int w = 160 * scale, h = 80 * scale;
            var target = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var pixels = new int[w * h];
            target.Render(surface);
            target.CopyPixels(pixels, w * 4, 0);
            int center = h / 2 * w + w / 2;
            int Red(int index) => (pixels[index] >> 16) & 255;
            Assert.AreEqual(32, Red(0), 1);
            Assert.AreEqual(44, Red(pixels.Length - 1), 1);
            Assert.IsTrue(Red(center - 1) > 33 && Red(center) < 43);
            for (int i = center - 16; i < center + 16; i++)
            {
                Assert.IsTrue(Math.Abs(Red(i + 1) - Red(i)) <= 4);
                Assert.AreEqual(64, (pixels[i] >> 8) & 255, 1);
                Assert.AreEqual(128, pixels[i] & 255, 1);
            }

            ink.Opacity = .5;
            target.Clear();
            target.Render(surface);
            target.CopyPixels(pixels, w * 4, 0);
            Assert.AreEqual(128, pixels[center - 40] >>> 24, 1);
            Assert.AreEqual(16, Red(center - 40), 1);
            ink.Opacity = 1;
        }

        AlbumLightEffect.Sync(surface, layer, false);
        Assert.IsNull(layer.Effect);
        Assert.IsNull(layer.Background);
        Assert.AreSame(ink, surface.Background);
    }

    [TestMethod]
    public void Bug653_ReflectionStaysInCornerAndReturnsWithoutAJump()
    {
        var rest = TaskbarFullPanelWindow.AlbumReflection(0, 0);
        foreach (double strength in new[] { 0, .55, 1 })
        {
            var start = TaskbarFullPanelWindow.AlbumReflection(0, strength);
            var last = start;
            for (int frame = 1; frame <= 1200; ++frame)
            {
                var p = TaskbarFullPanelWindow.AlbumReflection(frame / 60d, strength);
                Assert.IsTrue(Math.Abs(p.X - .88) <= .050001 && Math.Abs(p.Y - .90) <= .025001);
                Assert.IsTrue((p - last).Length <= .00027 * strength);
                if (strength == 0) Assert.AreEqual(rest, p);
                last = p;
            }
            Assert.IsTrue((last - start).Length < 1e-9);
            Assert.AreEqual(.88 + .05 * strength, TaskbarFullPanelWindow.AlbumReflection(5, strength).X, 1e-9);
        }
    }

    private static void CheckPaperContrast(PanelColorFieldPolicy.ColorFieldPalette field)
    {
        foreach (var bg in new[] { field.FieldStart, field.FieldMid, field.FieldEnd, field.Orb1Core, field.Orb2Core, field.Orb3Core })
        {
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricSung, bg) >= 4.65);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricPeak, bg) >= 4.5);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(field.LyricUnsung, bg), bg) >= 4.5);
        }
    }

    [TestMethod]
    public void Bug653_PastelSleeveKeepsWhitePinkThroughTheSungHighlight()
    {
        var blush = Rgb(0xF1BAD7);
        var rose = Rgb(0xF6BECE);
        var art = CreateArtwork((x, y) => y < 10 && x < 11 ? Rgb(0xADDAF3) : x < 24 ? blush : rose);
        var raw = PanelColorFieldPolicy.Resolve(art, Colors.Gray);
        var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, blush);
        var shade = Rgb(0xF7F1F2);
        // Check the original paper fallback separately from the new white-pink ink.
        var caption = PanelColorFieldPolicy.ResolvePaperCaption(raw, blush, rose, shade);
        Assert.IsNotNull(caption);
        var title = OklchColor.FromColor(caption.Value.Title);
        Assert.IsTrue(title.L > .46 && title.C > .14 && OklchColor.HueDistance(title.H, 355) < 5);
        Assert.IsTrue(OklchColor.FromColor(caption.Value.Artist).C < title.C / 3);
        Assert.IsTrue(field.UsesCloudPink && field.IsLightSurface);
        var sung = OklchColor.FromColor(field.LyricSung);
        var peak = OklchColor.FromColor(field.LyricPeak);
        Assert.IsTrue(sung is { L: > .9, C: > .025 and < .075 } && OklchColor.HueDistance(sung.H, 0) < 12, $"{sung}");
        Assert.IsTrue(peak.L > sung.L && peak.C < sung.C && OklchColor.HueDistance(peak.H, 0) < 12, $"{peak}");
        Assert.IsTrue(field.LyricSung is { R: >= 248, G: >= 210, B: >= 220 } &&
            field.LyricSung.B - field.LyricSung.G < 20 && field.LyricSung.R > field.LyricSung.B);
        CheckCloudPink(field);
        var focus = PanelColorFieldPolicy.Soften(field);
        Assert.IsFalse(focus.UsesCloudPink);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(focus.LyricSung, focus.FieldMid) >= 4.5);
        Assert.AreEqual(raw, PanelColorFieldPolicy.Resolve(art, Colors.Gray));
        Assert.IsNull(PanelColorFieldPolicy.ResolvePaperCaption(raw, null, rose, shade));
        Assert.IsNull(PanelColorFieldPolicy.ResolvePaperCaption(raw, Colors.Gray, rose, shade));
        Assert.IsNull(PanelColorFieldPolicy.ResolvePaperCaption(raw with { PrintInk = rose }, blush, rose, shade));
        Assert.IsNull(PanelColorFieldPolicy.ResolvePaperCaption(raw with { IsLightSurface = false }, blush, rose, shade));
    }

    private static void CheckCloudPink(PanelColorFieldPolicy.ColorFieldPalette field)
    {
        Assert.IsTrue(field.UsesCloudPink && field.IsLightSurface);
        Assert.IsNotNull(field.PaperRailInk);
        foreach (var bg in new[] { field.FieldStart, field.FieldMid, field.FieldEnd, field.Orb1Core, field.Orb2Core, field.Orb3Core })
        {
            Assert.IsTrue(bg.R >= 245 && bg.B >= bg.G && bg.R >= bg.B && bg.G > 160, $"{bg}");
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.DockInkStrong, bg) >= 4.5);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricContext, bg) >= 4.5);
        }
        foreach (var face in new[] { field.LyricSung, field.LyricPeak, field.LyricUnsung, field.OrbButtonStart })
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.DockInkStrong, face) >= 4.5);
    }

    [STATestMethod]
    public void Bug653_CloudPinkPreservesThePaleFaceAndRendersADistinctEdgeAtBothScales()
    {
        var seed = Rgb(0xF4BBDA);
        var field = PanelColorFieldPolicy.FinishAlbumSurface(PanelColorFieldPolicy.Resolve(CreateArtwork(0xE4C6CF), seed), seed);
        CheckCloudPink(field);
        _ = Application.ResourceAssembly; // Register WPF pack URIs even when this test runs in isolation.
        var edge = new AlbumInkContour(field.DockInkStrong);
        Assert.IsTrue(edge.IsFrozen);
        foreach (int scale in new[] { 1, 2 })
        {
            var label = new TextBlock
            {
                Text = "Lover 粉", FontSize = 19, FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(field.LyricSung), Effect = edge
            };
            var host = new Border { Background = new SolidColorBrush(field.FieldMid), Child = label, Padding = new Thickness(4) };
            var size = new Size(160, 42);
            host.Measure(size);
            host.Arrange(new Rect(size));
            host.UpdateLayout();
            var frame = new RenderTargetBitmap(160 * scale, 42 * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            frame.Render(host);
            var pixels = new int[frame.PixelWidth * frame.PixelHeight];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            // Measure actual pixels. The two light colors alone have little contrast.
            int pale = 0, dark = 0;
            foreach (int value in pixels)
            {
                var pixel = Rgb(value);
                if (pixel.G >= field.LyricSung.G - 5) ++pale;
                if (pixel.G < field.FieldMid.G && PanelArtworkPalettePolicy.ContrastRatio(pixel, field.FieldMid) >= 3) ++dark;
            }
            Assert.IsTrue(pale > 40 && dark > 20, $"scale={scale} pale={pale} edge={dark}");
        }
    }

    [TestMethod]
    public void PaperCaptionFitsThePhotographBeneathItAcrossHues()
    {
        var paper = Rgb(0xFCF9F8);
        var field = PanelColorFieldPolicy.Resolve(CreateArtwork((_, _) => paper), Colors.Gray);
        var darkBand = PanelColorFieldPolicy.Resolve(CreateArtwork((_, y) =>
            y is >= 26 and <= 30 ? Rgb(0x21232F) : paper), Colors.Gray);
        Assert.IsNotNull(darkBand.SleeveBand);
        Assert.AreEqual(Rgb(0x21232F), darkBand.SleeveBand.Value);
        for (int hue = 0; hue < 360; hue += 20)
        {
            var pigment = new OklchColor(.65, .12, hue).ToColor();
            var opposite = new OklchColor(.65, .12, hue + 180).ToColor();
            var first = PanelColorFieldPolicy.ResolvePaperCaption(field, pigment, null, paper);
            Assert.IsNotNull(first);
            Assert.AreEqual(first, PanelColorFieldPolicy.ResolvePaperCaption(field, pigment, opposite, paper));
            var second = PanelColorFieldPolicy.ResolvePaperCaption(darkBand, pigment, opposite, paper);
            Assert.IsNotNull(second);
            Assert.IsTrue(OklchColor.FromColor(second.Value.Title).L < OklchColor.FromColor(first.Value.Title).L);
            var bg = CompositeOver(Color.FromArgb(133, paper.R, paper.G, paper.B), darkBand.SleeveBand.Value);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(second.Value.Title, bg) >= 4.5);
        }
    }

    [TestMethod]
    public void Bug460_AlbumInkKeepsContrastAcrossHuesAndPaperWithoutColoringGrays()
    {
        foreach (var gray in new[] { 0x111111, 0x808080, 0xFFFFFF })
        {
            var raw = PanelColorFieldPolicy.Resolve(CreateArtwork(gray), Colors.Gray);
            Assert.AreEqual(PanelColorFieldPolicy.FinishAlbumSurface(raw),
                PanelColorFieldPolicy.FinishAlbumSurface(raw, Rgb(gray)));
        }
        foreach (double lightness in new[] { .24, .42, .66, .94 })
        for (int hue = 0; hue < 360; hue += 20)
        {
            var seed = new OklchColor(lightness, OklchColor.MaxSrgbChroma(lightness, hue) * .8, hue).ToColor();
            var accent = new OklchColor(.58, .14, (hue + 160) % 360).ToColor();
            var raw = PanelColorFieldPolicy.Resolve(CreateArtwork((_, _) => seed), Colors.Gray);
            var field = PanelColorFieldPolicy.FinishAlbumSurface(raw, accent);
            var soft = PanelColorFieldPolicy.Soften(field);
            foreach (var face in new[] { soft.OrbButtonStart, soft.OrbButtonEnd })
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(soft.OrbButtonInk, face) >= 7);

            foreach (var bg in new[] { field.FieldStart, field.FieldMid, field.FieldEnd, field.Orb1Core, field.Orb2Core, field.Orb3Core })
            {
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricSung, bg) >= 5.8,
                    $"Sung {field.LyricSung} on {bg}");
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(field.LyricUnsung, bg), bg) >= 4.5,
                    $"Unsung {field.LyricUnsung} on {bg}");
            }
        }
    }

    [TestMethod]
    public void Bug456_AlbumFinishPreservesBlueUnderYellowLightWithoutDyeingNeutralCovers()
    {
        var art = CreateArtwork(0x35426A, 0xFFD941, 0x60732A);
        var raw = PanelColorFieldPolicy.Resolve(art, Colors.Gray);
        var field = PanelColorFieldPolicy.FinishAlbumSurface(raw);
        var blue = OklchColor.FromColor(Rgb(0x35426A));
        foreach (var stop in new[] { field.FieldStart, field.FieldMid, field.FieldEnd })
        {
            var tone = OklchColor.FromColor(stop);
            Assert.IsTrue(tone.C > .050, $"Blue washed out at {stop}");
            Assert.IsTrue(OklchColor.HueDistance(blue.H, tone.H) < 12);
        }
        foreach (int cover in new[] { 0x808080, 0x101010, 0xF9F6ED, 0x787E8A })
        {
            var neutral = PanelColorFieldPolicy.Resolve(CreateArtwork(cover), Colors.Gray);
            Assert.AreEqual(0d, neutral.AlbumColorWeight);
        }
    }

    [TestMethod]
    public void Bug456_FinishedFieldsKeepSungAndUnsungContrast()
    {
        foreach (double lightness in new[] { .28, .40, .60 })
        for (int hue = 0; hue < 360; hue += 30)
        {
            double chroma = OklchColor.MaxSrgbChroma(lightness, hue) * .8;
            var seed = new OklchColor(lightness, chroma, hue).ToColor();
            var field = PanelColorFieldPolicy.FinishAlbumSurface(
                PanelColorFieldPolicy.Resolve(CreateArtwork((_, _) => seed), Colors.Gray));
            var surface = field.FieldMid;
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(field.LyricSung, surface) >= 5.8);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(field.LyricUnsung, surface), surface) >= 4.5);
        }
    }

    [TestMethod]
    public void ChromaticCrimsonCover_BuildsDeepRichColorFieldWithHighLyricContrast()
    {
        var crimson = Color.FromRgb(0xB8, 0x24, 0x3D);
        var palette = PanelColorFieldPolicy.BuildFromColor(crimson, null, isLightCover: false, isChromatic: true);

        Assert.IsFalse(palette.IsLightSurface);
        Assert.IsTrue(palette.FieldStart.R > palette.FieldStart.G + 30);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldStart) >= 8.0);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldMid) >= 10.0);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.DockInkStrong, palette.FieldEnd) >= 12.0);
        var playDiscOnField = CompositeOver(palette.OrbButtonStart, palette.FieldMid);
        Assert.IsTrue(palette.OrbButtonStart.A <= 0x38, "Play/Pause disc should stay translucent and melt into the card.");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.OrbButtonInk, playDiscOnField) >= 7.5);
    }

    [TestMethod]
    public void BrightGalleryCover_ProducesLightAlabasterFieldWithDarkInkContrast()
    {
        var warmWhite = Color.FromRgb(0xEC, 0xE7, 0xDF);
        var palette = PanelColorFieldPolicy.BuildFromColor(warmWhite, null, isLightCover: true, isChromatic: false);

        Assert.IsTrue(palette.IsLightSurface);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldStart) >= 11.0);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldEnd) >= 8.0);
        var playDiscOnLight = CompositeOver(palette.OrbButtonStart, palette.FieldMid);
        Assert.IsTrue(palette.OrbButtonStart.A <= 0x28, "Light-surface Play/Pause disc should be a feather-light veil.");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.OrbButtonInk, playDiscOnLight) >= 8.0);
    }

    [TestMethod]
    public void YellowOrGreenChromaticCover_KeepsLegibleWhiteLyricsWithoutMuddyGlare()
    {
        var vividYellow = Color.FromRgb(0xF5, 0xD2, 0x32);
        var palette = PanelColorFieldPolicy.BuildFromColor(vividYellow, null, isLightCover: false, isChromatic: true);

        Assert.IsFalse(palette.IsLightSurface);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldStart) >= 7.0);
        // Burnished gold-amber warmth (red strongly leads green and blue, avoiding olive-green mud)
        Assert.IsTrue(palette.FieldStart.R > palette.FieldStart.G + 18);
        Assert.IsTrue(palette.Orb1Core.R > palette.Orb1Core.G + 25);
        Assert.IsTrue(palette.Orb1Core.G > palette.Orb1Core.B + 50);
    }

    [TestMethod]
    public void MonochromeNoirCover_StaysNeutralSlateWithoutInventedChroma()
    {
        var gray = Color.FromRgb(0x32, 0x34, 0x38);
        var palette = PanelColorFieldPolicy.BuildFromColor(gray, null, isLightCover: false, isChromatic: false);

        Assert.IsFalse(palette.IsLightSurface);
        int spread = Math.Max(palette.FieldMid.R, Math.Max(palette.FieldMid.G, palette.FieldMid.B)) -
                     Math.Min(palette.FieldMid.R, Math.Min(palette.FieldMid.G, palette.FieldMid.B));
        Assert.IsTrue(spread <= 14);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldStart) >= 12.0);
    }

    [TestMethod]
    public void DaylightPortrait_ProjectsItsAccentOntoADarkStageAndKeepsCustomMaterialLegible()
    {
        // Synthetic daylight outdoor portrait: bright overcast sky top 36%, green foliage/hat accent, warm portrait center, cool bottom stripes.
        const int side = 36;
        var pixels = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                Color c;
                if (y < 13) c = Color.FromRgb(0xF4, 0xF5, 0xF6); // bright white daylight sky
                else if (y < 24 && x >= 12 && x <= 23) c = Color.FromRgb(0xBC, 0x76, 0x4C); // central warm skin/hair
                else if (y < 24) c = Color.FromRgb(0x3D, 0x8C, 0x3A); // fresh green hat / foliage
                else c = Color.FromRgb(0x4A, 0x4E, 0x6B); // cool blue-lavender stripes

                int i = (y * side + x) * 4;
                pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R; pixels[i + 3] = 255;
            }
        }
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        bitmap.Freeze();

        var palette = PanelColorFieldPolicy.Resolve(bitmap, Color.FromRgb(0xB8, 0x70, 0x48));

        Assert.IsFalse(palette.IsLightSurface);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldMid) >= 4.5);
        var material = PanelColorFieldPolicy.Resolve(bitmap, Colors.White, useAlbumLights: false);
        Assert.IsTrue(material.IsLightSurface);
        // Orb1 should pull the cover's genuine green/cool accent rather than warm skin-brown
        Assert.IsTrue(palette.Orb1Core.G >= palette.Orb1Core.R || palette.Orb1Core.B >= palette.Orb1Core.R,
            $"Expected non-skin harmonic orb wash, got {palette.Orb1Core}");
    }

    [DataTestMethod]
    [DataRow(0xCFA336)]
    [DataRow(0x276CA7)]
    [DataRow(0xBD385E)]
    [DataRow(0x44875A)]
    public void SinglePigmentCover_UsesItsOwnHueThroughoutTheStage(int rgb)
    {
        var palette = PanelColorFieldPolicy.Resolve(CreateArtwork(rgb), Colors.HotPink, Colors.Cyan);
        var source = OklchColor.FromColor(Rgb(rgb));
        Assert.IsFalse(palette.IsLightSurface);
        foreach (var color in new[] { palette.FieldStart, palette.FieldMid, palette.FieldEnd,
                     palette.Orb1Core, palette.Orb2Core, palette.Orb3Core })
        {
            var tone = OklchColor.FromColor(color);
            // An 8-bit channel step can rotate the hue of a nearly black neutral by several degrees.
            if (color == palette.FieldStart && tone.C < 0.025) continue;
            Assert.IsTrue(OklchColor.HueDistance(source.H, tone.H) < 6, $"Unexpected hue in {color}");
        }
        AssertSameHue(Rgb(rgb), palette.LyricSung);
        var sung = OklchColor.FromColor(palette.LyricSung);
        var peak = OklchColor.FromColor(palette.LyricPeak);
        Assert.IsTrue(sung.C >= 0.022 && peak.L > sung.L && peak.C < sung.C,
            $"Expected tinted luminous sung ink and brighter purer peak: sung={palette.LyricSung} (L={sung.L:F3}, C={sung.C:F3}), peak={palette.LyricPeak} (L={peak.L:F3}, C={peak.C:F3})");
        Assert.IsTrue(OklchColor.FromColor(palette.FieldMid).L > OklchColor.FromColor(palette.FieldStart).L + 0.06);
        foreach (var surface in new[] { palette.FieldStart, palette.FieldMid, palette.Orb2Core })
        {
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, surface) >= 4.5);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(palette.LyricUnsung, surface), surface) >= 4.5);
        }
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(palette.LyricContext, palette.FieldMid), palette.FieldMid) >= 6.5);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(palette.DockInk, palette.FieldEnd), palette.FieldEnd) >= 8.0);

        var highlightFringe = palette.Orb1Core;
        highlightFringe.A = 0x33;
        var litBase = CompositeOver(highlightFringe, palette.FieldStart);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(palette.LyricUnsung, litBase), litBase) >= 4.5);
    }

    [TestMethod]
    public void CityPhoto_CompressesSecondaryRegionsIntoTheDominantHue()
    {
        var sky = Rgb(0xD6BF6B);
        var brick = Rgb(0xAC5B42);
        var shadow = Rgb(0x65486D);
        var water = Rgb(0x408E7A);
        var photo = CreateArtwork((x, y) => y < 16 ? sky : y >= 32 ? water : x < 24 ? brick : shadow);
        var palette = PanelColorFieldPolicy.Resolve(photo, Colors.SteelBlue);

        AssertSameHue(sky, palette.Orb1Core);
        double dominant = OklchColor.FromColor(sky).H;
        foreach (var sample in new[] { palette.Orb2Core, palette.Orb3Core, palette.FieldMid, palette.LyricSung })
            Assert.IsTrue(OklchColor.HueDistance(dominant, OklchColor.FromColor(sample).H) < 15);
        Assert.IsTrue(OklchColor.FromColor(palette.Orb2Core).L > OklchColor.FromColor(palette.FieldMid).L);
        Assert.IsTrue(palette.AccentCenter is { X: < 0.4, Y: > 0.6 });
        Assert.IsTrue(palette.ReflectionCenter is { Y: > 0.9 });
    }

    [DataTestMethod]
    [DataRow(145, 83)]
    [DataRow(44, 245)]
    public void BroadRegionOfMutedShades_DyesTheStageAndLyricsDespiteASaturatedAccent(int dominantHue, int accentHue)
    {
        int[] hueOffsets = [-14, -2, 12, 25];
        var shades = hueOffsets.Select(offset => new OklchColor(0.54, 0.066, dominantHue + offset).ToColor()).ToArray();
        var accent = new OklchColor(0.72, 0.14, accentHue).ToColor();
        var artwork = CreateArtwork((_, y) => y < 24 ? shades[y / 6] : accent);
        var palette = PanelColorFieldPolicy.Resolve(artwork, Colors.HotPink);

        Assert.IsFalse(palette.IsLightSurface);
        foreach (var color in new[] { palette.Orb1Core, palette.FieldMid, palette.FieldEnd, palette.LyricSung })
            Assert.IsTrue(OklchColor.HueDistance(dominantHue, OklchColor.FromColor(color).H) <= 18,
                $"Expected the stage to follow the broad region near {dominantHue}°, got {color}.");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldMid) >= 4.5);
    }

    [TestMethod]
    public void TwoAdjacentPigments_ShiftTheTonalLightTowardTheNeighbor()
    {
        var rose = new OklchColor(0.61, 0.13, 354).ToColor();
        var coral = new OklchColor(0.61, 0.13, 17).ToColor();
        var palette = PanelColorFieldPolicy.Resolve(CreateArtwork((x, y) => x < 24 ? rose : coral), Colors.Tan);
        AssertSameHue(rose, palette.Orb1Core);
        double mixed = OklchColor.FromColor(palette.Orb2Core).H;
        Assert.IsTrue(OklchColor.HueDistance(354, mixed) is > 2 and < 15);
        Assert.IsTrue(OklchColor.HueDistance(17, mixed) < OklchColor.HueDistance(17, 354));
        Assert.IsTrue(palette.AccentCenter is { X: > 0.75 });
    }

    [TestMethod]
    public void SmallColoredInscriptionOnGray_TintsTheLyricsAndPreservesTheGraphiteField()
    {
        var ink = Rgb(0x407F94);
        var photo = CreateArtwork((x, y) => x < 4 && y >= 7 && y < 15 ? ink : Rgb(0x484848));
        var palette = PanelColorFieldPolicy.Resolve(photo, Colors.Tan);
        var accent = OklchColor.FromColor(palette.LyricSung);
        AssertSameHue(ink, palette.LyricSung);
        Assert.IsTrue(OklchColor.FromColor(palette.FieldStart).C < 0.02);
        Assert.IsTrue(OklchColor.FromColor(palette.Orb1Core).C < 0.4 * accent.C);
        Assert.IsTrue(palette.AccentCenter is { X: < 0.12, Y: > 0.20 and < 0.45 });
    }

    [TestMethod]
    public void MonochromePhoto_IgnoresTransparentColorAndIsolatedPrintDots()
    {
        var dots = Rgb(0xF200F2);
        var photo = CreateArtwork((x, y) => x < 3 ? Color.FromArgb(0, 8, 255, 92)
            : x % 4 == 2 && y % 4 == 2 ? dots : x + y < 35 ? Rgb(0x303030) : Rgb(0x686868));
        var palette = PanelColorFieldPolicy.Resolve(photo, Colors.Tan);
        Assert.IsFalse(palette.IsLightSurface);
        foreach (var color in new[] { palette.FieldStart, palette.FieldMid, palette.FieldEnd,
                     palette.Orb1Core, palette.Orb2Core, palette.Orb3Core })
        {
            Assert.AreEqual(color.R, color.B);
            Assert.AreEqual(color.R, color.G);
        }
        Assert.IsNull(palette.AccentCenter);
        Assert.IsNull(palette.ReflectionCenter);
    }

    private static void AssertSameHue(Color source, Color actual) =>
        Assert.IsTrue(OklchColor.HueDistance(OklchColor.FromColor(source).H, OklchColor.FromColor(actual).H) < 7,
            $"Source {source} gave {actual}.");

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(18)]
    [DataRow(32)]
    public void PaleCoverWithFaintBlueInkAndSparseSkinTones_RetainsPaperAndCoolInk(int warmPixels)
    {
        const int side = 36;
        byte[] pixels = new byte[side * side * 4];
        for (int i = 0; i < side * side; i++)
        {
            var color = i < 80 ? Color.FromRgb(0xC5, 0xD0, 0xDD)
                : i >= side * side - warmPixels ? Color.FromRgb(0xDD, 0xB9, 0xA1)
                : Color.FromRgb(0xF5, 0xF5, 0xF6);
            pixels[i * 4] = color.B;
            pixels[i * 4 + 1] = color.G;
            pixels[i * 4 + 2] = color.R;
            pixels[i * 4 + 3] = 255;
        }

        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        bitmap.Freeze();
        var palette = PanelColorFieldPolicy.Resolve(bitmap, Colors.Tan);
        Assert.IsTrue(palette.IsLightSurface);
        Assert.IsTrue(palette.FieldMid.B >= palette.FieldMid.R + 6);
        Assert.IsTrue(palette.FieldMid.R < 205);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldEnd) >= 7);
    }

    [DataTestMethod]
    [DataRow(0xF2ECE1, true)]
    [DataRow(0xF2F2F2, false)]
    public void PlainPaperCover_PreservesTheWarmthOfItsOwnStock(int rgb, bool warm)
    {
        const int side = 36;
        int pixel = unchecked((int)0xFF000000) | rgb;
        var pixels = new int[side * side];
        Array.Fill(pixels, pixel);
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        bitmap.Freeze();

        var palette = PanelColorFieldPolicy.Resolve(bitmap, Colors.SteelBlue);
        Assert.IsTrue(palette.IsLightSurface);
        if (warm)
            Assert.IsTrue(palette.FieldMid.R > palette.FieldMid.B + 5);
        else
            Assert.IsTrue(Math.Abs(palette.FieldMid.R - palette.FieldMid.B) <= 1);
    }

    [TestMethod]
    public void WarmSkinTerracottaDarkCover_RestrainsSaturationToVelvetUmberInsteadOfMuddyOrange()
    {
        var skinOrange = Color.FromRgb(0xBA, 0x74, 0x4A);
        var palette = PanelColorFieldPolicy.BuildFromColor(skinOrange, Color.FromRgb(0x3C, 0x8A, 0x44), isLightCover: false, isChromatic: true, dominanceRatio: 0.45);

        Assert.IsFalse(palette.IsLightSurface);
        int chromaSpread = Math.Max(palette.FieldMid.R, Math.Max(palette.FieldMid.G, palette.FieldMid.B)) -
                           Math.Min(palette.FieldMid.R, Math.Min(palette.FieldMid.G, palette.FieldMid.B));
        Assert.IsTrue(chromaSpread <= 34, $"Expected restrained smoked umber field without muddy rust saturation, spread={chromaSpread} ({palette.FieldMid})");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldStart) >= 9.0);
    }

    [DataTestMethod]
    [DataRow(0x78E531)]
    [DataRow(0xED7737)]
    public void FocusPaletteMutesVividAlbumInkAndRailWhileKeepingTheirHueAndContrast(int pigment)
    {
        var artwork = CreateArtwork(pigment);
        var original = PanelColorFieldPolicy.Resolve(artwork, Colors.Gray);
        var focus = PanelColorFieldPolicy.Soften(original);
        var originalInk = OklchColor.FromColor(original.LyricSung);
        var focusInk = OklchColor.FromColor(focus.LyricSung);
        Assert.IsFalse(focus.IsLightSurface);
        Assert.IsTrue(focusInk.C < originalInk.C * 0.62);
        Assert.IsTrue(OklchColor.HueDistance(originalInk.H, focusInk.H) < 5);
        Assert.IsTrue(OklchColor.FromColor(focus.LyricPeak).L < OklchColor.FromColor(original.LyricPeak).L);
        Assert.IsTrue(focus.LyricHalo.A < original.LyricHalo.A);
        Assert.AreEqual(original, PanelColorFieldPolicy.Resolve(artwork, Colors.Gray));

        Color[] surfaces = [focus.FieldStart, focus.FieldMid, focus.FieldEnd, focus.Orb1Core, focus.Orb2Core, focus.Orb3Core];
        foreach (var ink in new[] { focus.LyricSung, focus.LyricPeak, focus.LyricUnsung, focus.LyricContext })
        {
            double contrast = surfaces.Min(bg => PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(ink, bg), bg));
            Assert.IsTrue(contrast >= 4.5, $"Expected readable {ink} on the focused field for #{pigment:X6}, got {contrast:F2}:1");
        }

        foreach (bool dark in new[] { true, false })
        {
            var rawRail = CapsuleGlowPolicy.ResolveProgressRailPalette(Rgb(pigment), null, dark);
            var rail = CapsuleGlowPolicy.ResolveProgressRailPalette(Rgb(pigment), null, dark, useFocusPalette: true);
            var track = CompositeOver(rail.TrackStart, Rgb(dark ? 0x171921 : 0xEDF1F6));
            var contrast = PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(rail.Body, track), track);
            Assert.AreEqual(rawRail.Body.A, rail.Body.A);
            Assert.IsTrue(rail.GlowEnd.A < rawRail.GlowEnd.A);
            Assert.IsTrue(OklchColor.FromColor(rail.Body).C < OklchColor.FromColor(rawRail.Body).C);
            Assert.IsTrue(contrast >= 3, $"Expected readable progress for #{pigment:X6}, got {contrast:F2}:1");
            Console.WriteLine($"#{pigment:X6} {(dark ? "dark" : "light")} rail {rawRail.Body} -> {rail.Body}, contrast {contrast:F2}:1");
        }
        Console.WriteLine($"#{pigment:X6} lyric {original.LyricSung} -> {focus.LyricSung}, OKLCH C {originalInk.C:F3} -> {focusInk.C:F3}");
    }

    [TestMethod]
    public void FocusPaletteKeepsPaleSleevesAndUncoloredFallbackReadable()
    {
        var paper = PanelColorFieldPolicy.Soften(PanelColorFieldPolicy.Resolve(CreateArtwork(0xF2ECE1), Colors.Gray));
        Assert.IsTrue(paper.IsLightSurface);
        Assert.IsTrue(paper.FieldMid.R > paper.FieldMid.B);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(paper.LyricUnsung, paper.FieldEnd), paper.FieldEnd) >= 4.5);

        var noCover = PanelColorFieldPolicy.Soften(PanelColorFieldPolicy.Resolve(null, Colors.Gray));
        Assert.IsFalse(noCover.IsLightSurface);
        Assert.AreEqual(Colors.White, noCover.LyricSung);
        Assert.AreEqual(Colors.White, noCover.DockInkStrong);
    }

    [TestMethod]
    public void Bug415_NeutralOverlaysOnlyApplyToDefaultStandbyOutsideHighContrast()
    {
        var accent = Color.FromRgb(0xB8, 0xBE, 0xC6);
        var fallback = PanelColorFieldPolicy.Resolve(null, accent);
        var standby = PanelColorFieldPolicy.ResolveCardStage(null, accent, null, PlayerVisualTheme.Default, false);
        Assert.AreEqual(fallback with { UsesNeutralSolidInk = true }, standby);
        Assert.AreEqual(Color.FromArgb(0x11, 0xF5, 0xF5, 0xF5), standby.OverlayInk(Color.FromArgb(0x11, 0xF0, 0xF5, 0xFF)));
        Assert.AreEqual(fallback, PanelColorFieldPolicy.ResolveCardStage(null, accent, null, PlayerVisualTheme.Default, true));
        foreach (var theme in new[] { PlayerVisualTheme.Aurora, PlayerVisualTheme.Caustics })
            Assert.AreEqual(fallback, PanelColorFieldPolicy.ResolveCardStage(null, accent, null, theme, false));
        foreach (var rgb in new[] { 0x232323, 0xB8243D })
        {
            var art = CreateArtwork(rgb);
            Assert.AreEqual(PanelColorFieldPolicy.Resolve(art, accent),
                PanelColorFieldPolicy.ResolveCardStage(art, accent, null, PlayerVisualTheme.Default, false));
        }
    }

    [TestMethod]
    public void MissingArtworkStandbyStage_UsesDeepObsidianFieldAlignedWithSleeveAndHighContrast()
    {
        var standby = PanelColorFieldPolicy.Resolve(null, Color.FromRgb(0xB8, 0xBE, 0xC6));
        Assert.IsFalse(standby.IsLightSurface);

        // Deep obsidian tonal range matching StandbySleeveArt (avoiding chalky mid-gray split cliffs)
        Assert.IsTrue(OklchColor.FromColor(standby.FieldMid).L is >= 0.19 and <= 0.25,
            $"Expected deep velvet standby ground, got {standby.FieldMid}.");
        Assert.IsTrue(OklchColor.FromColor(standby.Orb1Core).L <= 0.34,
            $"Expected restrained obsidian keylight instead of washed-out gray orb, got {standby.Orb1Core}.");

        // Strong WCAG contrast across all primary surfaces and the translucent Play/Pause disc
        foreach (var surface in new[] { standby.FieldStart, standby.FieldMid, standby.FieldEnd, standby.Orb1Core, standby.Orb2Core })
        {
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(standby.LyricSung, surface) >= 12.0);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(standby.LyricUnsung, surface), surface) >= 4.5);
        }

        var playDiscOnField = CompositeOver(standby.OrbButtonStart, standby.FieldMid);
        Assert.IsTrue(standby.OrbButtonStart.A <= 0x38);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(standby.OrbButtonInk, playDiscOnField) >= 9.0);

        // Melody palette derived from standby stage maintains clear luminous contrast
        var melody = PanelMelodyPolicy.ResolveMelodyPalette(standby);
        Assert.IsFalse(melody.IsLightSurface);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(melody.MelodicTone, standby.FieldMid) >= 4.6);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(melody.PeakTone, standby.FieldMid) >= 6.2);
    }

    [TestMethod]
    public void MutedBlueVioletCover_StaysAtmosphericInsteadOfElectricCobalt()
    {
        // Dusty moonlit fog-blue sleeve (#5C699B, OKLCH C≈0.080, cRel≈0.31) must project to a restrained
        // slate-indigo field matching the artwork rather than exploding into electric cobalt (#0B0172).
        var mistyBlue = Rgb(0x5C699B);
        var palette = PanelColorFieldPolicy.Resolve(CreateArtwork(0x5C699B), Colors.SlateBlue);

        Assert.IsFalse(palette.IsLightSurface);
        var mid = OklchColor.FromColor(palette.FieldMid);
        var source = OklchColor.FromColor(mistyBlue);
        Assert.IsTrue(OklchColor.HueDistance(source.H, mid.H) < 7, $"Expected matching hue, got {palette.FieldMid}.");
        Assert.IsTrue(mid.C <= 0.085, $"Expected atmospheric muted chroma on dark stage, got C={mid.C:F3} ({palette.FieldMid}).");
        Assert.IsTrue(palette.FieldMid.G >= 18, $"Expected balanced slate-blue without collapsed green channel, got {palette.FieldMid}.");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldMid) >= 6.0);
    }

    [TestMethod]
    public void FullHueWheel_KeepsBalancedDarkStageChromaAndBrighterSungThanUnsungLyrics()
    {
        // Sample 12 evenly spaced vivid pigments around the 360-degree OKLCH wheel at BOTH
        // dark nocturnal cover lightness (L=0.32) and bright daylight cover lightness (L=0.60).
        foreach (double coverL in new[] { 0.32, 0.60 })
        {
            for (int hue = 15; hue < 360; hue += 30)
            {
                double c = OklchColor.MaxSrgbChroma(coverL, hue) * 0.80;
                var seed = new OklchColor(coverL, c, hue).ToColor();
                var palette = PanelColorFieldPolicy.Resolve(CreateArtwork((seed.R << 16) | (seed.G << 8) | seed.B), Colors.Gray);

                Assert.IsFalse(palette.IsLightSurface, $"Vivid hue {hue}° (L={coverL:F2}) should project onto a chromatic stage.");
                var mid = OklchColor.FromColor(palette.FieldMid);
                var sung = OklchColor.FromColor(palette.LyricSung);
                var unsungComposite = CompositeOver(palette.LyricUnsung, palette.FieldMid);
                var unsungOk = OklchColor.FromColor(unsungComposite);

                double maxC = coverL < 0.45 ? 0.105 : 0.135;
                Assert.IsTrue(mid.C <= maxC, $"Hue {hue}° (L={coverL:F2}) over-saturated stage: C={mid.C:F3} ({palette.FieldMid}).");
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.Orb2Core) >= 5.0,
                    $"Hue {hue}° (L={coverL:F2}) sung lyric contrast too low on Orb2Core.");
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldMid) >= 5.8,
                    $"Hue {hue}° (L={coverL:F2}) sung lyric contrast too low on FieldMid.");
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(unsungComposite, palette.FieldMid) >= 4.5,
                    $"Hue {hue}° (L={coverL:F2}) unsung lyric contrast too low on FieldMid.");
                Assert.IsTrue(sung.L > unsungOk.L + 0.06,
                    $"Hue {hue}° (L={coverL:F2}) sung lyric (L={sung.L:F2}) should read clearly brighter than unsung mist (L={unsungOk.L:F2}).");
            }
        }
    }

    [TestMethod]
    public void BrightCeruleanCover_LiftsLuminousStageHarmoniouslyWhileDarkNavyStaysDeep()
    {
        // Bright daylight cerulean sky cover (e.g. Fiji Blue - It Takes Two, #127CB7) vs deep midnight navy (#102840).
        var brightSky = PanelColorFieldPolicy.Resolve(CreateArtwork(0x127CB7), Colors.SteelBlue);
        var darkNavy = PanelColorFieldPolicy.Resolve(CreateArtwork(0x102840), Colors.SteelBlue);

        Assert.IsFalse(brightSky.IsLightSurface);
        Assert.IsFalse(darkNavy.IsLightSurface);

        double brightMidL = OklchColor.FromColor(brightSky.FieldMid).L;
        double brightStartL = OklchColor.FromColor(brightSky.FieldStart).L;
        double brightOrbL = OklchColor.FromColor(brightSky.Orb2Core).L;
        double darkMidL = OklchColor.FromColor(darkNavy.FieldMid).L;

        Assert.IsTrue(brightMidL >= 0.39, $"Bright cerulean cover should lift FieldMid to luminous azure, got L={brightMidL:F3} ({brightSky.FieldMid}).");
        Assert.IsTrue(brightStartL >= 0.30, $"Bright cerulean cover should lift FieldStart to avoid a black seam corner, got L={brightStartL:F3} ({brightSky.FieldStart}).");
        Assert.IsTrue(brightOrbL >= 0.44, $"Bright cerulean cover should lift Orb2Core near sky tone, got L={brightOrbL:F3} ({brightSky.Orb2Core}).");
        Assert.IsTrue(darkMidL <= 0.28, $"Dark midnight navy cover should stay deep nocturnal velvet, got L={darkMidL:F3} ({darkNavy.FieldMid}).");
        Assert.IsTrue(OklchColor.FromColor(darkNavy.LyricSung).C >= 0.09, "Dark nocturnal cover should retain jewel-rich sung lyric tint.");
        Assert.IsTrue(brightMidL - darkMidL >= 0.12, $"Expected clear tonal separation between bright sky and dark night covers (deltaL={brightMidL - darkMidL:F3}).");

        // Both stages must preserve WCAG readability across lyrics and dock controls.
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(brightSky.LyricSung, brightSky.FieldMid) >= 6.0);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(brightSky.LyricUnsung, brightSky.Orb2Core), brightSky.Orb2Core) >= 4.5);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(brightSky.DockInk, brightSky.FieldEnd), brightSky.FieldEnd) >= 8.0);
    }

    [TestMethod]
    public void DarkCoverWithSmallBrightAccent_StaysNocturnalWithoutFalseBrightening()
    {
        // Mostly dark night studio (#141820, ~85%) with one bright cerulean neon rectangle (~15%).
        var cover = CreateArtwork((x, y) => (x >= 10 && x < 24 && y >= 10 && y < 24) ? Rgb(0x16, 0x8C, 0xD8) : Rgb(0x14, 0x18, 0x20));
        var palette = PanelColorFieldPolicy.Resolve(cover, Colors.SteelBlue);

        Assert.IsFalse(palette.IsLightSurface);
        double midL = OklchColor.FromColor(palette.FieldMid).L;
        Assert.IsTrue(midL <= 0.30, $"Dark photo with a small bright sign should remain nocturnal, got L={midL:F3} ({palette.FieldMid}).");
    }

    [DataTestMethod]
    [DataRow(0xB4DBF4)] // airy baby-blue sky pastel
    [DataRow(0xF2D2DC)] // soft blush rose pastel
    public void HighKeyAiryPastelCover_ProjectsOntoTintedGalleryPaperWithMatchingInk(int rgb)
    {
        var palette = PanelColorFieldPolicy.Resolve(CreateArtwork(rgb), Colors.Gray);
        Assert.IsTrue(palette.IsLightSurface, $"High-key airy pastel #{rgb:X6} should project onto light pastel paper.");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldEnd) >= 8.0);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(palette.LyricUnsung, palette.FieldEnd), palette.FieldEnd) >= 4.5);
    }

    [TestMethod]
    public void SunlitAlabasterWithFocalTerracottaObject_StaysLightPaperWithAccentAndHighUnsungContrast()
    {
        // Simulates sunlit plaster gallery photography (e.g. album-alabaster.jpg):
        // ~84% warm alabaster wall & travertine stone (luma 0.68-0.88) + ~14% matte terracotta vase.
        var cover = CreateArtwork((x, y) =>
        {
            if (x >= 20 && x <= 30 && y >= 21 && y <= 33) return Rgb(0xB8, 0x82, 0x5A); // terracotta vase
            if (x >= 26 && y < 12) return Rgb(0xE8, 0xE3, 0xDA); // bright sunlit plaster
            if (y >= 26) return Rgb(0xC9, 0xBE, 0xAE); // warm shaded travertine stone
            return Rgb(0xD8, 0xD2, 0xC7); // soft warm wall
        });

        var palette = PanelColorFieldPolicy.Resolve(cover, Colors.Tan);
        Assert.IsTrue(palette.IsLightSurface, "Sunlit alabaster gallery cover should stay on a light paper surface.");
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(palette.LyricSung, palette.FieldEnd) >= 8.5);
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(CompositeOver(palette.LyricUnsung, palette.FieldEnd), palette.FieldEnd) >= 4.5);
    }

    [TestMethod]
    public void PortraitWithCoolBackdrop_FollowsEnvironmentInsteadOfCentralSkinTone()
    {
        // Central portrait skin (~32%) framed by cool dusk-teal perimeter backdrop (~68%).
        var cover = CreateArtwork((x, y) =>
        {
            bool centerFace = x >= 11 && x <= 24 && y >= 8 && y <= 25;
            return centerFace ? Rgb(0xC8, 0x8E, 0x6B) : Rgb(0x3B, 0x6F, 0x7A);
        });

        var palette = PanelColorFieldPolicy.Resolve(cover, Colors.Gray);
        Assert.IsFalse(palette.IsLightSurface);
        Assert.IsTrue(palette.FieldMid.B > palette.FieldMid.R && palette.FieldMid.G > palette.FieldMid.R,
            $"Expected cool teal atmosphere from backdrop rather than central skin brown, got {palette.FieldMid}.");
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static BitmapSource CreateArtwork(int dominant, int? secondary = null, int? tertiary = null)
    {
        return CreateArtwork((x, y) => Rgb(y < 27 ? dominant
            : y < 32 ? secondary ?? dominant : tertiary ?? secondary ?? dominant));
    }

    private static BitmapSource CreateArtwork(Func<int, int, Color> select)
    {
        const int side = 36;
        var pixels = new int[side * side];
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = select(i % side, i / side);
            pixels[i] = c.A << 24 | c.R << 16 | c.G << 8 | c.B;
        }
        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color CompositeOver(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(fg.R * a + bg.R * (1 - a)),
            (byte)Math.Round(fg.G * a + bg.G * (1 - a)),
            (byte)Math.Round(fg.B * a + bg.B * (1 - a)));
    }
}
