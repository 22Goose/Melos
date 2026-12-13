using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>待机唱片在预览和任务栏上保持一致。 / Verifies the standby record in the preview and the taskbar.</summary>
[TestClass, DoNotParallelize]
public sealed class StandbyRecordTests
{
    private const string RecordKey = "DisplayModes.Rest.Component.QuickLaunchNote";

    [TestMethod]
    public void Bug312_HighContrastReturnsFocusToTheSelectedStateBeforeHidingOnlyTheBackdropButtons()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/DisplayModesPage.xaml");
        var page = XDocument.Load(path);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var backdrop = page.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "SampleBackdrops");
        var states = page.Descendants().Where(e => (string?)e.Attribute("GroupName") == "PreviewState").ToArray();
        var colors = backdrop.Descendants().Where(e => e.Name.LocalName == "RadioButton").ToArray();
        Assert.AreEqual(2, colors.Length);
        Assert.AreEqual(3, states.Length);

        // Native keyboard focus requires a desktop. Check that the page transfers focus before hiding the colors.
        var update = File.ReadAllText(path + ".cs").Split("private void UpdateCapsuleBackgroundPreview(")[1];
        string beforeHide = update.Split("SampleBackdrops.Visibility =")[0];
        int move = beforeHide.IndexOf(".Focus()", StringComparison.Ordinal);
        Assert.IsTrue(move >= 0 && beforeHide.Length < update.Length);
        string transfer = beforeHide[..move];
        StringAssert.Contains(transfer, "if (highContrast &&");
        foreach (var color in colors)
            StringAssert.Contains(transfer, color.Attribute(x + "Name")!.Value + ".IsKeyboardFocused");
        foreach (var state in states)
        {
            Assert.IsFalse(state.Ancestors().Contains(backdrop));
            Assert.AreNotEqual("False", (string?)state.Attribute("Focusable"));
            Assert.IsNotNull(state.Attribute("AutomationProperties.Name"));
            StringAssert.Contains(transfer, state.Attribute(x + "Name")!.Value);
        }
    }

    [TestMethod]
    public void Bug308_TheNamedIdleButtonAndTheTaskbarUseTheSamePassiveRecord()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var host = XDocument.Load(Path.Combine(root, "Components/TaskBarMediaControl.xaml"));
        var page = XDocument.Load(Path.Combine(root, "Views/Pages/DisplayModesPage.xaml"));
        var emblem = host.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "SongImagePlaceholderEmblem");
        var button = page.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "NotePart");
        Assert.AreEqual(nameof(VinylPlaceholder), emblem.Name.LocalName);
        Assert.AreEqual("{Binding Visibility, ElementName=SongImagePlaceholder}", (string?)emblem.Attribute("Visibility"));
        Assert.AreEqual(1, button.Descendants(emblem.Name).Count());
        Assert.IsFalse(button.Descendants().Any(e => e.Name.LocalName is "SymbolIcon" or "ImageBrush"));
        Assert.AreEqual("54", (string?)button.Attribute("Width"));
        Assert.AreEqual("54", (string?)button.Attribute("Height"));
        foreach (string attribute in new[] { "AutomationProperties.Name", "ToolTip" })
            Assert.AreEqual("{DynamicResource Loc." + RecordKey + "}", (string?)button.Attribute(attribute));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug308_StandbyRimIsVisibleWithoutRestylingAConnectedTrack(bool dark)
    {
        var disc = new VinylPlaceholder();
        Assert.IsFalse(disc.IsHitTestVisible);
        var background = CapsuleContrastPolicy.ReferenceTaskbar(dark);
        foreach (var mode in new[] { PlayerForegroundMode.Automatic, PlayerForegroundMode.DarkText, PlayerForegroundMode.LightText })
        {
            bool useDarkDisc = PlayerForegroundPolicy.ResolvePresentation(mode, false, !dark,
                new PlayerForegroundDecision(dark, false)).UsesLightText;
            disc.ApplyAppearance(highContrast: false);
            var face = (DrawingBrush)disc.PlaceholderDiscSurface.Fill;
            var rim = (SolidColorBrush)VinylPlaceholder.RimBrush(useDarkDisc, false, hasArtwork: false);
            Assert.IsTrue(face.IsFrozen && rim.IsFrozen);
            var edge = CapsuleContrastPolicy.Composite(rim.Color, background);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(edge, background) >= 3, mode.ToString());

            var artwork = (SolidColorBrush)VinylPlaceholder.RimBrush(useDarkDisc, false, hasArtwork: true);
            Assert.AreEqual(useDarkDisc ? 0x12 : 0x14, (int)artwork.Color.A);
            Assert.AreNotSame(rim, artwork);

            disc.ApplyAppearance(highContrast: true);
            Assert.AreSame(SystemColors.WindowTextBrush, VinylPlaceholder.RimBrush(useDarkDisc, true, false));
            Assert.AreNotSame(face, disc.PlaceholderDiscSurface.Fill);
            disc.ApplyAppearance(highContrast: false);
            Assert.AreSame(face, disc.PlaceholderDiscSurface.Fill);
        }
    }

    [TestMethod]
    public void Bug308_RecordAndLegacyNoteSearchDoNotShadowCoverOrCardSettings()
    {
        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
        {
            var entries = SettingsSearchIndex.Build(language);
            foreach (string query in new[] { "待机唱片", "待機唱片", "standby record", "idle disc", "待机音符", "待機音符", "小音符", "standby note" })
            {
                var hit = SettingsSearchPolicy.Search(query, entries).First();
                Assert.AreEqual(RecordKey, hit.TargetKey, query);
                Assert.AreEqual(SettingsSearchMode.Taskbar, hit.Mode, query);
                Assert.AreEqual("Settings.Capsule.Idle", hit.GroupKey, query);
            }
            foreach (var (query, target) in new[] { ("竖版唱片", "DesktopCard.Settings.Style.Title"), ("方形唱片", "Panel.Preferences.Layout"),
                     ("hide artwork", "DisplayModes.Rest.Row.HideArtwork.Title"), ("封面取色", "DisplayModes.CapsuleBackground.AlbumColor") })
                Assert.AreEqual(target, SettingsSearchPolicy.Search(query, entries).First().TargetKey, query);
            Assert.AreEqual("Common.Group.QuickLaunch", SettingsSearchPolicy.Search("音符", entries).First().GroupKey);
            foreach (var key in new[] { RecordKey, RecordKey + ".Description", "DisplayModes.Rest.Component.Artwork.Description",
                     "Media.QuickLaunch.FromNote.Description", "Settings.Preview.VerticalIdle", "Settings.Preview.VerticalEmpty",
                     "Settings.Preview.VerticalIdleOptions", "Settings.Preview.VerticalIdleNotice" })
            {
                string value = Translations.Get(key, language);
                StringAssert.Contains(value, language == LocalizationLanguage.English ? "record" : "唱片", key);
            }
        }
    }

    [STATestMethod]
    public void Bug308_SearchFindsTheGeneratedRecordRowWithoutEnablingIt()
    {
        var record = new TaskbarRestComponentSettingItem(TaskbarRestComponent.Artwork, false, false, useQuickLaunchName: true);
        var items = new ItemsControl
        {
            ItemsSource = new[] { new TaskbarRestComponentSettingItem(TaskbarRestComponent.Spectrum, false, true), record },
            ItemTemplate = (DataTemplate)XamlReader.Parse("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                              xmlns:local="clr-namespace:AFMediaBar.Components;assembly=AFMediaBar">
                    <local:SettingsRow Title="{Binding DisplayName}">
                        <ToggleButton AutomationProperties.Name="{Binding DisplayName}" IsChecked="{Binding IsVisible, Mode=TwoWay}" />
                    </local:SettingsRow>
                </DataTemplate>
                """)
        };
        var group = new SettingsGroup { Content = items };
        group.Measure(new Size(420, 360));
        group.Arrange(new Rect(0, 0, 420, 360));
        var destination = SettingsSearchLocator.Locate(group, SettingsSearchIndex.FindTarget(RecordKey)!.Value);
        Assert.IsInstanceOfType<SettingsRow>(destination.Anchor);
        Assert.IsInstanceOfType<ToggleButton>(destination.Focus);
        var toggle = (ToggleButton)destination.Focus!;
        Assert.AreSame(record, toggle.DataContext);
        Assert.AreEqual(Translations.Get(RecordKey), AutomationProperties.GetName(toggle));
        Assert.AreSame(toggle, ((SettingsRow)destination.Anchor).Content);
        Assert.AreEqual(false, toggle.IsChecked);
        Assert.IsFalse(record.IsVisible);
        Assert.IsNull(destination.Notice);
    }
}
