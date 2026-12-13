using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Classes.Services.Credits;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NavigationViewItem = Wpf.Ui.Controls.NavigationViewItem;

namespace AFMediaBar.Layout.Tests;

/// <summary>用设置窗口实际字体和模板验证固定宽度区域。 / Check constrained text against the settings font and templates.</summary>
[TestClass]
public sealed class SettingsTextLayoutTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument View(string path) => XDocument.Load(Path.Combine(AppContext.BaseDirectory,
        "../../../../../src/AFMediaBar/Views", path));

    private static FontFamily SettingsFont() => AppearanceSettings.CreateFontFamily(
        $"{AppearanceSettings.BundledNotoSansScFamilySource}, Microsoft YaHei UI, Segoe UI");

    private static double Width(string text, double size, FontWeight weight) =>
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(SettingsFont(), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.Black, 2).Width;

    [STATestMethod]
    public void Bug159_LicenseIdentifiersUseTheirNaturalWidth()
    {
        var label = View("Pages/AboutPage.xaml").Descendants()
            .Single(e => (string?)e.Attribute("Text") == "{Binding License}");
        var host = (Border)XamlReader.Parse($"""
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Border.Resources>
                    <ResourceDictionary Source="/AFMediaBar;component/Resources/SettingsAppearanceResources.xaml" />
                </Border.Resources>
                {label}
            </Border>
            """);
        var text = (TextBlock)host.Child;
        text.FontFamily = SettingsFont();
        foreach (var item in OpenSourceLicenseCatalog.All)
        {
            text.Text = item.License;
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var available = text.DesiredSize.Width - text.Margin.Left - text.Margin.Right;
            Assert.IsTrue(available + 0.1 >= Width(item.License, text.FontSize, text.FontWeight), item.License);
        }
        StringAssert.Contains(label.Ancestors().Single(x => x.Name.LocalName == "SettingsRow")
            .Attribute("Description")!.Value, "TargetNullValue=''");
    }

    [STATestMethod]
    public void Bug160_ShareHintFitsTheSmallestInputAndReleasesTheCaret()
    {
        var page = View("Pages/LyricsPage.xaml");
        var hint = page.Descendants().Single(e => (string?)e.Attribute("Text") == "{DynamicResource Loc.Lyrics.SodaShare.Placeholder}");
        // The 720-wide window leaves 304.2 logical pixels inside the field, after the Get lyrics button and padding.
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            string label = Translations.Get("Lyrics.SodaShare.Placeholder", language);
            Assert.IsTrue(Width(label, (double)hint.Attribute("FontSize")!, FontWeights.Normal) <= 304, label);
        }
        var conditions = hint.Descendants().Where(e => e.Name.LocalName == "Condition").ToArray();
        Assert.IsTrue(conditions.Any(c => (string?)c.Attribute("Binding") == "{Binding IsKeyboardFocusWithin, ElementName=SodaShareLink}"
            && (string?)c.Attribute("Value") == "False"));
        Assert.IsTrue(conditions.Any(c => (string?)c.Attribute("Binding") == "{Binding Text, ElementName=SodaShareLink}"
            && (string?)c.Attribute("Value") == ""));
    }

    [STATestMethod]
    public void Bug165_NavigationLabelsFitWithAndWithoutTheUpdateDot()
    {
        var window = View("Windows/SettingsWindow.xaml");
        var pane = window.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "RootNavigation");
        var stack = pane.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "PART_MenuItemsItemsControl").Parent!;
        var gutter = (Thickness)new ThicknessConverter().ConvertFromInvariantString(stack.Attribute("Margin")!.Value)!;
        var width = (double)pane.Attribute("OpenPaneLength")! - gutter.Left - gutter.Right;
        var xml = pane.Descendants().Single(e => (string?)e.Attribute("TargetType") == "{x:Type ui:NavigationViewItem}" &&
            e.Name.LocalName == "ControlTemplate");
        xml.SetAttributeValue(XNamespace.Xmlns + "x", X.NamespaceName);
        xml.SetAttributeValue(XNamespace.Xmlns + "ui", pane.Name.NamespaceName);
        xml.SetAttributeValue(XNamespace.Xmlns + "windows", "clr-namespace:AFMediaBar.Views.Windows;assembly=AFMediaBar");
        var template = (ControlTemplate)XamlReader.Parse(xml.ToString());
        var item = new NavigationViewItem { Template = template, FontFamily = SettingsFont(), IsActive = true };
        foreach (var menuItem in pane.Descendants(pane.Name.Namespace + "NavigationViewItem"))
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            var key = menuItem.Attribute("Content")!.Value["{DynamicResource Loc.".Length..^1];
            var title = Translations.Get(key, language);
            item.Content = title;
            foreach (var badge in new[] { false, true })
            {
                SettingsWindow.SetHasUpdateBadge(item, badge);
                item.Measure(new Size(width, double.PositiveInfinity));
                item.Arrange(new Rect(0, 0, width, item.DesiredSize.Height));
                var slot = (ContentPresenter)template.FindName("NavContent", item);
                var dot = (FrameworkElement)template.FindName("UpdateBadgeDot", item);
                var tab = (FrameworkElement)template.FindName("Tab", item);
                var size = System.Windows.Documents.TextElement.GetFontSize(tab);
                var weight = System.Windows.Documents.TextElement.GetFontWeight(tab);
                Assert.IsTrue(Width(title, size, weight) <= slot.ActualWidth, title);
                Assert.AreEqual(badge, dot.Visibility == Visibility.Visible, title);
                if (badge)
                    Assert.IsTrue(dot.TranslatePoint(default, slot).X + dot.ActualWidth <= 0, title);
            }
        }
    }
}
