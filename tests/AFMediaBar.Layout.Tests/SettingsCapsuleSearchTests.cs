using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>核对边光动效和胶囊材质的多级搜索落点。 / Tests nested effect and material search prerequisites.</summary>
[TestClass, DoNotParallelize]
public sealed class SettingsCapsuleSearchTests
{
    private const string Light = "DisplayModes.Row.CapsuleRimLight.Title";
    private const string Mode = "DisplayModes.CapsuleMotion.Mode.Title";
    private const string Intensity = "DisplayModes.CapsuleMotion.Intensity.Title";
    private const string Beat = "DisplayModes.Rhythm.Title";
    private const string Material = "DisplayModes.CapsuleBackground.";
    private static readonly LocalizationLanguage[] Languages =
        [LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English];

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Bug317_SearchStopsAtTheFirstEnabledControlWithoutSwitchingEffects(bool enabled, bool stage)
    {
        var light = new ToggleButton { IsChecked = enabled };
        var modes = new ComboBox { Items = { "Quiet", "Stage" }, SelectedIndex = stage ? 1 : 0 };
        var beat = new ToggleButton { IsChecked = true };
        var intensity = new Slider { Minimum = 0, Maximum = 150, Value = 100 };
        var group = Group(Row(Light, light), Row(Mode, modes, enabled),
            Row(Beat, beat, enabled && !stage), Row(Intensity, intensity, enabled && stage));

        var mode = Locate(group, Mode);
        Assert.AreEqual(!enabled, mode.FollowAfterActivation);
        Assert.AreSame(enabled ? (FrameworkElement)modes : light, mode.Focus);
        if (enabled) Assert.IsNull(mode.Notice);
        else StringAssert.Contains(mode.Notice, Translations.Get(Light));
        foreach (var (key, choice, editor, usable) in new[]
        {
            (Beat, "DisplayModes.CapsuleMotion.Mode.Quiet", (FrameworkElement)beat, enabled && !stage),
            (Intensity, "DisplayModes.CapsuleMotion.Mode.KineticStage", intensity, enabled && stage)
        })
        {
            var result = Locate(group, key);
            Assert.AreEqual(!usable, result.FollowAfterActivation);
            Assert.AreSame(usable ? editor : enabled ? modes : light, result.Focus);
            Assert.IsTrue(result.Focus!.IsEnabled);
            if (usable) Assert.IsNull(result.Notice);
            else StringAssert.Contains(result.Notice, Translations.Get(choice));
            if (!enabled) StringAssert.Contains(result.Notice, Translations.Get(Light));
        }
        Assert.AreEqual(enabled, light.IsChecked);
        Assert.AreEqual(stage ? 1 : 0, modes.SelectedIndex);
        Assert.IsTrue(beat.IsChecked == true);
        Assert.AreEqual(100d, intensity.Value);
    }

    [TestMethod]
    public void Bug317_ModeNamesAndEffectValuesStayDistinctInEveryLanguage()
    {
        foreach (var language in Languages)
        {
            var entries = SettingsSearchIndex.Build(language);
            foreach (string key in new[] { Mode, Beat, Light, Intensity, "DisplayModes.CapsuleMotion.Mode.Quiet", "DisplayModes.CapsuleMotion.Mode.KineticStage" })
            foreach (var typed in Languages)
            {
                string text = Translations.Get(key, typed);
                var hit = SettingsSearchPolicy.Search(text, entries).First();
                Assert.AreEqual(key.StartsWith("DisplayModes.CapsuleMotion.Mode.", StringComparison.Ordinal) ? Mode : key,
                    hit.TargetKey, $"{language} / {text}");
            }
        }
    }

    [TestMethod]
    public void Bug318_MaterialLabelsFindTheSpecificControlAcrossAllThreeLanguages()
    {
        foreach (var language in Languages)
        {
            var entries = SettingsSearchIndex.Build(language);
            foreach (string key in new[] { "Title", "Transparent", "FrostedGlass", "FrostedIntensity", "AlbumColor", "AlbumOpacity",
                         "SolidColor", "SolidOpacity", "SolidHex" })
            foreach (var typed in Languages)
            {
                string text = Translations.Get(Material + key, typed);
                var hit = SettingsSearchPolicy.Search(text, entries).First();
                Assert.AreEqual(Material + key, hit.TargetKey, $"{language} / {text}");
                Assert.AreEqual(SettingsSearchMode.Taskbar, hit.Mode);
                Assert.AreEqual("Settings.Capsule.Taskbar", hit.GroupKey);
            }
            foreach (string generic in new[] { "材质", "材質", "material", "不透明度", "opacity" })
                Assert.AreEqual(Material + "Title", SettingsSearchPolicy.Search(generic, entries).First().TargetKey, generic);
        }
    }

    [STATestMethod]
    [DataRow("FrostedGlass", "FrostedIntensity")]
    [DataRow("AlbumColor", "AlbumOpacity")]
    [DataRow("SolidColor", "SolidOpacity")]
    [DataRow("SolidColor", "SolidHex")]
    public void Bug318_OnlyExplicitSelectionUnlocksTheRequestedEditor(string option, string field)
    {
        var clear = Named(new RadioButton { GroupName = "CapsuleBackgroundMode", IsChecked = true }, "Transparent");
        var choice = Named(new RadioButton { GroupName = "CapsuleBackgroundMode" }, option);
        var modeRow = Row(Material + "Title", new StackPanel { Children = { clear, choice } });
        var swatch = new Button();
        FrameworkElement editor = field == "SolidHex" ? new TextBox { Text = "#1C2029" } : new Slider { Value = 5 };
        Named(editor, field);
        var valueRow = new Grid { Children = { new TextBlock { Text = Translations.Get(Material + field) }, editor } };
        var section = new Border
        {
            Child = new StackPanel { Children = { swatch, valueRow } },
            Visibility = Visibility.Collapsed
        };
        var group = Group(modeRow, section);
        Assert.AreSame(clear, Locate(group, Material + "Title").Focus);
        var direct = Locate(group, Material + option);
        Assert.AreSame(choice, direct.Focus);
        Assert.IsFalse(direct.FollowAfterActivation);
        var locked = Locate(group, Material + field);
        Assert.IsTrue(locked.FollowAfterActivation);
        Assert.AreSame(choice, locked.Focus);
        StringAssert.Contains(locked.Notice, Translations.Get(Material + option));
        StringAssert.Contains(locked.Notice, Translations.Get(Material + field));
        Assert.IsTrue(clear.IsChecked == true && choice.IsChecked == false);
        Assert.AreEqual(Visibility.Collapsed, section.Visibility);

        choice.IsChecked = true;
        section.Visibility = Visibility.Visible;
        var active = Locate(group, Material + field);
        Assert.IsFalse(active.FollowAfterActivation);
        Assert.AreSame(section, active.Anchor);
        Assert.AreSame(editor, active.Focus);
        Assert.IsNull(active.Notice);
        Assert.AreSame(choice, Locate(group, Material + "Title").Focus);
        Assert.AreSame(clear, Locate(group, Material + "Transparent").Focus);
        Assert.IsTrue(clear.IsChecked == false && choice.IsChecked == true);
        if (editor is Slider slider) Assert.AreEqual(5d, slider.Value);
        else Assert.AreEqual("#1C2029", ((TextBox)editor).Text);
    }

    [STATestMethod]
    [DataRow("DisplayModes.Hover.Row.Enable.Title", "DisplayModes.Hover.Row.Progress.Title")]
    [DataRow("DisplayModes.Rest.Row.Progress.Title", "DisplayModes.Row.CapsuleProgressSeek.Title")]
    [DataRow("DisplayModes.Full.Row.Enable.Title", "DisplayModes.Rest.Row.Entry.Title")]
    [DataRow("Media.Spectrum.Visible.Title", "Media.Spectrum.Sensitivity.Title")]
    public void Bug354_OnlyAnExplicitlyEnabledCapsulePrerequisiteContinuesToTheRequestedControl(
        string prerequisite, string target)
    {
        var gate = new ToggleButton { IsChecked = false };
        var editor = new ToggleButton { IsChecked = false };
        var child = Row(target, editor, enabled: false);
        var group = Group(Row(prerequisite, gate), child);

        var locked = Locate(group, target);
        Assert.AreSame(gate, locked.Focus);
        Assert.IsTrue(locked.FollowAfterActivation);
        StringAssert.Contains(locked.Notice, Translations.Get(prerequisite));
        Assert.IsFalse(gate.IsChecked);
        Assert.IsFalse(editor.IsChecked);

        gate.IsChecked = true;
        Assert.IsFalse(Locate(group, target).FollowAfterActivation);
        child.IsEnabled = true;
        var ready = Locate(group, target);
        Assert.AreSame(editor, ready.Focus);
        Assert.IsFalse(ready.FollowAfterActivation);
        Assert.IsNull(ready.Notice);
        Assert.IsFalse(editor.IsChecked);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug355_VerticalArtworkSearchPointsToOrientationAndPreservesHorizontalPreference(bool hidden)
    {
        const string artwork = "DisplayModes.Rest.Row.HideArtwork.Title";
        const string orientation = "DisplayModes.Placement.Row.Orientation.Title";
        var toggle = new ToggleButton { IsEnabled = false, IsChecked = hidden };
        var group = Group(Row(artwork, toggle));

        var locked = Locate(group, artwork);
        Assert.AreEqual(orientation, locked.AlternativeTarget);
        Assert.AreEqual(Translations.Format("Settings.Search.SelectFor",
            Translations.Get("DisplayModes.Placement.Orientation.Horizontal"), Translations.Get(artwork)), locked.Notice);
        Assert.IsNull(locked.Focus);
        Assert.IsTrue(locked.FollowAfterActivation);
        Assert.AreEqual(hidden, toggle.IsChecked);

        toggle.IsEnabled = true;
        var ready = Locate(group, artwork);
        Assert.AreSame(toggle, ready.Focus);
        Assert.IsNull(ready.AlternativeTarget);
        Assert.IsNull(ready.Notice);
        Assert.AreEqual(hidden, toggle.IsChecked);
    }

    private static T Named<T>(T control, string key) where T : FrameworkElement
    {
        AutomationProperties.SetName(control, Translations.Get(Material + key));
        return control;
    }

    private static SettingsRow Row(string key, FrameworkElement control, bool enabled = true) =>
        new() { Title = Translations.Get(key), Content = control, IsEnabled = enabled };

    private static SettingsGroup Group(params FrameworkElement[] items)
    {
        var panel = new StackPanel();
        foreach (var item in items) panel.Children.Add(item);
        var group = new SettingsGroup { Content = panel };
        group.Measure(new Size(440, 460));
        group.Arrange(new Rect(0, 0, 440, 460));
        return group;
    }

    private static SettingsSearchLocator.Destination Locate(SettingsGroup group, string key) =>
        SettingsSearchLocator.Locate(group, SettingsSearchIndex.FindTarget(key)!.Value);
}
