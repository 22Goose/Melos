using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class InteractionGuideTests
{
    [TestMethod]
    public void Bug168_OnlyOutputSelectionShowsTheDeviceDelayOnEitherSurface()
    {
        string volume = Translations.Format("Interaction.Guide.Volume", AudioApplyPolicy.MediaVolumeStepPercent);
        string device = Translations.Format("Interaction.Guide.Device", AudioApplyPolicy.OutputDevicePreviewDelayMilliseconds / 1000d);
        Assert.AreNotEqual(volume, device);
        Assert.AreEqual(device, InteractionViewModel.DescribeWheel(WheelAction.OutputDevice));
        Assert.AreEqual(device, InteractionViewModel.DescribeWheel(TrayWheelBehavior.SwitchOutputDevice));
        Assert.AreEqual(volume, InteractionViewModel.DescribeWheel(WheelAction.CurrentApplicationVolume));
        Assert.AreEqual(volume, InteractionViewModel.DescribeWheel(TrayWheelBehavior.AdjustVolume));
        Assert.AreEqual(Translations.Get("Interaction.Guide.Track"), InteractionViewModel.DescribeWheel(WheelAction.PreviousNext));
        Assert.AreEqual(Translations.Get("Interaction.Guide.Player"), InteractionViewModel.DescribeWheel(WheelAction.SwitchMediaSource));
        Assert.AreEqual(Translations.Get("Interaction.Guide.None"), InteractionViewModel.DescribeWheel(WheelAction.Disabled));
        Assert.AreEqual(Translations.Get("Interaction.Guide.None"), InteractionViewModel.DescribeWheel(TrayWheelBehavior.Disabled));
        Assert.AreEqual(Enum.GetValues<WheelAction>().Length,
            Enum.GetValues<WheelAction>().Select(InteractionViewModel.DescribeWheel).Distinct().Count());
    }

    [DataTestMethod]
    [DataRow("滚轮提示")]
    [DataRow("wheel tips")]
    [DataRow("滾輪提示")]
    public void Bug168_WheelHintSearchRoutesToTheGroupSharedByTheTwoSurfaces(string query)
    {
        var hit = SettingsSearchPolicy.Search(query, SettingsSearchIndex.Entries).First();
        Assert.AreEqual(SettingsPageKey.Interaction, hit.Page);
        Assert.AreEqual("Interaction.Row.WheelHints.Title", hit.TargetKey);
        Assert.AreEqual("Common.Group.SharedModifier", hit.GroupKey);
    }

    [TestMethod]
    public void Bug169_InactiveTargetsLinkToVisibilityBeforeOrientationAndArtwork()
    {
        foreach (bool enabled in new[] { false, true })
        foreach (bool hide in new[] { false, true })
        foreach (var orientation in Enum.GetValues<LayoutOrientationMode>())
        {
            var settings = new AppSettings
            {
                TaskbarBarEnabled = enabled,
                LayoutOrientationMode = orientation,
                TaskbarExperience = TaskbarExperienceSettings.Default with { HideCapsuleArtwork = hide }
            };
            string? expected = !enabled ? "DisplayModes.Placement.Row.Enabled.Title" :
                orientation == LayoutOrientationMode.Vertical ? "DisplayModes.Placement.Row.Orientation.Title" :
                hide ? "DisplayModes.Rest.Row.HideArtwork.Title" : null;
            var key = InteractionViewModel.FindHiddenTarget(settings);
            Assert.AreEqual(expected, key);
            if (key != null)
            {
                var link = SettingsSearchIndex.FindTarget(key);
                Assert.AreEqual(SettingsPageKey.DisplayModes, link?.Page);
                Assert.AreEqual(SettingsSearchMode.Taskbar, link?.Mode);
                Assert.AreEqual(key, link?.TargetKey);
            }
            Assert.AreEqual(enabled, settings.TaskbarBarEnabled);
            Assert.AreEqual(hide, settings.TaskbarExperience.HideCapsuleArtwork);
            Assert.AreEqual(orientation, settings.LayoutOrientationMode);
        }
    }
}
