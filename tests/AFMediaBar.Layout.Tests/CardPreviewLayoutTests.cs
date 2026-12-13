using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>卡片预览的布局和跳转边界。 / Layout and navigation boundaries of the card preview.</summary>
[TestClass]
public sealed class CardPreviewLayoutTests
{
    [TestMethod]
    public void Bug146_LastPanelSwitchStaysReadOnlyButItsRowCanTakeSearchFocus()
    {
        var page = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Pages/DisplayModesPage.xaml"));
        var markup = XDocument.Load(page);
        var rows = markup.Descendants().Where(x => x.Name.LocalName == "SettingsRow" &&
            x.DescendantsAndSelf().Any(child => child.Attribute("IsEnabled")?.Value.Contains("CanToggleFullPanel") == true)).ToArray();
        Assert.AreEqual(3, rows.Length);
        foreach (var row in rows)
        {
            Assert.IsNull(row.Attribute("IsEnabled"), "The locator must be able to give keyboard focus to this explanation.");
            var toggle = row.Elements().Single(x => x.Name.LocalName == "ToggleSwitch");
            StringAssert.Contains((string?)toggle.Attribute("IsEnabled") ?? "", "CanToggleFullPanel");
            Assert.IsTrue(row.Descendants().Any(x => x.Attribute("BasedOn")?.Value.Contains("PanelSectionRow") == true));
        }
        Assert.IsTrue(markup.Descendants().Any(x => x.Attribute("Value")?.Value.Contains("Loc.Settings.Panel.KeepOne") == true));
    }

    [TestMethod]
    public void SharedAudioLabelUsesTheRequestedSurfaceOnly()
    {
        const string key = "Common.AudioControl";
        Assert.AreEqual("Settings.Panel.Content", SettingsSearchIndex.FindTarget(key, SettingsSearchMode.FullPanel)?.GroupKey);
        Assert.AreEqual("Common.HoverLayer", SettingsSearchIndex.FindTarget(key, SettingsSearchMode.Taskbar)?.GroupKey);
        Assert.IsNull(SettingsSearchIndex.FindTarget(key, SettingsSearchMode.DesktopCard));
        Assert.IsNull(SettingsSearchIndex.FindTarget(string.Empty));
    }

    [TestMethod]
    public void EveryPanelCombinationUsesLiveGeometryAndResolvableHotspots()
    {
        for (int mask = 1; mask < 8; ++mask)
        for (int shape = 0; shape < 16; ++shape)
        {
            var sections = new TaskbarFullPanelSettings((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, false);
            var preferences = FullPanelPresentationSettings.Default with
            {
                HideArtwork = (shape & 1) != 0, LyricsVisible = (shape & 2) != 0,
                Compact = (shape & 4) != 0, SquareSleeve = (shape & 8) != 0
            };
            var preview = CardPreviewLayout.ForPanel(sections, preferences, enabled: true);
            var player = FullPanelContentLayout.Resolve(sections, preferences);
            Assert.AreEqual((player.Width, player.Height, player.Square, player.Lyrics, player.Cover, player.Transport, player.Audio),
                (preview.Width, preview.Height, preview.Square, preview.Lyrics, preview.Cover, preview.Transport, preview.Audio));
            Validate(preview);
        }
    }

    [TestMethod]
    public void DesktopIncludesHiddenCoversAndSquareSleeveLyrics()
    {
        foreach (var style in Enum.GetValues<DesktopCardStyle>())
        foreach (bool hide in new[] { true, false })
        foreach (bool lyrics in new[] { true, false })
        {
            var settings = DesktopCardSettings.Default with { Style = style, HideArtwork = hide, LyricsVisible = lyrics };
            var preview = CardPreviewLayout.ForDesktop(settings);
            var player = DesktopCardLayoutPolicy.Resolve(style, settings.Scale, lyrics, hide);
            Assert.AreEqual((player.BaseWidth, player.BaseHeight), (preview.Width, preview.Height));
            Assert.AreEqual(!hide || style == DesktopCardStyle.SquareSleeve, preview.Cover);
            Assert.AreEqual(lyrics, preview.Lyrics);
            if (style == DesktopCardStyle.SquareSleeve)
                Assert.AreEqual(preview.LayoutTarget, preview.CoverTarget);
            Validate(preview);
        }
    }

    [TestMethod]
    public void PreviewHintReflectsVisibilityWithoutChangingTheTargets()
    {
        var closed = DesktopCardSettings.Default with { IsOpen = false };
        var automatic = closed with { AutoShowOnSecondaryWhenPrimaryFullscreen = true };
        var off = CardPreviewLayout.ForDesktop(closed);
        var secondary = CardPreviewLayout.ForDesktop(automatic);
        var on = CardPreviewLayout.ForDesktop(automatic with { IsOpen = true });
        Assert.AreEqual("Settings.Preview.DesktopOff", off.HintKey);
        Assert.AreEqual("Settings.Preview.DesktopAuto", secondary.HintKey);
        Assert.AreEqual("Settings.Preview.Locate", on.HintKey);
        Assert.AreEqual(on, off with { HintKey = on.HintKey });
        Assert.AreEqual(on, secondary with { HintKey = on.HintKey });

        var panel = CardPreviewLayout.ForPanel(TaskbarFullPanelSettings.Full, FullPanelPresentationSettings.Default, false);
        Assert.AreEqual("Settings.Preview.PanelOff", panel.HintKey);
        Assert.AreEqual(panel with { HintKey = on.HintKey },
            CardPreviewLayout.ForPanel(TaskbarFullPanelSettings.Full, FullPanelPresentationSettings.Default, true));
    }

    private static void Validate(CardPreviewLayout preview)
    {
        foreach (var key in new[] { preview.LayoutTarget, preview.TextTarget, preview.CoverTarget, preview.PlaybackTarget })
            Assert.AreEqual(preview.Mode, SettingsSearchIndex.FindTarget(key, preview.Mode)?.Mode, key);
        foreach (var size in new[] { (236d, 72d), (288d, 94d), (368d, 132d) })
        {
            var (w, h) = preview.Fit(size.Item1, size.Item2);
            Assert.IsTrue(w > 0 && h > 0 && w <= size.Item1 + .01 && h <= size.Item2 + .01);
            Assert.AreEqual(preview.Width / preview.Height, w / h, 0.0001);
        }
    }
}
