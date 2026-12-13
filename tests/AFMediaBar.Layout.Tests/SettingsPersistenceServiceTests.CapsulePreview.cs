using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Part = AFMediaBar.Classes.Settings.TaskbarRestComponent;

namespace AFMediaBar.Layout.Tests;

/// <summary>胶囊预览使用实际任务栏长度作取舍，示意缩放不影响设置。/ Real capsule lengths determine fitting independently of the illustrated size.</summary>
public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    public void Bug185_CapsulePreviewUsesEffectiveLengthAndRestoresAfterTemporaryLimits()
    {
        SettingsManager.Replace(new AppSettings());
        var limits = new TaskbarLengthConstraintsService();
        var vm = new DisplayModesViewModel(new FakeDisplayMonitorService(), limits, new LocalizationService());
        Assert.IsTrue(double.IsNaN(vm.TaskbarWidthPreviewDip));
        vm.TaskbarWidthMode = TaskbarLengthMode.Fixed;
        vm.FixedTaskbarLengthDip = 285;
        CapsulePreviewLayout Preview() => CapsulePreviewLayout.Create(SettingsManager.Current, false, vm.TaskbarWidthPreviewDip);
        var first = Preview();
        Assert.AreEqual(285d, vm.TaskbarWidthPreviewDip);
        Assert.IsFalse(first.Trimmed);
        limits.Update(120, 320);
        Assert.AreEqual(first.DisplayWidthDip, Preview().DisplayWidthDip);
        CollectionAssert.AreEqual(first.Parts.ToArray(), Preview().Parts.ToArray());
        Assert.IsFalse(Preview().PlayOnly);
        vm.SpectrumVisible = false;
        Assert.AreEqual(first.DisplayWidthDip, Preview().DisplayWidthDip);
        Assert.IsFalse(Preview().Parts.Contains(Part.Spectrum));
        vm.SpectrumVisible = true;

        vm.FixedTaskbarLengthDip = 315;
        var requested = Preview();
        limits.Update(120, 192);
        Assert.AreEqual(192d, vm.TaskbarWidthPreviewDip);
        Assert.AreEqual(315d, SettingsManager.Current.TaskbarExperience.FixedLengthDip);
        Assert.IsTrue(Preview().PlayOnly);
        Assert.IsTrue(Preview().DisplayWidthDip < requested.DisplayWidthDip);
        limits.Update(120, 1200);
        Assert.AreEqual(315d, vm.TaskbarWidthPreviewDip);
        Assert.AreEqual(requested.DisplayWidthDip, Preview().DisplayWidthDip);
        Assert.IsFalse(Preview().Trimmed);
    }

    [TestMethod]
    public void Bug185_CapsulePreviewUsesPhysicalReadingAndTransportWidthsAtExactFit()
    {
        var app = new AppSettings();
        // 5 inset + 30 artwork + 44 reading room + 20 spectrum + 76 transport + 3 gaps of 5 + 14 margin.
        var exact = CapsulePreviewLayout.Create(app, false, 204);
        Assert.IsFalse(exact.Trimmed);
        Assert.IsFalse(CapsulePreviewLayout.Create(app, false, 208).PlayOnly);
        Assert.IsTrue(CapsulePreviewLayout.Create(app, false, 203).PlayOnly);
        var metrics = new TaskbarRestMetrics(30, 20, 24);
        foreach (double measured in new[] { 0d, 34d, 100_000d })
        {
            var parts = exact.Parts.ToList();
            Assert.IsFalse(metrics.Fit(parts, true, 204, 5, measured, 5).PlayOnly);
            Assert.IsTrue(metrics.Fit(parts, true, 203, 5, measured, 5).PlayOnly);
        }
        Assert.IsFalse(metrics.Fit(exact.Parts.ToList(), true, 203, 5, 12, 5).PlayOnly);

        app.TaskbarExperience = app.TaskbarExperience with { CapsuleMotionMode = CapsuleMotionMode.Quiet };
        Assert.IsFalse(CapsulePreviewLayout.Create(app, false, 200).PlayOnly);
        app.TaskbarExperience = app.TaskbarExperience with
        {
            HideCapsuleArtwork = true, MediaControlsVisible = false, SpectrumVisible = false,
            OutputDeviceVisible = true, VolumeVisible = true, RestComponentOrder = [Part.Volume, Part.OutputDevice]
        };
        var without = CapsulePreviewLayout.Create(app, false, 208);
        CollectionAssert.AreEqual(new[] { Part.MediaText, Part.Volume, Part.OutputDevice }, without.Parts.ToArray());
        Assert.IsFalse(without.Trimmed);
        var single = CapsulePreviewLayout.Create(app, false, 120);
        CollectionAssert.AreEqual(new[] { Part.MediaText, Part.Volume }, single.Parts.ToArray());
        Assert.IsTrue(single.Trimmed);
        Assert.IsFalse(single.PlayOnly);
    }

    [TestMethod]
    public void Bug185_CapsulePreviewKeepsWholeIllustratedButtonsWhenSpaceIsTight()
    {
        var app = new AppSettings();
        app.TaskbarExperience = app.TaskbarExperience with
        {
            ComponentSpacingDip = 32, OutputDeviceVisible = true, VolumeVisible = true,
            RestComponentOrder = [Part.Volume, Part.Spectrum, Part.OutputDevice, Part.MediaControls]
        };
        var minimum = CapsulePreviewLayout.Create(app, false, TaskbarExperienceSettings.MinimumStoredFixedLengthDip);
        Assert.AreEqual(208d, minimum.DisplayWidthDip);
        Assert.IsTrue(minimum.DisplayWidthDip >= 56 + 32 + 33);
        Assert.IsFalse(minimum.ShowProgress);
        var narrow = CapsulePreviewLayout.Create(app, false, 208);
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.MediaText, Part.MediaControls }, narrow.Parts.ToArray());
        Assert.IsTrue(narrow.PlayOnly && narrow.ShowProgress);
        Assert.IsTrue(narrow.DisplayWidthDip >= 9 + 56 + 60 + 33 + 2 * 32 + 19);
        var medium = CapsulePreviewLayout.Create(app, false, 285);
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.MediaText, Part.Volume, Part.MediaControls }, medium.Parts.ToArray());
        var wide = CapsulePreviewLayout.Create(app, false, 397);
        Assert.IsFalse(wide.Trimmed);
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.MediaText, Part.Volume, Part.Spectrum, Part.OutputDevice, Part.MediaControls },
            wide.Parts.ToArray());
        Assert.IsTrue(wide.DisplayWidthDip >= 9 + 56 + 60 + 26 + 32 + 26 + 66 + 5 * 32 + 19);
        Assert.IsTrue(wide.DisplayWidthDip <= CapsulePreviewLayout.MaximumDisplayWidthDip);
        Assert.IsTrue(double.IsNaN(CapsulePreviewLayout.Create(app, true, 120).DisplayWidthDip));
    }

    [TestMethod]
    public void Bug185_CapsulePreviewAndHorizontalBarUseOneTrackLabel()
    {
        Assert.AreEqual("归途 · 小舟", TaskBarMediaControl.ResolveHorizontalTitleText("归途", "小舟"));
        Assert.AreEqual("Mira", TaskBarMediaControl.ResolveHorizontalTitleText("", "Mira"));
        Assert.AreEqual("Echo", TaskBarMediaControl.ResolveHorizontalTitleText("Echo", null));
        Assert.AreEqual("Echo", TaskBarMediaControl.ResolveHorizontalTitleText("Echo", ""));
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var player = XDocument.Load(Path.Combine(root, "Components/TaskBarMediaControl.xaml"));
        var play = player.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "TaskbarRestPlayPauseButton");
        Assert.AreEqual((double)play.Attribute("Width")!, new TaskbarRestMetrics(30, 20, 24).PlayButtonWidth);
    }

    [TestMethod]
    public void Bug187_CapsulePreviewWidthAndMaterialHaveNamedKeyboardTargets()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar"));
        var markup = XDocument.Load(Path.Combine(root, "Views/Pages/DisplayModesPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Named(string name) => markup.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
        foreach (string name in new[] { "FixedWidthOption", "AutomaticWidthOption", "FixedWidthSlider", "CapsuleSolidColorInput",
            "CapsuleBackgroundTransparentOption", "CapsuleBackgroundFrostedOption", "CapsuleBackgroundAlbumColorOption", "CapsuleBackgroundSolidColorOption" })
        {
            var control = Named(name);
            Assert.IsNotNull(control.Attribute("AutomationProperties.Name"), name);
            Assert.IsTrue(control.Ancestors().Any(e => (string?)e.Attribute("GotKeyboardFocus") == "OnPlayingOptionFocused"), name);
        }
        Assert.IsNotNull(Named("FixedWidthSlider").Attribute("AutomationProperties.HelpText"));
        Assert.AreEqual("CharacterEllipsis", (string?)Named("PreviewTrackTitle").Attribute("TextTrimming"));
        Assert.AreEqual(1, Named("TextPart").Descendants().Count(e => e.Name.LocalName == "TextBlock"));
        var arrangement = markup.Descendants().Single(e =>
            (string?)e.Attribute("Header") == "{DynamicResource Loc.Settings.Capsule.Arrangement}");
        Assert.AreEqual("OnPlayingOptionFocused", (string?)arrangement.Attribute("GotKeyboardFocus"));
    }

    [TestMethod]
    public void Bug188_CapsulePreviewVerticalIdleDependsOnlyOnNoteAndKeepsHorizontalChoices()
    {
        var app = new AppSettings { LayoutOrientationMode = LayoutOrientationMode.Vertical };
        app.TaskbarExperience = app.TaskbarExperience with { IdleComponents = [Part.Volume] };
        Assert.AreEqual(0, CapsulePreviewLayout.Create(app, true, 285).Parts.Count);
        app.TaskbarExperience = app.TaskbarExperience with { IdleComponents = [Part.Volume, Part.Artwork] };
        Assert.AreEqual(Part.Artwork, CapsulePreviewLayout.Create(app, true, 285).Parts.Single());
        app.LayoutOrientationMode = LayoutOrientationMode.Horizontal;
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.Volume }, CapsulePreviewLayout.Create(app, true, 285).Parts.ToArray());
    }
}
