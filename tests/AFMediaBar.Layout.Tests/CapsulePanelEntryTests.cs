using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.Views.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsulePanelEntryTests
{
    [TestMethod]
    public void Bug298_PanelHandleTracksTheTextSlotIndependentlyOfHoverControls()
    {
        var settings = new AppSettings
        {
            TaskbarBarEnabled = true,
            LayoutOrientationMode = LayoutOrientationMode.Auto,
            TaskbarExperience = TaskbarExperienceSettings.Default with { FullPanelEntryVisible = true }
        };
        void Check(CapsulePreviewLayout layout, bool visible, string key, bool hovering = true)
        {
            var result = DisplayModesPage.ResolvePanelEntry(settings, layout, hovering);
            Assert.AreEqual(visible, result.Visible, key);
            Assert.AreEqual("DisplayModes.Rest.Row.Entry." + key, result.Description);
            foreach (var language in Enum.GetValues<LocalizationLanguage>())
                Assert.AreNotEqual(result.Description, Translations.Get(result.Description, language));
        }

        var horizontal = CapsulePreviewLayout.Create(settings, idle: false);
        var vertical = CapsulePreviewLayout.Create(settings, idle: false, effectiveOrientation: LayoutOrientationMode.Vertical, wideVertical: true);
        foreach (bool toolbar in new[] { false, true })
        {
            settings.TaskbarExperience = settings.TaskbarExperience with { HoverLayerEnabled = toolbar };
            Check(horizontal, true, "Description");
            Check(vertical, true, "Vertical");
            Check(horizontal, false, "Description", hovering: false);
            Check(CapsulePreviewLayout.Create(settings, idle: true), false, "Idle");
            Check(CapsulePreviewLayout.Create(settings, idle: false, effectiveOrientation: LayoutOrientationMode.Vertical), false, "NoText");
            Check(CapsulePreviewLayout.Create(settings, idle: false, availableWidth: 52), false, "NoText");
            Check(CapsulePreviewLayout.Create(settings, idle: false, availableWidth: 0), false, "NoText");
        }

        settings.TaskbarBarEnabled = false;
        Check(horizontal, false, "Hidden");
        settings.TaskbarBarEnabled = true;
        settings.TaskbarExperience = settings.TaskbarExperience with { FullLayerEnabled = false };
        Check(vertical, false, "Disabled");
        settings.TaskbarExperience = settings.TaskbarExperience with { FullLayerEnabled = true };
        Check(vertical, true, "Vertical");
        settings.TaskbarExperience = settings.TaskbarExperience with { FullPanelEntryVisible = false };
        Check(horizontal, false, "Description");
    }
}
