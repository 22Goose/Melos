using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Hover = AFMediaBar.Classes.Services.CapsulePreviewLayout.HoverState;
using Part = AFMediaBar.Classes.Settings.TaskbarRestComponent;

namespace AFMediaBar.Layout.Tests;

/// <summary>胶囊示意图和真实任务栏的行为边界。/ Visibility, fitting and controls shared by the preview and taskbar.</summary>
[TestClass]
public sealed class CapsulePreviewLayoutTests
{
    [TestMethod]
    public void Bug259_VerticalTrackAndOrderUseTheSameVisibleComponents()
    {
        var app = new AppSettings { LayoutOrientationMode = LayoutOrientationMode.Auto };
        app.TaskbarExperience = app.TaskbarExperience with
        {
            RestProgressVisible = true, HideCapsuleArtwork = true, VolumeVisible = true, IdleComponents = [Part.Volume]
        };
        var wide = CapsulePreviewLayout.Create(app, false, effectiveOrientation: LayoutOrientationMode.Vertical, wideVertical: true);
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.MediaText }, wide.Parts.ToArray());
        Assert.IsTrue(wide.ShowProgress);
        Assert.AreEqual(Hover.Vertical, wide.ResolveHover(app, true, double.NaN, 1200));
        var idle = CapsulePreviewLayout.Create(app, true, effectiveOrientation: LayoutOrientationMode.Vertical, wideVertical: true);
        Assert.AreEqual(0, idle.Parts.Count);
        Assert.IsFalse(idle.ShowProgress);
        app.TaskbarExperience = app.TaskbarExperience with { IdleComponents = [Part.Artwork], RestProgressVisible = false };
        var noRail = CapsulePreviewLayout.Create(app, false, effectiveOrientation: LayoutOrientationMode.Vertical, wideVertical: true);
        Assert.IsFalse(noRail.ShowProgress);
        Assert.AreEqual(Part.Artwork, CapsulePreviewLayout.Create(app, true,
            effectiveOrientation: LayoutOrientationMode.Vertical, wideVertical: true).Parts.Single());
        Assert.AreEqual(Part.Artwork, CapsulePreviewLayout.Create(app, false, effectiveOrientation: LayoutOrientationMode.Vertical).Parts.Single());
        var restored = CapsulePreviewLayout.Create(app, false, effectiveOrientation: LayoutOrientationMode.Horizontal);
        Assert.IsFalse(restored.Parts.Contains(Part.Artwork));
        Assert.IsTrue(restored.Parts.Contains(Part.Volume));
        Assert.AreEqual(LayoutOrientationMode.Auto, app.LayoutOrientationMode);
    }

    [TestMethod]
    public void Bug253_HoverPreviewNamesTheCauseWhenShortcutsCannotReplaceTheTitle()
    {
        var app = new AppSettings { LayoutOrientationMode = LayoutOrientationMode.Horizontal };
        app.TaskbarExperience = app.TaskbarExperience with { HoverLayerEnabled = true };
        for (int mask = 0; mask < 32; mask++)
        {
            var controls = new TaskbarHoverControlsSettings((mask & 1) != 0, (mask & 2) != 0,
                (mask & 4) != 0, (mask & 8) != 0, (mask & 16) != 0);
            app.TaskbarExperience = app.TaskbarExperience with { HoverControls = controls };
            foreach (bool timeline in new[] { false, true })
            {
                var sample = CapsulePreviewLayout.Create(app, false);
                var expected = mask == 0 ? Hover.Empty : mask == 16 && !timeline ? Hover.NoTimeline : Hover.Ready;
                double width = CapsulePreviewLayout.MinimumPlayingWidth(app, timeline);
                Assert.AreEqual(expected, sample.ResolveHover(app, timeline, double.NaN, 1200), $"mask={mask}, timeline={timeline}");
                Assert.AreEqual(expected, sample.ResolveHover(app, timeline, width, 1200));
                if (expected == Hover.Ready)
                {
                    Assert.AreEqual(Hover.Tight, sample.ResolveHover(app, timeline, double.NaN, width - 1));
                    Assert.AreEqual(Hover.Tight, sample.ResolveHover(app, timeline, width - 1, 1200));
                }
            }
        }

        var narrow = CapsulePreviewLayout.Create(app, false, 1200, 90);
        Assert.AreEqual(Hover.Tight, narrow.ResolveHover(app, true, 1200, 90));
        Assert.IsTrue(CapsulePreviewLayout.MinimumPlayingWidth(app, false) < CapsulePreviewLayout.MinimumPlayingWidth(app));
        app.TaskbarExperience = app.TaskbarExperience with { HoverLayerEnabled = false };
        Assert.AreEqual(Hover.Off, CapsulePreviewLayout.Create(app, false).ResolveHover(app, true, double.NaN, 1200));
        app.LayoutOrientationMode = LayoutOrientationMode.Vertical;
        Assert.AreEqual(Hover.Vertical, CapsulePreviewLayout.Create(app, false).ResolveHover(app, true, double.NaN, 1200));
    }

    [TestMethod]
    public void Bug253_OnlyShowTimelineForADemoOrTrackWithDuration()
    {
        var preview = new AFMediaBar.ViewModels.Windows.SettingsWindowViewModel();
        var radio = AFMediaBar.Classes.Models.MediaSnapshot.Disconnected with { IsConnected = true, Title = "Radio" };
        Assert.IsTrue(preview.PreviewHasTimeline);
        preview.UpdatePreview(radio);
        Assert.IsFalse(preview.PreviewHasTimeline);
        preview.UpdatePreview(radio with { Duration = 240 });
        Assert.IsTrue(preview.PreviewHasTimeline);
        preview.UpdatePreview(radio with { Duration = -1 });
        Assert.IsFalse(preview.PreviewHasTimeline);
        preview.UpdatePreview(null);
        Assert.IsTrue(preview.PreviewHasTimeline);
    }

    [TestMethod]
    public void Bug253_HoverButtonsOpenCapsuleOptionsEvenWhenOtherSurfacesUseTheSameLabel()
    {
        var page = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/DisplayModesPage.xaml"));
        var markup = XDocument.Load(page);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var strip = markup.Descendants().Single(el => (string?)el.Attribute(x + "Name") == "HoverPreview");
        var buttons = strip.Descendants().Where(el => el.Name.LocalName == "Button").ToArray();
        Assert.AreEqual(6, buttons.Length);
        foreach (var button in buttons)
        {
            Assert.IsTrue(button.Attributes().Any(a => a.Name.LocalName == "AutomationProperties.Name"));
            var hit = SettingsSearchIndex.FindTarget((string)button.Attribute("Tag")!, SettingsSearchMode.Taskbar);
            Assert.AreEqual("Common.HoverLayer", hit?.GroupKey);
        }

        foreach (string query in new[] { "悬停预览", "懸停預覽", "hover preview" })
            Assert.AreEqual("Common.HoverLayer", SettingsSearchPolicy.Search(query, SettingsSearchIndex.Entries).First().GroupKey);
    }

    [TestMethod]
    public void Bug124_PreviewIsOutsideScrollingOptionsAndEachVisiblePartHasAKeyboardTarget()
    {
        var pages = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages"));
        var markup = XDocument.Load(Path.Combine(pages, "DisplayModesPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Named(string name) => markup.Descendants().Single(el => (string?)el.Attribute(x + "Name") == name);
        var stage = Named("PreviewStage");
        Assert.AreSame(Named("PageScroll").Parent, stage.Parent);
        Assert.IsFalse(stage.Ancestors().Any(el => el.Name.LocalName == "ScrollViewer"));
        foreach (string part in new[] { "ArtPart", "TextPart", "ProgressPart", "SpectrumPart", "DevicePart", "VolumePart",
                                       "PlaybackPart", "FavoritePart", "NotePart", "EmptyPreview" })
        {
            var button = Named(part);
            Assert.AreEqual("Button", button.Name.LocalName);
            Assert.IsTrue(button.Ancestors().Contains(stage));
            Assert.IsTrue(button.Attributes().Any(a => a.Name.LocalName == "AutomationProperties.Name"));
            Assert.AreEqual("PreviewPart_Click", (string?)button.Attribute("Click"));
        }
        StringAssert.Contains((string)Named("FavoriteToggle").Attribute("IsChecked")!, "ViewModel.FavoriteVisible");
        StringAssert.Contains((string)Named("MediaControlsToggle").Attribute("IsChecked")!, "ViewModel.MediaControlsVisible");
    }

    [TestMethod]
    public void Bug124_PlayingAndIdleFollowIndependentVisibilityAndOneOrder()
    {
        var app = new AppSettings
        {
            TaskbarExperience = TaskbarExperienceSettings.Default with
            {
                HideCapsuleArtwork = true, OutputDeviceVisible = true, VolumeVisible = true,
                MediaControlsVisible = false, RestComponentOrder = [Part.Volume, Part.Spectrum, Part.OutputDevice],
                IdleComponents = [Part.Artwork, Part.MediaControls, Part.Volume]
            }
        };
        var snapshot = app.TaskbarExperience;
        var playing = CapsulePreviewLayout.Create(app, false);
        var idle = CapsulePreviewLayout.Create(app, true);
        CollectionAssert.AreEqual(new[] { Part.MediaText, Part.Volume, Part.Spectrum, Part.OutputDevice }, playing.Parts.ToArray());
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.Volume, Part.MediaControls }, idle.Parts.ToArray());
        Assert.IsTrue(playing.ShowProgress);
        Assert.IsFalse(idle.ShowProgress);
        Assert.AreEqual(snapshot, app.TaskbarExperience);
    }

    [TestMethod]
    public void Bug124_VerticalKeepsCoverWhileConnectedAndRespectsAnEmptyIdleList()
    {
        var app = new AppSettings { LayoutOrientationMode = LayoutOrientationMode.Vertical };
        app.TaskbarExperience = app.TaskbarExperience with { HideCapsuleArtwork = true, IdleComponents = [] };
        var track = CapsulePreviewLayout.Create(app, false);
        Assert.AreEqual(Part.Artwork, track.Parts.Single());
        Assert.IsFalse(track.ShowProgress);
        Assert.AreEqual(0, CapsulePreviewLayout.Create(app, true).Parts.Count);
        app.LayoutOrientationMode = LayoutOrientationMode.Horizontal;
        Assert.AreEqual(0, CapsulePreviewLayout.Create(app, true).Parts.Count);
        app.TaskbarExperience = app.TaskbarExperience with { IdleComponents = null };
        Assert.AreEqual(Part.Artwork, CapsulePreviewLayout.Create(app, true).Parts.Single());
    }

    [TestMethod]
    public void Bug124_ForceMinimumWidthAndMaximumGapKeepsWholeButtonsInside()
    {
        var app = new AppSettings();
        app.TaskbarExperience = app.TaskbarExperience with
        {
            OutputDeviceVisible = true, VolumeVisible = true, ComponentSpacingDip = 32,
            RestComponentOrder = [Part.Spectrum, Part.Volume, Part.MediaControls, Part.OutputDevice]
        };
        var narrow = CapsulePreviewLayout.Create(app, false, TaskbarExperienceSettings.MinimumStoredFixedLengthDip);
        Assert.IsTrue(narrow.PlayOnly);
        Assert.IsTrue(narrow.Trimmed);
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.MediaControls }, narrow.Parts.ToArray());
        Assert.IsFalse(narrow.ShowProgress);
        var wide = CapsulePreviewLayout.Create(app, false, 536);
        Assert.IsFalse(wide.Trimmed);
        Assert.AreEqual(6, wide.Parts.Count);
        Assert.IsTrue(wide.ShowProgress);
    }

    [TestMethod]
    public void Bug124_FitKeepsOptionalWidgetOrderAndPreservesExactFit()
    {
        List<Part> parts = [Part.Artwork, Part.MediaText, Part.OutputDevice, Part.MediaControls, Part.Spectrum, Part.Volume];
        double WidthOf(Part part) => part == Part.MediaControls ? 70 : 25;
        var full = TaskbarRestLayoutPolicy.Fit(parts, true, 300, 300, 5, WidthOf, 30);
        Assert.IsFalse(full.PlayOnly);
        Assert.AreEqual(6, parts.Count);
        var shorter = TaskbarRestLayoutPolicy.Fit(parts, true, 230, 300, 5, WidthOf, 30);
        Assert.IsTrue(shorter.PlayOnly);
        Assert.IsFalse(shorter.IconsOnly);
        CollectionAssert.AreEqual(new[] { Part.Artwork, Part.MediaText, Part.OutputDevice, Part.MediaControls, Part.Volume }, parts);
    }

    [DataTestMethod]
    [DataRow("常驻播放控制")]
    [DataRow("播放鍵")]
    [DataRow("playback buttons")]
    public void Bug124_PlaybackSearchTargetsTheCapsuleInsteadOfTheExpandedPlayer(string query)
    {
        var hit = SettingsSearchPolicy.Search(query, SettingsSearchIndex.Entries).First();
        Assert.AreEqual("DisplayModes.Rest.Row.Controls.Title", hit.TargetKey);
        Assert.AreEqual("Settings.Capsule.Content", hit.GroupKey);
    }
}
