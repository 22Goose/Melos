using System.Windows.Media;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleContrastTests
{
    [TestMethod]
    public void Bug155_PreviewSeparatesDemoArtworkFromLiveTracksAndIdle()
    {
        const CapsuleBackgroundMode clear = CapsuleBackgroundMode.Transparent;
        const CapsuleBackgroundMode album = CapsuleBackgroundMode.AlbumColor;
        foreach (var material in Enum.GetValues<CapsuleBackgroundMode>())
        {
            Assert.AreEqual(clear, CapsulePreviewLayout.ResolveBackground(material, true, false, true, true));
            Assert.AreEqual(clear, CapsulePreviewLayout.ResolveBackground(material, false, true, true, true));
            Assert.AreEqual(material, CapsulePreviewLayout.ResolveBackground(material, false, false, false, false));
            Assert.AreEqual(material, CapsulePreviewLayout.ResolveBackground(material, false, false, true, true));
            Assert.AreEqual(material == album ? clear : material,
                CapsulePreviewLayout.ResolveBackground(material, false, false, true, false));
        }
    }

    [TestMethod]
    public void Bug155_ManualContrastWarningUsesBothLayersAndTheChosenTaskbar()
    {
        var light = CapsuleContrastPolicy.ReferenceTaskbar(false);
        var dark = CapsuleContrastPolicy.ReferenceTaskbar(true);
        Assert.IsFalse(CapsuleContrastPolicy.Legible(Colors.White, Colors.White, dark, 1));
        Assert.IsTrue(CapsuleContrastPolicy.Legible(Colors.White, Colors.White, dark, 0.25));
        Assert.IsFalse(CapsuleContrastPolicy.Legible(Colors.White, Colors.White, light, 0.25));
        Assert.IsTrue(CapsuleContrastPolicy.Legible(Colors.White, Colors.Black, light, 0.88));
        Assert.IsFalse(CapsuleContrastPolicy.Legible(Colors.White, Color.FromArgb(90, 0, 0, 0), light, 0.88));
        Assert.IsFalse(CapsuleContrastPolicy.Legible(Color.FromArgb(60, 255, 255, 255), Colors.Black, dark, 1));
    }

    [TestMethod]
    public void Bug153_SolidInkUsesTheCompositeInsteadOfAnOpacityCutoff()
    {
        var dark = CapsuleContrastPolicy.ReferenceTaskbar(true);
        var light = CapsuleContrastPolicy.ReferenceTaskbar(false);
        Assert.AreEqual(CapsuleContrastPolicy.DarkText,
            CapsuleContrastPolicy.SolidInk(Color.FromRgb(153, 153, 153), dark, PlayerForegroundMode.Automatic));
        Assert.AreEqual(Colors.White,
            CapsuleContrastPolicy.SolidInk(Color.FromArgb(128, 0, 0, 0), dark, PlayerForegroundMode.Automatic));
        Assert.AreEqual(Colors.Black,
            CapsuleContrastPolicy.SolidInk(Color.FromArgb(128, 0, 0, 0), light, PlayerForegroundMode.Automatic));
        foreach (var bg in new[] { dark, light, Colors.White, Colors.Black, Colors.SlateGray, Colors.CornflowerBlue })
        foreach (var rgb in new[] { Colors.White, Colors.Black, Colors.Red, Colors.Green, Colors.DeepSkyBlue, Colors.Magenta })
        for (int opacity = 20; opacity <= 100; opacity++)
        {
            byte a = (byte)Math.Round(255 * opacity / 100d);
            byte Mix(int x, int y) => (byte)Math.Round((x * a + y * (255 - a)) / 255d);
            var composite = Color.FromRgb(Mix(rgb.R, bg.R), Mix(rgb.G, bg.G), Mix(rgb.B, bg.B));
            var fill = Color.FromArgb(a, rgb.R, rgb.G, rgb.B);
            var text = CapsuleContrastPolicy.SolidInk(fill, bg, PlayerForegroundMode.Automatic);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(text, composite) >= 4.5, $"{bg} {fill} {text}");
        }
    }

    [TestMethod]
    public void Bug153_UncoveredTaskbarSampleExcludesOutliersAndAlreadyTintedPixels()
    {
        var gray = Color.FromRgb(142, 142, 142);
        Color[] samples = [gray, Colors.Black, Colors.White, Colors.Transparent, gray, gray];
        var exposed = PlayerForegroundPolicy.Resolve(samples, null, exposed: true);
        Assert.AreEqual(gray, exposed?.ExposedBackground);
        var inside = PlayerForegroundPolicy.Resolve(samples, exposed, exposed: false);
        Assert.IsNull(inside?.ExposedBackground);
        Assert.AreEqual(exposed?.UsesLightText, inside?.UsesLightText);
        Assert.IsNull(PlayerForegroundPolicy.Resolve([Colors.Transparent], exposed, exposed: true));
    }

    [TestMethod]
    public void Bug153_HoverKeepsTheRestingInkReadableEvenNearTheSwitchPoint()
    {
        foreach (var bg in new[] { Colors.Black, Colors.White, Colors.SlateGray })
        foreach (var hex in new[] { "#000000", "#FFFFFF", "#0F7AC2" })
        for (int opacity = 20; opacity <= 100; opacity++)
        {
            var rest = TaskBarMediaControl.ResolveSolidCapsuleStyle(hex, opacity, true, false);
            var hover = TaskBarMediaControl.ResolveSolidCapsuleStyle(hex, opacity, true, true, bg);
            var ink = CapsuleContrastPolicy.SolidInk(rest.FillColor, bg, PlayerForegroundMode.Automatic);
            var surface = CapsuleContrastPolicy.Composite(hover.FillColor, bg);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(ink, surface) >= 4.5);
            Assert.IsTrue(hover.BorderStart.A > rest.BorderStart.A);
        }
    }

    [TestMethod]
    public void Bug153_ManualInkIsAnExplicitChoiceOnEverySolidFill()
    {
        foreach (var color in new[] { Colors.Transparent, Colors.White, Colors.Gray, Colors.Black })
        {
            Assert.AreEqual(Colors.White, CapsuleContrastPolicy.SolidInk(color, Colors.White, PlayerForegroundMode.LightText));
            Assert.AreEqual(CapsuleContrastPolicy.DarkText, CapsuleContrastPolicy.SolidInk(color, Colors.Black, PlayerForegroundMode.DarkText));
        }
    }

    [TestMethod]
    public void Bug154_AlbumInkAndTintStayReadableFromPauseThroughHover()
    {
        foreach (var accent in new[] { Colors.White, Colors.Black, Colors.LightBlue, Colors.MidnightBlue, Colors.OrangeRed })
        foreach (bool lightSource in new[] { false, true })
        foreach (bool focus in new[] { false, true })
        foreach (bool dark in new[] { false, true })
        {
            var source = PanelColorFieldPolicy.BuildFromColor(accent, Colors.DarkOrange, lightSource, isChromatic: true);
            foreach (int percent in new[] { 25, 46, 65, 75, 80, 88, 100 })
            {
                var field = CapsulePalette.Resolve(source, accent, Colors.DarkOrange, focus, dark,
                    PlayerForegroundMode.Automatic, album: true, percent);
                foreach (var bg in new[] { CapsuleContrastPolicy.ReferenceTaskbar(dark), dark ? Colors.Black : Colors.White, PlayerForegroundPolicy.BackdropEdge(dark) })
                foreach (bool playing in new[] { false, true })
                foreach (bool hover in new[] { false, true })
                {
                    double opacity = CapsulePalette.AlbumOpacity(field.IsLightSurface, dark, percent, playing, hover);
                    foreach (var stop in new[] { field.FieldStart, field.FieldMid, field.FieldEnd })
                    {
                        var fill = CapsuleContrastPolicy.Composite(stop, bg, opacity);
                        var text = CapsuleContrastPolicy.Composite(field.DockInk, fill);
                        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(text, fill) >= 4.5,
                            $"{accent} on {bg} at {percent}, field {stop}, text {text}, playing {playing}");
                    }
                }
            }
        }
    }

    [TestMethod]
    public void Bug154_AlbumSwitchRespectsOpacityAndExplicitInk()
    {
        var source = PanelColorFieldPolicy.BuildFromColor(Colors.Red, Colors.Yellow, true, true);
        var full = CapsulePalette.Resolve(source, Colors.Red, Colors.Yellow, false, true,
            PlayerForegroundMode.Automatic, true, 100);
        var faint = CapsulePalette.Resolve(source, Colors.Red, Colors.Yellow, false, true,
            PlayerForegroundMode.Automatic, true, 25);
        Assert.IsTrue(full.IsLightSurface);
        Assert.IsFalse(faint.IsLightSurface);
        Assert.AreEqual(0.22, CapsulePalette.AlbumOpacity(false, true, 25, false, false), 0.0001);
        Assert.AreEqual(0.94, CapsulePalette.AlbumOpacity(true, true, 100, true, false), 0.0001);
        foreach (bool dark in new[] { true, false })
        {
            var lightInk = CapsulePalette.Resolve(source, Colors.Red, Colors.Yellow, false, dark,
                PlayerForegroundMode.LightText, true, 88);
            var darkInk = CapsulePalette.Resolve(source, Colors.Red, Colors.Yellow, false, dark,
                PlayerForegroundMode.DarkText, true, 88);
            Assert.AreEqual(Colors.White, lightInk.DockInk);
            Assert.AreEqual(CapsuleContrastPolicy.DarkText, darkInk.DockInk);
        }
    }
}
