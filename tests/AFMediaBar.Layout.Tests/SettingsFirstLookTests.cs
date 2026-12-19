using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>歌词示意、默认主题色与 Spotify 连接说明。/ Lyric sample, default accent and Spotify setup copy.</summary>
[TestClass]
public sealed class SettingsFirstLookTests
{
    private static XDocument Page(string name) => XDocument.Load(Path.Combine(
        AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages", name + ".xaml"));

    [TestMethod]
    public void Bug324_LyricSampleUsesPairedHighlightInkAndRestoresBothOrdinaryTones()
    {
        var page = Page("LyricsPage");
        var samples = page.Descendants()
            .Where(e => (string?)e.Attribute("Style") == "{StaticResource LyricCapsuleSampleStyle}")
            .ToArray();
        Assert.AreEqual(2, samples.Length);
        var lines = samples.SelectMany(e => e.Descendants().Where(child => child.Name.LocalName == "TextBlock")).ToArray();
        Assert.AreEqual(3, lines.Length);
        var second = lines.Single(e => (string?)e.Attribute("Text") == "{Binding ViewModel.Example.SecondRow}");
        StringAssert.Contains((string?)second.Attribute("Visibility"), "Example.ShowSecondRow");
        foreach (var sample in lines)
            Assert.AreEqual("{StaticResource LyricCapsuleTextStyle}", (string?)sample.Attribute("Style"));
        var style = page.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "LyricCapsuleTextStyle"));
        var ink = style.Elements().Single(e => (string?)e.Attribute("Property") == "Foreground");
        Assert.AreEqual("{DynamicResource AfSettingsCapsuleTextBrush}", (string?)ink.Attribute("Value"));
        var hint = lines.SelectMany(e => e.Elements()).Single(e => ((string?)e.Attribute("Text"))?.Contains("InlinePreview") == true);
        Assert.AreEqual("{DynamicResource AfSettingsCapsuleHintBrush}", (string?)hint.Attribute("Foreground"));

        var resources = new ResourceDictionary();
        foreach (bool dark in new[] { false, true })
        {
            SettingsGlassPalette.ApplyWorkspace(resources, Colors.Gray, Colors.Gold, dark, highContrast: true);
            Assert.AreSame(SystemColors.HighlightBrush, resources["AfSettingsCapsuleBrush"]);
            Assert.AreSame(SystemColors.HighlightTextBrush, resources["AfSettingsCapsuleTextBrush"]);
            Assert.AreSame(SystemColors.HighlightTextBrush, resources["AfSettingsCapsuleHintBrush"]);

            SettingsGlassPalette.ApplyWorkspace(resources, Colors.Gray, Colors.Gold, dark, highContrast: false);
            Assert.AreSame(resources["AfSettingsPrimaryTextBrush"], resources["AfSettingsCapsuleTextBrush"]);
            Assert.AreSame(resources["AfSettingsSubtleTextBrush"], resources["AfSettingsCapsuleHintBrush"]);
        }
    }

    [TestMethod]
    public void Bug325_AccentHelpDescribesTheArtworkDefaultAndSystemFallback()
    {
        var mode = AppearanceSettings.Default.AccentColorMode;
        Assert.AreEqual(AccentColorMode.FollowArtwork, mode);
        Assert.AreEqual(Colors.Gold, AccentColorPolicy.ResolveRequested(Colors.Blue, mode, null, Colors.Gold));
        Assert.AreEqual(Colors.Blue, AccentColorPolicy.ResolveRequested(Colors.Blue, mode, null));

        foreach (var (language, artwork, system) in new[]
        {
            (LocalizationLanguage.SimplifiedChinese, "专辑封面", "系统色"),
            (LocalizationLanguage.TraditionalChinese, "專輯封面", "系統色"),
            (LocalizationLanguage.English, "album artwork", "system accent")
        })
        {
            string description = Translations.Get("Appearance.Row.Accent.Description", language);
            StringAssert.Contains(description, artwork);
            StringAssert.Contains(description, system);
            Assert.IsTrue(description.IndexOf(artwork, StringComparison.Ordinal) < description.IndexOf(system, StringComparison.Ordinal));
            StringAssert.Contains(description, "Melos");
        }
    }

    [TestMethod]
    public void Bug326_SpotifySummaryAndStepsRemainDistinctAndUseTheVisibleActions()
    {
        var group = Page("ExtraFeaturesPage").Descendants()
            .Single(e => (string?)e.Attribute("Header") == "{DynamicResource Loc.Media.Spotify.Title}");
        Assert.AreEqual("{DynamicResource Loc.Media.Spotify.Setup}", (string?)group.Attribute("Description"));
        var row = group.Descendants().First(e => e.Name.LocalName == "SettingsRow");
        Assert.AreEqual("{DynamicResource Loc.Media.Spotify.GetClientId}", (string?)row.Attribute("Title"));

        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
        {
            string Label(string name) => Translations.Get("Media.Spotify." + name, language);
            var summary = Label("Setup");
            StringAssert.Contains(summary, "Premium");
            Assert.AreNotEqual(summary, Label("GetClientId"));
            Assert.AreNotEqual(summary, Label("AuthorizeAndBind"));
            foreach (var help in new[] { Label("SetupHelp"), Label("BundledHelp") })
                Assert.IsFalse(help.Contains("Premium", StringComparison.Ordinal));
            StringAssert.Contains(Label("SetupHelp"), "Web API");
            StringAssert.Contains(Label("BundledHelp"), Label("Connect"));
            StringAssert.Contains(Label("BundledHelp"), Label("Bind"));
            var entries = SettingsSearchIndex.Build(language);
            var first = SettingsSearchPolicy.Search(summary, entries).First();
            Assert.AreEqual("Media.Spotify.Title", first.GroupKey);
            var heading = Label(SpotifyAuthorization.BundledClientId is null ? "GetClientId" : "AuthorizeAndBind");
            var steps = SettingsSearchPolicy.Search(heading, entries).First();
            Assert.AreEqual("Media.Spotify.GetClientId", steps.TargetKey);
            Assert.AreEqual(heading, steps.Title);
        }
    }
}
