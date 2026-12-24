using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证设置行在字体和窗口变化后的空间分配。 / Checks row layout across text and window sizes.</summary>
[TestClass]
public sealed class SettingsRowResponsiveTests
{
    private static XDocument Load(string file) => XDocument.Load(Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar", file)));

    private static void Layout(SettingsRowPanel panel, double width)
    {
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
    }

    [STATestMethod]
    public void Bug280_LargeOptionMovesBelowTheTitleAndReturnsWhenTheWindowGrows()
    {
        var label = new TextBlock { Text = "Width", FontSize = 28, TextWrapping = TextWrapping.Wrap };
        var option = new Border { MinWidth = 380, Height = 46 };
        var panel = new SettingsRowPanel { Children = { label, option } };
        Layout(panel, 440);
        Assert.AreEqual(440, option.ActualWidth, 0.01);
        Assert.AreEqual(label.ActualHeight + 7, VisualTreeHelper.GetOffset(option).Y, 0.01);
        double stackedHeight = panel.DesiredSize.Height;

        Layout(panel, 810);
        Assert.AreEqual(418, label.ActualWidth, 0.01);
        Assert.AreEqual(430, VisualTreeHelper.GetOffset(option).X, 0.01);
        Assert.AreEqual(0, VisualTreeHelper.GetOffset(option).Y, 0.01);
        Layout(panel, 440);
        Assert.AreEqual(stackedHeight, panel.DesiredSize.Height, 0.01);
        Assert.IsFalse(panel.Stacked, "Automatic reflow must not overwrite the user's layout preference.");
    }

    [STATestMethod]
    public void Bug280_ShortTextKeepsItsColumnAndExplicitStackingTakesPriority()
    {
        var label = new TextBlock { Text = "开", FontSize = 20, TextWrapping = TextWrapping.Wrap };
        var option = new Border { MinWidth = 320, Height = 46 };
        var panel = new SettingsRowPanel { Children = { label, option } };
        Layout(panel, 410);
        Assert.AreEqual(78, label.ActualWidth, 0.01);
        Assert.AreEqual(90, VisualTreeHelper.GetOffset(option).X, 0.01);

        panel.Stacked = true;
        Layout(panel, 410);
        Assert.AreEqual(410, option.ActualWidth, 0.01);
        Assert.AreEqual(label.ActualHeight + 7, VisualTreeHelper.GetOffset(option).Y, 0.01);
        panel.Stacked = false;
        Layout(panel, 410);
        Assert.AreEqual(78, label.ActualWidth, 0.01);

        label.Text = "Start when signing in";
        panel.InvalidateMeasure();
        Layout(panel, 410);
        Assert.AreEqual(410, option.ActualWidth, 0.01);
        option.MinWidth = 215;
        panel.InvalidateMeasure();
        Layout(panel, 410);
        Assert.AreEqual(183, label.ActualWidth, 0.01);
    }

    [STATestMethod]
    public void Bug280_DescriptionSpacingTracksTheFontAcrossLanguages()
    {
        var appearance = Load("Resources/SettingsAppearanceResources.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (string key in new[] { "AfSettingsRowDescriptionStyle", "AfSettingsCardDescriptionStyle", "AfSettingsHintTextStyle" })
        {
            var style = appearance.Descendants().Single(e => (string?)e.Attribute(x + "Key") == key);
            string Setter(string property) => style.Elements().Single(e => (string?)e.Attribute("Property") == property)
                .Attribute("Value")!.Value;
            double font = double.Parse(Setter("FontSize"), System.Globalization.CultureInfo.InvariantCulture);
            double height = double.Parse(Setter("LineHeight"), System.Globalization.CultureInfo.InvariantCulture);
            var strategy = Enum.Parse<LineStackingStrategy>(Setter("LineStackingStrategy"));
            foreach (var ratio in new[] { 1, 1.4, 2 })
            {
                var caption = new TextBlock
                {
                    Text = "First line\n第二行\n最後一行",
                    FontSize = font * ratio,
                    FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI")
                };
                var size = new Size(420, double.PositiveInfinity);
                caption.Measure(size);
                double natural = caption.DesiredSize.Height;
                caption.LineHeight = height;
                caption.LineStackingStrategy = strategy;
                caption.Measure(size);
                Assert.IsTrue(caption.DesiredSize.Height >= Math.Max(3 * height, natural) - 1,
                    $"{key} at {ratio:P0} measured {caption.DesiredSize.Height}, natural {natural}.");
            }
        }
    }

    [TestMethod]
    public void Bug280_WrappedNoticesAndReleaseNotesAllowTheLinesToGrow()
    {
        foreach (string file in new[]
        {
            "Components/SettingsCallout.xaml", "Views/Pages/LyricsPage.xaml",
            "Views/Pages/AboutPage.xaml", "Views/Pages/SponsorPage.xaml",
            "Views/Pages/ThanksPage.xaml"
        })
        {
            var messages = Load(file).Descendants().Where(e => e.Name.LocalName == "TextBlock"
                && e.Attribute("LineHeight") != null && (string?)e.Attribute("TextWrapping") == "Wrap").ToList();
            Assert.IsTrue(messages.Count > 0, file);
            foreach (var message in messages)
                Assert.AreEqual("MaxHeight", (string?)message.Attribute("LineStackingStrategy"), file);
        }
        var warning = Load("Views/Pages/LyricsPage.xaml").Descendants().Single(e =>
            e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "SystemAnimationWarningText"));
        Assert.AreEqual("SettingsRowPanel", warning.Parent!.Name.LocalName);
    }

    [TestMethod]
    public void Bug280_BuiltInRowAndLyricsOptionsPreserveExplicitStackingAndReadableCaptions()
    {
        var components = Load("Resources/SettingsComponentResources.xaml");
        var row = components.Descendants().Single(e => e.Name.LocalName == "SettingsRowPanel");
        Assert.AreEqual("{TemplateBinding Stacked}", (string?)row.Attribute("Stacked"));
        CollectionAssert.AreEqual(new[] { "StackPanel", "ContentPresenter" }, row.Elements().Select(e => e.Name.LocalName).ToArray());

        var lyrics = Load("Views/Pages/LyricsPage.xaml");
        var options = lyrics.Descendants().Where(e => (string?)e.Attribute("GroupName") == "LyricsLanguageMode").ToList();
        Assert.AreEqual(3, options.Count);
        foreach (var option in options)
        {
            StringAssert.StartsWith(option.Attribute("Content")!.Value, "{DynamicResource Loc.Panel.Preferences.LyricLanguage.");
            Assert.AreEqual("{StaticResource LyricLanguageLabel}", (string?)option.Attribute("ContentTemplate"));
        }
        var label = lyrics.Descendants().Single(e => e.Name.LocalName == "DataTemplate" &&
            e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "LyricLanguageLabel"));
        Assert.AreEqual("Wrap", (string?)label.Elements().Single().Attribute("TextWrapping"));
    }
}
