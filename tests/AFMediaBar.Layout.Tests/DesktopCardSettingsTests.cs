using System.Text.Json;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Views.Windows;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 独立桌面音乐卡片设置归一化、各套样式几何策略与向后兼容反序列化单测。
/// Unit tests for <see cref="DesktopCardSettings"/> defaults, normalization, and <see cref="DesktopCardLayoutPolicy"/> geometry across all card styles and 3 sizes.
/// </summary>
[TestClass]
public sealed class DesktopCardSettingsTests
{
    [TestMethod]
    public void DesktopMotionOnlyFollowsVisibleWaterAndAuroraMaterials()
    {
        Assert.IsFalse(JsonSerializer.Deserialize<DesktopCardSettings>("{}")!.FollowPanelMotion);
        var enabled = DesktopCardSettings.Default with { FollowPanelMotion = true };
        var saved = JsonSerializer.Deserialize<DesktopCardSettings>(JsonSerializer.Serialize(enabled))!.Normalize();
        Assert.IsTrue(saved.FollowPanelMotion);
        foreach (var theme in Enum.GetValues<PlayerVisualTheme>())
        {
            Assert.IsFalse(DesktopCardSettings.Default.UsesPanelMotion(theme, false, false));
            Assert.AreEqual(theme is PlayerVisualTheme.Aurora or PlayerVisualTheme.Caustics,
                saved.UsesPanelMotion(theme, false, false));
            Assert.IsFalse(saved.UsesPanelMotion(theme, true, false));
            Assert.IsFalse(saved.UsesPanelMotion(theme, false, true));
            foreach (var material in Enum.GetValues<DesktopCardMaterial>().Where(m => m != DesktopCardMaterial.FollowPanel))
                Assert.IsFalse((saved with { Material = material }).UsesPanelMotion(theme, false, false));
        }
    }

    [TestMethod]
    public void DesktopMotionStopsDuringIdleSleepPauseAndReducedPower()
    {
        foreach (var level in Enum.GetValues<MemoryPruneLevel>())
            Assert.AreEqual(level == MemoryPruneLevel.None, DesktopMusicCardWindow.AllowsDesktopFrames(level, true, true, true, 20));
        Assert.IsFalse(DesktopMusicCardWindow.AllowsDesktopFrames(MemoryPruneLevel.None, false, true, true, 30));
        Assert.IsFalse(DesktopMusicCardWindow.AllowsDesktopFrames(MemoryPruneLevel.None, true, false, true, 30));
        Assert.IsFalse(DesktopMusicCardWindow.AllowsDesktopFrames(MemoryPruneLevel.None, true, true, false, 30));
        Assert.IsFalse(DesktopMusicCardWindow.AllowsDesktopFrames(MemoryPruneLevel.None, true, true, true, 0));
    }

    [TestMethod]
    public void LandscapeVinylPreservesOldStyleIdsAndKeepsItsSleeveSquareAtEveryScale()
    {
        Assert.AreEqual(0, (int)DesktopCardStyle.FlagshipWidescreen);
        Assert.AreEqual(1, (int)DesktopCardStyle.PortraitVinyl);
        Assert.AreEqual(2, (int)DesktopCardStyle.MinimalLyricBar);
        Assert.AreEqual(3, (int)DesktopCardStyle.SquareSleeve);
        var saved = DesktopCardSettings.Default with { Style = DesktopCardStyle.LandscapeVinyl };
        var decoded = JsonSerializer.Deserialize<DesktopCardSettings>(JsonSerializer.Serialize(saved))!;
        Assert.AreEqual(DesktopCardStyle.LandscapeVinyl, decoded.Normalize().Style);

        foreach (double scale in new[] { DesktopCardSettings.MinimumScale, 1, DesktopCardSettings.MaximumScale })
        {
            var card = DesktopCardLayoutPolicy.Resolve(saved.Style, scale, lyricsVisible: true);
            Assert.AreEqual(card, DesktopCardLayoutPolicy.Resolve(saved.Style, scale, lyricsVisible: false));
            Assert.AreEqual(536d, card.BaseWidth);
            Assert.AreEqual(142d, card.BaseHeight - 2 * 14);
            Assert.AreEqual(536 * scale, card.ScaledVesselWidth, .051);
            Assert.AreEqual(170 * scale, card.ScaledVesselHeight, .051);
        }
    }

    [TestMethod]
    public void Default_HasExpectedClosedTopmostLyricsStyleAndSizeValues()
    {
        var def = DesktopCardSettings.Default;
        Assert.IsFalse(def.IsOpen);
        Assert.IsTrue(def.Topmost);
        Assert.IsTrue(def.LyricsVisible);
        Assert.IsNull(def.Left);
        Assert.IsNull(def.Top);
        Assert.AreEqual(DesktopCardStyle.PortraitVinyl, def.Style);
        Assert.AreEqual(DesktopCardSize.Medium, def.Size);
    }

    [TestMethod]
    public void Normalize_PreservesNegativeSecondaryMonitorCoordsAndClearsInvalidFields()
    {
        var valid = new DesktopCardSettings(
            IsOpen: true,
            Topmost: false,
            Left: -1420.5,
            Top: 120.0,
            LyricsVisible: true,
            Style: DesktopCardStyle.FlagshipWidescreen,
            Size: DesktopCardSize.Large).Normalize();
        Assert.AreEqual(-1420.5, valid.Left);
        Assert.AreEqual(120.0, valid.Top);
        Assert.AreEqual(DesktopCardStyle.FlagshipWidescreen, valid.Style);
        Assert.AreEqual(DesktopCardSize.Large, valid.Size);

        var invalid = new DesktopCardSettings(
            IsOpen: true,
            Topmost: true,
            Left: double.NaN,
            Top: double.PositiveInfinity,
            LyricsVisible: false,
            Style: (DesktopCardStyle)999,
            Size: (DesktopCardSize)(-1)).Normalize();
        Assert.IsNull(invalid.Left);
        Assert.IsNull(invalid.Top);
        Assert.IsTrue(invalid.IsOpen);
        Assert.IsFalse(invalid.LyricsVisible);
        Assert.AreEqual(DesktopCardStyle.PortraitVinyl, invalid.Style);
        Assert.AreEqual(DesktopCardSize.Medium, invalid.Size);
    }

    [TestMethod]
    public void LegacyJson_WithoutStyleOrSize_DeserializesCleanlyToDefaults()
    {
        const string legacyJson = """{"IsOpen":true,"Topmost":false,"Left":100,"Top":200,"LyricsVisible":true}""";
        var parsed = JsonSerializer.Deserialize<DesktopCardSettings>(legacyJson)?.Normalize();
        Assert.IsNotNull(parsed);
        Assert.IsTrue(parsed.IsOpen);
        Assert.IsFalse(parsed.Topmost);
        Assert.AreEqual(DesktopCardStyle.PortraitVinyl, parsed.Style);
        Assert.AreEqual(DesktopCardSize.Medium, parsed.Size);
    }

    [TestMethod]
    public void LayoutPolicy_ResolvesDistinctProportionsForAllFourStylesAndThreeSizes()
    {
        var wide = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.FlagshipWidescreen, DesktopCardSize.Medium, lyricsVisible: true);
        var portraitOn = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.PortraitVinyl, DesktopCardSize.Medium, lyricsVisible: true);
        var portraitOff = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.PortraitVinyl, DesktopCardSize.Medium, lyricsVisible: false);
        var bar = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.MinimalLyricBar, DesktopCardSize.Medium, lyricsVisible: true);
        var square = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.SquareSleeve, DesktopCardSize.Medium, lyricsVisible: true);

        Assert.IsTrue(wide.BaseWidth > wide.BaseHeight * 2.0, "FlagshipWidescreen should be wide horizontal.");
        Assert.IsTrue(portraitOn.BaseHeight > portraitOn.BaseWidth * 1.5, "PortraitVinyl should be vertical.");
        Assert.IsTrue(portraitOn.BaseHeight > portraitOff.BaseHeight, "PortraitVinyl should compact when lyrics are hidden.");
        Assert.IsTrue(bar.BaseWidth > bar.BaseHeight * 5.0, "MinimalLyricBar should be a sleek horizontal strip.");
        Assert.AreEqual(square.BaseWidth, square.BaseHeight, 0.001, "SquareSleeve must be strictly 1:1.");

        var small = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.FlagshipWidescreen, DesktopCardSize.Small, true);
        var large = DesktopCardLayoutPolicy.Resolve(DesktopCardStyle.FlagshipWidescreen, DesktopCardSize.Large, true);
        Assert.IsTrue(small.ScaleFactor < wide.ScaleFactor && wide.ScaleFactor < large.ScaleFactor);
        Assert.IsTrue(small.WindowWidth < wide.WindowWidth && wide.WindowWidth < large.WindowWidth);
        Assert.IsTrue(small.WindowHeight < wide.WindowHeight && wide.WindowHeight < large.WindowHeight);
    }
}
