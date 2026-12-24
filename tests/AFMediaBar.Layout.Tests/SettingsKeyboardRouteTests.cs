using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Components;
using AFMediaBar.ViewModels.Windows;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class SettingsKeyboardRouteTests
{
    private static readonly string App = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar"));
    private static XDocument Load(string name) => XDocument.Load(Path.Combine(App, name));
    private static IEnumerable<XElement> Nodes(XDocument doc, string tag) =>
        doc.Descendants().Where(item => item.Name.LocalName == tag);
    private static XElement Style(XDocument doc, string key) =>
        Nodes(doc, "Style").Single(item => item.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == key));

    [TestMethod]
    public void Bug208_TabReachesControlsWithoutStoppingOnEveryRowGroupAndEmptyList()
    {
        var shared = Load("Resources/SettingsComponentResources.xaml");
        foreach (var name in new[] { "SettingsRow", "SettingsGroup" })
        {
            var style = Nodes(shared, "Style").Single(x => (string?)x.Attribute("TargetType") == "{x:Type components:" + name + "}" &&
                !x.Attributes().Any(a => a.Name.LocalName == "Key"));
            Assert.IsTrue(style.Elements().Any(el => (string?)el.Attribute("Property") == "IsTabStop" &&
                (string?)el.Attribute("Value") == "False"), name);
        }
        foreach (var page in new[] { "Views/Pages/LyricsPage.xaml", "Views/Pages/ExtraFeaturesPage.xaml",
            "Views/Pages/AboutPage.xaml", "Views/Pages/ThanksPage.xaml", "Components/TaskbarMonitorPicker.xaml" })
            foreach (var list in Nodes(Load(page), "ItemsControl"))
                Assert.IsTrue((string?)list.Attribute("Focusable") == "False" || (string?)list.Attribute("IsTabStop") == "False",
                    page + " / " + list.Attribute("ItemsSource"));

        var host = Nodes(Load("Views/Windows/SettingsWindow.xaml"), "ContentDialogHost").Single();
        Assert.AreEqual("False", (string?)host.Attribute("IsTabStop"));
    }

    [TestMethod]
    public void Bug547_RowsAndPanelUseTheEntireRailWithASeparateHitTarget()
    {
        foreach (var (file, key) in new[]
        {
            ("Resources/SettingsAppearanceResources.xaml", "AfSettingsRowSliderStyle"),
            ("Views/Windows/FullPanelPreferencesWindow.xaml", "PrefsSlider")
        })
        {
            var style = Style(Load(file), key);
            var fill = style.Descendants().Single(e => e.Attributes().Any(a =>
                a.Name.LocalName == "Name" && a.Value == "PART_SelectionRange"));
            Assert.AreEqual("6", (string?)fill.Parent!.Attribute("Height"));
            Assert.AreEqual("8,0", (string?)fill.Parent!.Attribute("Margin"));
            Assert.IsTrue(style.Descendants().Any(e => e.Name.LocalName == "Thumb"));
            Assert.IsFalse(style.Descendants().Any(e => e.Name.LocalName == "Rectangle"));
        }
    }

    [TestMethod]
    public void Bug209_NestedEditorsAnnounceTheirOwnRowTitleAndExpanderHeader()
    {
        var sliderStyle = Style(Load("Resources/SettingsAppearanceResources.xaml"), "AfSettingsRowSliderStyle");
        var binding = sliderStyle.Elements().Single(e => (string?)e.Attribute("Property") == "AutomationProperties.Name");
        StringAssert.Contains(binding.Attribute("Value")!.Value, "Title");
        StringAssert.Contains(binding.Attribute("Value")!.Value, "SettingsRow");

        var expander = Style(Load("Resources/SettingsComponentResources.xaml"), "AfSettingsExpanderStyle");
        var header = expander.Descendants().Single(x => x.Name.LocalName == "ToggleButton");
        Assert.AreEqual("{TemplateBinding AutomationProperties.Name}", (string?)header.Attribute("AutomationProperties.Name"));
        foreach (var page in new[] { "Lyrics", "ExtraFeatures" })
            foreach (var card in Nodes(Load($"Views/Pages/{page}Page.xaml"), "CardExpander"))
            {
                var title = card.Descendants().First(x => x.Name.LocalName == "TextBlock");
                Assert.AreEqual((string?)title.Attribute("Text"), (string?)card.Attribute("AutomationProperties.Name"), page);
            }
        var performance = Nodes(Load("Views/Pages/ApplicationPage.xaml"), "ComboBox").Single(el =>
            el.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "PerformanceModeComboBox"));
        Assert.AreEqual("{DynamicResource Loc.About.PerformanceMode.Title}", (string?)performance.Attribute("AutomationProperties.Name"));
    }

    private static XElement Named(XDocument doc, string name) =>
        doc.Descendants().Single(el => el.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));

    [TestMethod]
    public void Bug227_BrowseGroupsIsDiscoverableUntilTheFirstSearchCharacter()
    {
        var shell = Load("Views/Windows/SettingsWindow.xaml");
        var input = Named(shell, "SearchInput");
        Assert.AreEqual("{DynamicResource Loc.Settings.Search.KeyboardHelp}",
            (string?)input.Attribute("AutomationProperties.HelpText"));
        var browse = Named(shell, "BrowseSections");
        Assert.AreEqual("{DynamicResource Loc.Settings.Search.Sections}", (string?)browse.Attribute("ToolTip"));
        var label = Named(shell, "BrowseLabel");
        Assert.AreEqual("{DynamicResource Loc.Settings.Search.Groups}", (string?)label.Attribute("Text"));
        Assert.IsTrue(label.Ancestors().Contains(browse));
        var visibility = label.Parent!.Descendants()
            .Where(el => el.Name.LocalName == "Setter" && (string?)el.Attribute("Property") == "Visibility");
        Assert.IsTrue(visibility.Any(x => (string?)x.Attribute("Value") == "Collapsed"));
        var trigger = visibility.Single(x => (string?)x.Attribute("Value") == "Visible").Parent!;
        Assert.AreEqual("{Binding Text, ElementName=SearchInput}", (string?)trigger.Attribute("Binding"));
        Assert.AreEqual("", (string?)trigger.Attribute("Value"));
    }

    [TestMethod]
    public void Bug373_EmptySearchExposesTheExistingGroupActionWithoutAddingATabStop()
    {
        var shell = Load("Views/Windows/SettingsWindow.xaml");
        var recover = Named(shell, "SearchRecovery");
        Assert.AreEqual("SearchRecovery_Click", (string?)recover.Attribute("Click"));
        Assert.AreEqual("False", (string?)recover.Attribute("Focusable"));
        Assert.AreEqual("Stretch", (string?)recover.Attribute("HorizontalAlignment"));
        Assert.AreEqual("Alt+Down", (string?)recover.Attribute("AutomationProperties.AcceleratorKey"));
        Assert.IsTrue(recover.Parent!.Descendants().Any(x => x.Name.LocalName == "DataTrigger"
            && (string?)x.Attribute("Binding") == "{Binding HasItems, ElementName=SearchResults}"
            && (string?)x.Attribute("Value") == "False"));
    }

    [STATestMethod]
    public void Bug433_ShrinkOnlyRevealsControlsThatWereVisibleBeforeLayout()
    {
        var button = new Button { Width = 90, Height = 32 };
        Canvas.SetTop(button, 455);
        var content = new Canvas { Height = 1100, Children = { button } };
        var scroll = new ScrollViewer { Name = "PageScroll", Content = content };

        Layout(556);
        var viewport = SettingsWindow.VisiblePageViewport(button);
        Assert.IsNotNull(viewport);
        CheckReveal(button);
        Canvas.SetTop(button, 534); // A wrapped label above pushes the control down at the same height.
        CheckReveal(button, 444);

        // An intervening scroll wins. A control already offscreen is not tracked.
        var previous = viewport.VerticalOffset;
        viewport.SetVerticalOffset(15);
        Layout(412);
        SettingsWindow.RevealClippedFocus(button, viewport, previous);
        Layout(412);
        Assert.AreEqual(15d, viewport.VerticalOffset, 1d);
        Assert.IsNull(SettingsWindow.VisiblePageViewport(button));

        content.Children.Remove(button);
        var row = new SettingsRow { Content = button, VerticalContentAlignment = VerticalAlignment.Center };
        content.Children.Add(row);
        foreach (double height in new[] { 80d, 520d })
        {
            row.Height = height;
            Canvas.SetTop(row, 455 + viewport.VerticalOffset);
            Layout(1100);
            CheckReveal(height == 80 ? row : button);
        }
        scroll.Name = "SearchResults";
        Assert.IsNull(SettingsWindow.VisiblePageViewport(button));

        void CheckReveal(FrameworkElement target, double width = 496)
        {
            // Measure can restore a clamped offset. Capture it just before Arrange, like the window.
            var size = new Size(width, 412);
            scroll.Measure(size);
            Assert.AreSame(viewport, SettingsWindow.VisiblePageViewport(button));
            var offset = viewport.VerticalOffset;
            scroll.Arrange(new Rect(size));
            Assert.IsNull(SettingsWindow.VisiblePageViewport(button));
            SettingsWindow.RevealClippedFocus(button, viewport, offset);
            scroll.UpdateLayout();
            Assert.AreEqual(412d, target.TranslatePoint(new Point(0, target.ActualHeight), viewport).Y, 1d);
            Assert.AreSame(viewport, SettingsWindow.VisiblePageViewport(button));
        }

        void Layout(double height)
        {
            var size = new Size(496, height);
            scroll.Measure(size);
            scroll.Arrange(new Rect(size));
            scroll.UpdateLayout();
        }
    }

    [STATestMethod]
    public void Bug227_LargeLabelsUseSeparateHitTargetsAndQueriesStayOnOneLine()
    {
        var input = new TextBox { MinWidth = 92, MinHeight = 34 };
        var browse = new Button { MinWidth = 68, MinHeight = 32 };
        var panel = new SettingsSearchPanel { Children = { input, browse } };

        Layout(180, false);
        Layout(156, true);
        // A typed query hides the label and shrinks the group action to the chevron.
        browse.MinWidth = 32;
        input.Text = new string('A', 300);
        Layout(156, false);
        input.Clear();
        browse.MinWidth = 68;
        Layout(156, true);
        Layout(180, false);

        void Layout(double width, bool expected)
        {
            // No presentation source or dispatcher layout pass in this isolated measurement.
            panel.InvalidateMeasure();
            panel.Measure(new Size(width, 128));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
            Assert.AreEqual(expected, panel.IsStacked);
            var origin = VisualTreeHelper.GetOffset(browse);
            Assert.IsTrue(expected ? origin.Y >= input.ActualHeight : origin.X >= input.ActualWidth);
            Assert.IsTrue(origin.X + browse.ActualWidth <= width);
            Assert.IsTrue(origin.Y + browse.ActualHeight <= panel.ActualHeight);
        }
    }

    [TestMethod]
    public void Bug228_MaterialChoicesShowOneBackdropAndAnnounceEachFinishBeforeSelection()
    {
        var page = Load("Views/Pages/DisplayModesPage.xaml");
        var sample = Style(page, "MaterialSample");
        var layers = sample.Descendants().Where(x => x.Name.LocalName == "Border")
            .Select(x => (string?)x.Attribute("Background")).ToList();
        int backdrop = layers.IndexOf("{StaticResource MaterialReference}");
        Assert.IsTrue(backdrop >= 0 && backdrop < layers.IndexOf("{TemplateBinding Background}"));
        foreach (var (choice, hint) in new[]
        {
            ("Transparent", "Clear"), ("Frosted", "Frost"), ("AlbumColor", "Art"), ("SolidColor", "Solid")
        })
        {
            var option = Named(page, $"CapsuleBackground{choice}Option");
            string expected = "{DynamicResource Loc.Settings.Preview." + hint + "}";
            Assert.AreEqual(expected, (string?)option.Attribute("AutomationProperties.HelpText"), choice);
            Assert.AreEqual(expected, (string?)option.Attribute("ToolTip"), choice);
            var swatch = Named(page, $"Sample{choice}");
            Assert.IsTrue(swatch.Ancestors().Contains(option));
            Assert.AreEqual("{StaticResource MaterialSample}", (string?)swatch.Attribute("Style"));
        }
    }

    [TestMethod]
    public void Bug241_MediaGroupMenuMatchesTheViewAndShowsPlayerActionsBeforeNotifications()
    {
        var page = Load("Views/Pages/ExtraFeaturesPage.xaml");
        var sections = Nodes(page, "SettingsGroup").ToArray();
        string[] expected =
        [
            "Common.MediaSource", "Common.Group.QQMusicFavorite", "Common.Group.QuickLaunch",
            "Common.Group.TrackChangeNotification", "Common.Group.RestLayerComponents", "Media.Spotify.Title"
        ];
        CollectionAssert.AreEqual(expected.Select(key => "{DynamicResource Loc." + key + "}").ToArray(),
            sections.Select(group => (string?)group.Attribute("Header")).ToArray());
        var entries = SettingsSearchIndex.Entries.Where(e => e.Page == SettingsPageKey.MediaAndNotifications).ToArray();
        CollectionAssert.AreEqual(expected, entries.Where(e => e.TargetKey.Length == 0).Select(e => e.GroupKey).ToArray());
        foreach (var entry in entries)
            Assert.AreEqual(expected[entry.GroupIndex], entry.GroupKey);
        var detected = Named(page, "DetectedSources");
        Assert.IsNull(detected.Attribute("IsExpanded"));
        StringAssert.Contains((string)detected.Attribute("Visibility")!, "HasDetectedSources");
        foreach (var (position, text) in new[] { (1, "Accounts"), (2, "QuickLaunch"), (4, "Spectrum") })
            Assert.AreEqual("{Binding ViewModel." + text + "Summary}", (string?)sections[position].Attribute("Description"));
    }

    [TestMethod]
    public void Bug242_RecoveryOffersBothReviewTargetsAndDismissesOnlyForTheSession()
    {
        var shell = Load("Views/Windows/SettingsWindow.xaml");
        var actions = Named(shell, "RecoveryActions");
        foreach (var (name, target, group) in new[]
        {
            ("ReviewAccounts", "Media.QQMusicFavorite.QrLogin.Title", "Common.Group.QQMusicFavorite"),
            ("ReviewShortcuts", "Media.QuickLaunch.Browse", "Common.Group.QuickLaunch")
        })
        {
            var button = Named(shell, name);
            Assert.IsTrue(button.Ancestors().Contains(actions));
            Assert.AreEqual(name + "_Click", (string?)button.Attribute("Click"));
            var hit = SettingsSearchIndex.FindTarget(target);
            Assert.AreEqual(SettingsPageKey.MediaAndNotifications, hit?.Page);
            Assert.AreEqual(group, hit?.GroupKey);
        }
        Assert.IsFalse(Named(shell, "RetrySave").Ancestors().Contains(actions));
        var dismiss = Named(shell, "DismissRecovery");
        Assert.IsNotNull(dismiss.Attribute("AutomationProperties.Name"));
        Assert.AreEqual("Polite", (string?)Named(shell, "SaveWarningText").Attribute("AutomationProperties.LiveSetting"));
        var session = new SettingsWindowViewModel();
        Assert.IsNull(session.RecoveryNoticeKey(SettingsRecoverySource.None, false));
        Assert.IsNull(session.RecoveryNoticeKey(SettingsRecoverySource.Backup, true));
        Assert.IsNull(session.RecoveryNoticeKey(SettingsRecoverySource.Defaults, true));
        Assert.AreEqual("Settings.Recovery.Backup", session.RecoveryNoticeKey(SettingsRecoverySource.Backup, false));
        Assert.AreEqual("Settings.Recovery.Defaults", session.RecoveryNoticeKey(SettingsRecoverySource.Defaults, false));
        session.DismissRecovery();
        Assert.IsNull(session.RecoveryNoticeKey(SettingsRecoverySource.Backup, false));
        Assert.IsNotNull(new SettingsWindowViewModel().RecoveryNoticeKey(SettingsRecoverySource.Backup, false));
    }
}
