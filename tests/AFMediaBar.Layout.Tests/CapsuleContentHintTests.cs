using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using AFMediaBar.Views.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleContentHintTests
{
    [STATestMethod]
    public void Bug292_ContentHintsFollowTheEffectiveDirectionAndLanguageWithoutLosingHorizontalChoices()
    {
        var bar = TaskbarExperienceSettings.Default with
        {
            MediaTextAlignment = TaskbarMediaTextAlignment.Right,
            MediaControlsVisible = true, FavoriteVisible = true, OutputDeviceVisible = true, VolumeVisible = true
        };
        var settings = new AppSettings { LayoutOrientationMode = LayoutOrientationMode.Auto, TaskbarExperience = bar };
        string[] labels = ["Alignment", "Controls", "Favorite", "DeviceButton", "VolumeButton"];
        var rows = labels.Select(_ => new SettingsRow()).ToArray();

        foreach (var (orientation, wide) in new[] { (LayoutOrientationMode.Vertical, true),
            (LayoutOrientationMode.Vertical, false), (LayoutOrientationMode.Horizontal, false) })
        {
            var sample = CapsulePreviewLayout.Create(settings, idle: false, effectiveOrientation: orientation, wideVertical: wide);
            Assert.AreEqual(wide || !sample.Vertical, sample.Parts.Contains(TaskbarRestComponent.MediaText));
            foreach (var button in new[] { TaskbarRestComponent.MediaControls, TaskbarRestComponent.Favorite, TaskbarRestComponent.OutputDevice, TaskbarRestComponent.Volume })
                Assert.AreEqual(!sample.Vertical, sample.Parts.Contains(button));
            DisplayModesPage.SetContentHints(sample.Vertical, rows[0], rows[1], rows[2], rows[3], rows[4]);
            // Change languages in place, without running the orientation handler again.
            foreach (var language in Enum.GetValues<LocalizationLanguage>())
            for (int i = 0; i < rows.Length; i++)
            {
                var key = $"DisplayModes.Rest.Row.{labels[i]}.";
                string vertical = Translations.Get(key + "Vertical", language);
                string horizontal = Translations.Get(key + "Description", language);
                Assert.AreNotEqual(key + "Vertical", vertical);
                Assert.AreNotEqual(horizontal, vertical);
                rows[i].Resources["Loc." + key + "Vertical"] = vertical;
                rows[i].Resources["Loc." + key + "Description"] = horizontal;
                Assert.AreEqual(sample.Vertical ? vertical : horizontal, rows[i].Description);
            }
            Assert.AreEqual(bar, settings.TaskbarExperience);
        }
    }
}
