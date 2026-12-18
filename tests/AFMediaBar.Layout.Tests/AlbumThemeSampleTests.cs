using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证卡片设置与播放器的同色预览。 / Verifies artwork-driven samples against player colors.</summary>
[TestClass, DoNotParallelize]
public sealed class AlbumThemeSampleTests
{
    private static BitmapSource Art(Color color) => BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null,
        new byte[] { color.B, color.G, color.R, 255 }, 4);

    [STATestMethod]
    public void SwitchCoversUpdatesEveryMaterialAndRetainsTheTexture()
    {
        var host = new Grid();
        var preferences = FullPanelPresentationSettings.Default;
        var blue = PanelThemeSamples.Apply(host, Art(Colors.CornflowerBlue), preferences);
        var art = Art(Colors.OrangeRed);
        var red = PanelThemeSamples.Apply(host, art, preferences);
        Assert.AreNotEqual(blue.Stage.Color, red.Stage.Color);
        Assert.AreNotEqual(blue.Label.Color, red.Label.Color);
        Assert.AreNotEqual(blue.Solid.Color, red.Solid.Color);
        Assert.AreEqual(SolidCardThemePalette.ResolveEffectiveSolidColor(art, preferences), red.Solid.Color);
        foreach (var theme in new[] { PlayerVisualTheme.Caustics, PlayerVisualTheme.Aurora })
        {
            var oldMap = blue.Texture(theme)!;
            var next = red.Texture(theme)!;
            Assert.IsTrue(next.IsFrozen);
            Assert.AreNotEqual(oldMap.Palette.Colors[145], next.Palette.Colors[145]);
            var before = new byte[oldMap.PixelWidth * oldMap.PixelHeight];
            var after = new byte[next.PixelWidth * next.PixelHeight];
            oldMap.CopyPixels(before, oldMap.PixelWidth, 0);
            next.CopyPixels(after, next.PixelWidth, 0);
            CollectionAssert.AreEqual(before, after);
        }
        Assert.AreSame(red, PanelThemeSamples.Apply(host, art, preferences));
    }

    [STATestMethod]
    public void ManualColorsStayFixedAndFocusUsesLiveShaderValues()
    {
        var host = new Grid();
        var prefs = FullPanelPresentationSettings.Default with
        {
            SolidFollowArtwork = false, SolidBackgroundColor = "#FAEABB",
            CausticsMaterial = GradFlowMaterialSettings.Caustics with
            { FollowArtwork = false, Color1 = "#ED7711", Color2 = "#553322", Color3 = "#FFCCDD" }
        };
        var first = PanelThemeSamples.Apply(host, Art(Colors.Blue), prefs);
        var second = PanelThemeSamples.Apply(host, Art(Colors.Crimson), prefs);
        Assert.AreSame(first.Water, second.Water);
        Assert.AreNotSame(first.Aurora, second.Aurora);
        Assert.AreEqual(Color.FromRgb(0xFA, 0xEA, 0xBB), second.Solid.Color);
        Assert.AreEqual(SolidCardThemePalette.ResolvePrimaryInk(second.Solid.Color), second.Ink.Color);
        if (System.Windows.SystemParameters.HighContrast) return;
        var soft = PanelThemeSamples.Apply(host, Art(Colors.Crimson), prefs with { UseFocusPalette = true });
        var colors = GradFlowSurface.ResolveMaterialColors(PlayerVisualTheme.Caustics, prefs.CausticsMaterial, null, true);
        Assert.AreEqual(GradFlowSurface.FromPoint(colors.Ground), soft.Water.Palette.Colors[0]);
        Assert.AreEqual(GradFlowSurface.FromPoint(colors.Crest), soft.Water.Palette.Colors[255]);
    }

    [STATestMethod]
    public void SilverCoverDoesNotUseMissingArtworkCyan()
    {
        var host = new Grid();
        var settings = FullPanelPresentationSettings.Default;
        var silver = PanelThemeSamples.Apply(host, Art(Colors.Gray), settings);
        foreach (var map in new[] { silver.Water, silver.Aurora })
            foreach (var color in map.Palette.Colors)
                Assert.IsTrue(Math.Abs(color.R - color.B) <= 3 && Math.Abs(color.G - color.R) <= 3);
        var missing = PanelThemeSamples.Apply(host, null, settings);
        Assert.AreNotSame(missing.Water, silver.Water);
        Assert.AreEqual((byte)255, missing.Stage.Color.A);
        Assert.AreEqual(missing.Stage.Color.R, missing.Stage.Color.B);
    }
}
