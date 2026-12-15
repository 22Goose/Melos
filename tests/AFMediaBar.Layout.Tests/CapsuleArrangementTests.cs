using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Part = AFMediaBar.Classes.Settings.TaskbarRestComponent;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    public void Bug189_MediaResetClearsTheHiddenSpectrumHintWithoutReopeningTheEditor()
    {
        SettingsManager.SetUserDefaults(null);
        SettingsManager.Replace(new AppSettings());
        var vm = new DisplayModesViewModel(new FakeDisplayMonitorService(), new TaskbarLengthConstraintsService(), new LocalizationService());
        var spectrum = vm.RestOrderEntries.Single(item => item.Component == Part.Spectrum);
        SettingsManager.SetTaskbarExperienceSettings(SettingsManager.Current.TaskbarExperience with { SpectrumVisible = false });
        Assert.AreEqual("Media.Spectrum.Visible.Title", spectrum.OrderSettingKey);
        SettingsManager.ResetExtraFeatures();
        Assert.IsTrue(vm.SpectrumVisible);
        Assert.IsFalse(spectrum.HasOrderStatus);
        Assert.IsNull(spectrum.OrderSettingKey);

        var reloaded = SettingsManager.Current.Clone();
        reloaded.TaskbarExperience = reloaded.TaskbarExperience with { SpectrumVisible = false };
        SettingsManager.Replace(reloaded);
        Assert.AreEqual("Media.Spectrum.Visible.Title", spectrum.OrderSettingKey);
    }
}

/// <summary>排列区分播放时的显隐、待机偏好和布局限制。/ Playback visibility, idle preferences and layout constraints in the order list.</summary>
[TestClass]
public sealed class CapsuleArrangementTests
{
    [TestMethod]
    [DataRow(Part.Artwork, "DisplayModes.Rest.Row.HideArtwork.Title")]
    [DataRow(Part.OutputDevice, "DisplayModes.Rest.Row.DeviceButton.Title")]
    [DataRow(Part.Volume, "DisplayModes.Rest.Row.VolumeButton.Title")]
    [DataRow(Part.Spectrum, "Media.Spectrum.Visible.Title")]
    [DataRow(Part.MediaControls, "DisplayModes.Rest.Row.Controls.Title")]
    [DataRow(Part.Favorite, "DisplayModes.Rest.Row.Favorite.Title")]
    public void Bug189_DisabledPartsPointToTheirOwnSwitchWithoutChangingIdle(Part part, string setting)
    {
        var app = new AppSettings
        {
            TaskbarExperience = TaskbarExperienceSettings.Default with
            {
                SpectrumVisible = false, MediaControlsVisible = false, HideCapsuleArtwork = true,
                OutputDeviceVisible = false, VolumeVisible = false, IdleComponents = [part]
            }
        };
        var before = app.TaskbarExperience;
        var entry = new TaskbarRestComponentSettingItem(part, part != Part.Artwork, true);
        entry.VisibilityChanged += _ => Assert.Fail("Order hints must not change idle choices.");
        var playing = CapsulePreviewLayout.Create(app, false);
        entry.RefreshOrderStatus(before, playing, 5, 6);
        Assert.AreEqual(setting, entry.OrderSettingKey);
        Assert.AreEqual(Translations.Get("DisplayModes.Rest.Order.Off"), entry.OrderStatus);
        StringAssert.Contains(entry.OrderSettingName, entry.DisplayName);
        StringAssert.Contains(entry.OrderSettingName, Translations.Get(setting));
        StringAssert.Contains(entry.OrderPosition, entry.OrderStatus);
        string initialPosition = entry.OrderPosition;
        entry.RefreshOrderStatus(before, playing, 4, 6);
        Assert.AreNotEqual(initialPosition, entry.OrderPosition);
        Assert.AreEqual(before, app.TaskbarExperience);
        Assert.IsTrue(entry.IsVisible);
    }

    [TestMethod]
    public void Bug189_EnabledButHiddenPartsFollowTheCurrentPlayingLayout()
    {
        var app = new AppSettings
        {
            TaskbarExperience = TaskbarExperienceSettings.Default with
            {
                LengthMode = TaskbarLengthMode.Fixed,
                OutputDeviceVisible = true, VolumeVisible = true, ComponentSpacingDip = 32,
                RestComponentOrder = [Part.Spectrum, Part.Volume, Part.MediaControls, Part.OutputDevice]
            }
        };
        var volume = new TaskbarRestComponentSettingItem(Part.Volume, true, true);
        void Refresh(double width) =>
            volume.RefreshOrderStatus(app.TaskbarExperience, CapsulePreviewLayout.Create(app, false, width), 4, 6);

        Refresh(TaskbarExperienceSettings.MinimumStoredFixedLengthDip);
        Assert.AreEqual("DisplayModes.Width.Row.Fixed.Title", volume.OrderSettingKey);
        Assert.AreEqual(Translations.Get("DisplayModes.Rest.Order.Width"), volume.OrderStatus);

        app.LayoutOrientationMode = LayoutOrientationMode.Vertical;
        Refresh(536);
        Assert.AreEqual("DisplayModes.Placement.Row.Orientation.Title", volume.OrderSettingKey);
        Assert.AreEqual(Translations.Get("DisplayModes.Rest.Order.Vertical"), volume.OrderStatus);
        var text = new TaskbarRestComponentSettingItem(Part.MediaText, false, true);
        text.RefreshOrderStatus(app.TaskbarExperience, CapsulePreviewLayout.Create(app, false), 2, 6);
        Assert.AreEqual(Translations.Get("DisplayModes.Rest.Order.NarrowSidebar"), text.OrderStatus);
        Assert.AreNotEqual(volume.OrderStatus, text.OrderStatus, "Wide vertical bars also support text.");

        app.LayoutOrientationMode = LayoutOrientationMode.Horizontal;
        Refresh(536);
        Assert.IsFalse(volume.HasOrderStatus);
        Assert.IsNull(volume.OrderSettingKey);
        Assert.AreEqual(string.Empty, volume.OrderSettingName);
    }

    [TestMethod]
    public void Bug189_SpacingAndOrderControlsExposeTheirTargetsAndTabOnlyStopsOnActions()
    {
        string page = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/DisplayModesPage.xaml");
        var markup = XDocument.Load(page);
        var spacing = markup.Descendants().Single(el => el.Name.LocalName == "Slider" &&
            ((string?)el.Attribute("Value"))?.Contains("ViewModel.ComponentSpacingDip") == true);
        Assert.AreEqual("{DynamicResource Loc.DisplayModes.Width.Row.Spacing.Title}",
            (string?)spacing.Attribute("AutomationProperties.Name"));
        var list = markup.Descendants().Single(el => (string?)el.Attribute("ItemsSource") == "{Binding ViewModel.RestOrderEntries}");
        Assert.AreEqual("False", (string?)list.Attribute("Focusable"));
        Assert.AreEqual("False", (string?)list.Descendants().Single(el => el.Name.LocalName == "SettingsRow").Attribute("Focusable"));
        Assert.AreEqual("OrderEntry_Click", (string?)list.Attribute("ButtonBase.Click"));
        var actions = list.Descendants().Where(el => el.Name.LocalName == "Button").ToArray();
        Assert.AreEqual(3, actions.Length);
        Assert.IsNull(actions[0].Attribute("Command"));
        Assert.AreEqual("{Binding OrderSettingName}", (string?)actions[0].Attribute("AutomationProperties.Name"));
        foreach (var arrow in actions.Skip(1))
            Assert.AreEqual("{Binding OrderPosition}", (string?)arrow.Attribute("AutomationProperties.HelpText"));
    }
}
