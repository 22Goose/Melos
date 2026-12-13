using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Pages;
using AFMediaBar.Views.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Part = AFMediaBar.Classes.Settings.TaskbarRestComponent;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    public void Bug207_AppearanceResetRaisesTheSameTitleSizeNotificationAsMovingTheSlider()
    {
        SettingsManager.SetUserDefaults(null);
        SettingsManager.Replace(new AppSettings());
        var vm = new DisplayModesViewModel(new FakeDisplayMonitorService(), new TaskbarLengthConstraintsService(), new LocalizationService());
        var initial = vm.PreviewTitleSize;
        var displayed = initial;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.PreviewTitleSize)) displayed = vm.PreviewTitleSize;
        };

        SettingsManager.SetTaskbarExperienceSettings(SettingsManager.Current.TaskbarExperience with { MediaFontSizePercent = 80 });
        Assert.AreNotEqual(initial, displayed);
        Assert.AreEqual(vm.PreviewTitleSize, displayed);
        SettingsManager.ResetAppearance();
        Assert.AreEqual(initial, displayed);
        var saved = SettingsManager.Current.Clone();
        saved.TaskbarExperience = saved.TaskbarExperience with { MediaFontSizePercent = 95 };
        SettingsManager.SetUserDefaults(saved);
        SettingsManager.ResetAppearance();
        Assert.AreEqual(95, SettingsManager.Current.TaskbarExperience.MediaFontSizePercent);
        Assert.AreEqual(vm.PreviewTitleSize, displayed);
        SettingsManager.Replace(new AppSettings());
        Assert.AreEqual(initial, displayed);
    }
}

/// <summary>胶囊预览跳到正确的待机开关或外观滑块。/ Verify the destinations of idle parts and the appearance slider.</summary>
[TestClass]
public sealed class CapsulePreviewNavigationTests
{
    private static string Pages => Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages");

    [TestMethod]
    [DataRow("NotePart", Part.Artwork)]
    [DataRow("SpectrumPart", Part.Spectrum)]
    [DataRow("PlaybackPart", Part.MediaControls)]
    [DataRow("DevicePart", Part.OutputDevice)]
    [DataRow("VolumePart", Part.Volume)]
    public void Bug206_IdleButtonsLocateTheirOwnSwitchRegardlessOfOrder(string name, Part target)
    {
        var markup = XDocument.Load(Path.Combine(Pages, "DisplayModesPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var button = markup.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
        var tag = (string?)button.Attribute("Tag");
        Assert.AreEqual("PreviewPart_Click", (string?)button.Attribute("Click"));
        Assert.AreEqual(target, DisplayModesPage.IdlePreviewTarget(tag, false));
        Assert.AreEqual(Part.Artwork, DisplayModesPage.IdlePreviewTarget("note", true));
        Assert.IsNull(DisplayModesPage.IdlePreviewTarget("idle", false));
        Assert.AreEqual(Part.Artwork, DisplayModesPage.IdlePreviewTarget("idle", true));
    }

    [TestMethod]
    public void Bug206_ThePreviewRebindsNamesAndOnlyFocusesAnIdleOption()
    {
        var source = File.ReadAllText(Path.Combine(Pages, "DisplayModesPage.xaml.cs"));
        var focus = source.Split("private bool FocusIdleOption(")[1].Split("private void PreviewPart_Click(")[0];
        StringAssert.Contains(focus, "ContainerFromItem(entry)");
        StringAssert.Contains(focus, "toggle.Focus()");
        StringAssert.Contains(focus, "row.BringIntoView()");
        Assert.IsFalse(focus.Contains("IsChecked", StringComparison.Ordinal));
        foreach (var button in new[] { "SpectrumPart", "PlaybackPart", "DevicePart", "VolumePart" })
            StringAssert.Contains(source, $"Label({button}, idle ?");
    }

    [TestMethod]
    public void Bug206_TheIdleOutlineFollowsFocusWithoutBlockingInput()
    {
        var markup = XDocument.Load(Path.Combine(Pages, "DisplayModesPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var outline = markup.Descendants().Single(el => (string?)el.Attribute(x + "Name") == "IdleFocusOutline");
        Assert.AreEqual("False", (string?)outline.Attribute("IsHitTestVisible"));
        StringAssert.Contains((string)outline.Attribute("Visibility")!, "IsKeyboardFocusWithin, ElementName=IdleComponentToggle");
    }

    [TestMethod]
    public void Bug207_ThePreviewTextLeadsToANamedMediaSizeSlider()
    {
        var markup = XDocument.Load(Path.Combine(Pages, "AppearancePage.xaml"));
        var slider = markup.Descendants().Single(e => e.Name.LocalName == "Slider" &&
            ((string?)e.Attribute("Value"))?.Contains("ViewModel.MediaFontSizePercent") == true);
        Assert.AreEqual("{DynamicResource Loc.Appearance.Row.MediaFontSize.Title}",
            (string?)slider.Attribute("AutomationProperties.Name"));
    }
}
