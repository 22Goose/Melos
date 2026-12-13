using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    public void Bug319_VerticalPreviewTracksUsableCoverSpaceAndTheSelectedDisplay()
    {
        SettingsManager.Replace(new AppSettings { TaskbarTargetMonitorDeviceIds = ["DISPLAY2"] });
        var displays = new FakeDisplayMonitorService();
        var limits = new TaskbarLengthConstraintsService();
        using var language = new LocalizationService();
        var view = new DisplayModesViewModel(displays, limits, language);
        var interaction = new InteractionViewModel(language, displays, limits);
        var first = new object();
        var second = new object();
        limits.ReportLayout(first, "DISPLAY1", TaskbarEdge.Right, 80, 125);
        void Report(double height) => limits.ReportLayout(second, "DISPLAY2", TaskbarEdge.Left, 48, height);
        int updates = 0;
        limits.DirectionChanged += (_, _) => updates++;
        Report(8);
        Report(0);
        Report(19.99);
        Assert.AreEqual(1, updates);
        Assert.AreEqual("DisplayModes.Placement.Row.Position.Title", interaction.HiddenTargetKey);
        Assert.IsTrue(view.CreateCapsulePreview(false).Trimmed);
        Assert.AreEqual(0, view.CreateCapsulePreview(false).Parts.Count);
        Assert.AreEqual(0, view.CreateCapsulePreview(true).Parts.Count);

        Report(20);
        Report(60);
        Assert.AreEqual(2, updates);
        CollectionAssert.AreEqual(new[] { TaskbarRestComponent.Artwork }, view.CreateCapsulePreview(false).Parts.ToArray());
        Assert.AreEqual("DisplayModes.Placement.Row.Orientation.Title", interaction.HiddenTargetKey);
        Report(3);
        Assert.AreEqual(3, updates);
        view.ShowOnlyOnMonitor(view.TaskbarMonitorOptions.Single(item => item.DeviceId == "DISPLAY1"));
        Assert.IsTrue(view.IsWideVertical);
        Assert.IsTrue(view.CreateCapsulePreview(false).Parts.Contains(TaskbarRestComponent.MediaText));
        view.ShowOnlyOnMonitor(view.TaskbarMonitorOptions.Single(item => item.DeviceId == "DISPLAY2"));
        Assert.AreEqual(0, view.CreateCapsulePreview(false).Parts.Count);
        SettingsManager.Current.TaskbarBarEnabled = false;
        Assert.AreEqual("DisplayModes.Placement.Row.Enabled.Title", interaction.HiddenTargetKey);
    }
}
