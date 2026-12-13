using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Components;
using AFMediaBar.Classes.Services.Layout;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>恢复提示挤占高度时的预览可达性。 / Preview accessibility when the recovery notice reduces the viewport.</summary>
[TestClass]
public sealed class SettingsPreviewStateTests
{
    [DataTestMethod]
    [DataRow(31.1, false)]
    [DataRow(69.4, false)]
    [DataRow(77.4, false)]
    [DataRow(103.9, false)]
    [DataRow(104.0, true)]
    [DataRow(138.0, true)]
    [DataRow(146.0, true)]
    public void Bug249_LayoutUsesTheSpaceLeftWithPreviewInPlace(double available, bool visible)
    {
        var state = new SettingsPreviewState().Fit(available, false);
        Assert.AreEqual(visible, state.Visible);
        Assert.AreEqual(state, state.Fit(available, false));
        Assert.IsFalse(state.Collapsed);
    }

    [TestMethod]
    public void Bug249_FoldingAndInspectingInAShortWindowPreserveThePreferredState()
    {
        var regular = new SettingsPreviewState();
        var shortWindow = regular.Fit(69.4, false);
        var inspecting = shortWindow.Toggle();
        Assert.IsTrue(inspecting.Visible);
        Assert.AreEqual(inspecting, inspecting.Fit(69.4, false));
        Assert.AreEqual(shortWindow, inspecting.ReturnToSettings());
        Assert.AreEqual(regular, inspecting.Fit(138, false));
        Assert.AreEqual(regular, shortWindow.Fit(138, false));
    }

    [TestMethod]
    public void Bug249_ExplicitCollapseSurvivesSpaceChangesAndTemporaryPreviewDismissal()
    {
        var collapsed = new SettingsPreviewState().Toggle();
        var shortWindow = collapsed.Fit(31.1, false);
        Assert.IsFalse(shortWindow.Visible);
        Assert.AreEqual(collapsed, shortWindow.Fit(146, false));
        Assert.AreEqual(shortWindow, shortWindow.Toggle().Toggle());
        Assert.IsTrue(shortWindow.Toggle().ReturnToSettings().Fit(146, false).Visible);
    }

    [TestMethod]
    public void Bug249_TheSameWindowCanFitOnePreviewButNotAnother()
    {
        var state = new SettingsPreviewState();
        for (int i = 0; i < 3; i++)
        {
            state = state.Fit(95.7, false);
            Assert.IsFalse(state.Visible);
            state = state.Fit(106.4, false);
            Assert.IsTrue(state.Visible);
        }
    }

    [TestMethod]
    public void Bug249_ResizeKeepsAFocusedPreviewUntilTheUserReturnsToTheControls()
    {
        var active = new SettingsPreviewState().Fit(69.4, true);
        Assert.IsTrue(active.Visible);
        Assert.IsTrue(active.Temporary);
        Assert.AreEqual(active, active.Fit(31.1, true));
        var settings = active.ReturnToSettings();
        Assert.IsFalse(settings.Visible);
        Assert.AreEqual(settings, settings.ReturnToSettings());
        Assert.IsTrue(settings.Fit(138, false).Visible);
    }

    [STATestMethod]
    public void Bug279_PreviewControlsWrapBeforeTheHintIsSqueezedAndReturnToOneLine()
    {
        var modes = new Border { Width = 270, Height = 54 };
        var shades = new Border { Width = 130, Height = 34 };
        var message = new Border { Width = 200, Height = 36 };
        var preview = new Border { Height = 70 };
        var bar = new SettingsPreviewToolbar { Children = { preview, modes, shades, message } };
        void Verify(double width, double controls)
        {
            double height = preview.Height + 6 + controls;
            bar.Measure(new Size(width, double.PositiveInfinity));
            Assert.AreEqual(height, bar.DesiredSize.Height, 0.1, $"Toolbar width {width}");
            bar.Arrange(new Rect(0, 0, width, height));
            var bounds = new Rect(0, 0, width, height);
            var placed = new List<Rect>();
            foreach (var item in new[] { preview, modes, shades, message })
            {
                if (item.Visibility == Visibility.Collapsed) continue;
                var box = new Rect(item.TranslatePoint(new Point(), bar), item.RenderSize);
                Assert.IsTrue(bounds.Contains(box), $"{box} outside {bounds}");
                Assert.IsTrue(placed.All(a => !box.IntersectsWith(a)), $"{box} overlaps");
                placed.Add(box);
            }
        }

        Verify(650, 54);
        Verify(502, 94);
        Verify(390, 94);
        Verify(320, 132);
        shades.Visibility = Visibility.Collapsed;
        Verify(502, 54);
        shades.Visibility = Visibility.Visible;
        Verify(650, 54);
    }

    [STATestMethod]
    [DataRow(622, 200, true)]
    [DataRow(611, 200, false)]
    [DataRow(760, 290, true)]
    [DataRow(520, 270, false)]
    public void Bug323_SampleControlsStayPutAcrossStatesAndWrapForLongFixedWidths(int width, int modeWidth, bool split)
    {
        var stage = new Border { Height = 90, Child = new Border { Width = 296 } };
        var modes = new Border { Width = modeWidth, Height = 37 };
        var shades = new Border { Width = 178, Height = 30 };
        var caption = new Border { Width = 145, Height = 19 };
        var panel = new SettingsPreviewToolbar { Children = { stage, modes, shades, caption } };
        Rect Box(FrameworkElement item) => new(item.TranslatePoint(new Point(), panel), item.RenderSize);
        void Layout(bool twoColumns)
        {
            panel.Measure(new Size(width, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
            var bounds = new Rect(panel.RenderSize);
            var placed = new List<Rect>();
            foreach (var item in new[] { stage, modes, shades, caption })
            {
                var box = Box(item);
                Assert.IsTrue(bounds.Contains(box), $"{box} outside {bounds}");
                Assert.IsFalse(placed.Any(previous => previous.IntersectsWith(box)));
                placed.Add(box);
            }
            Assert.AreEqual(twoColumns, Box(stage).Right < Box(modes).Left);
            if (!twoColumns) return;
            Assert.AreEqual(Box(stage).Left + Box(stage).Width / 2, Box(caption).Left + Box(caption).Width / 2, .01);
            Assert.AreEqual(Box(modes).Left + Box(modes).Width / 2, Box(shades).Left + Box(shades).Width / 2, .01);
        }

        Layout(split);
        var from = Box(modes);
        var originalHeight = panel.ActualHeight;
        stage.Child = new Border { Width = 54 };
        Layout(split);
        Assert.AreEqual(from, Box(modes));
        Assert.AreEqual(originalHeight, panel.ActualHeight);
        panel.ReserveStage(558);
        Layout(false);
        panel.ReserveStage(0);
        Layout(split);
        Assert.AreEqual(from, Box(modes));
    }

    [STATestMethod]
    [DataRow(520)]
    [DataRow(680)]
    public void Bug344_HoverSetupDoesNotPushMaterialChoicesDown(int width)
    {
        var stage = new Border { Height = 90 };
        var modes = new Border { Width = 202, Height = 36 };
        var shades = new Border { Width = 145, Height = 30 };
        var hint = new Border { Width = 128 };
        var panel = new SettingsPreviewToolbar { Children = { stage, modes, shades, hint } };
        double Height(double content)
        {
            hint.Height = content;
            panel.InvalidateMeasure();
            panel.Measure(new Size(width, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
            var bottom = hint.TranslatePoint(new Point(0, content), panel).Y;
            Assert.IsTrue(bottom <= panel.RenderSize.Height);
            return panel.DesiredSize.Height;
        }

        var initial = Height(19);
        Assert.AreEqual(initial, Height(28), 0.01);
        Assert.IsTrue(Height(53) > initial, "Keep room for wrapped warnings.");
        Assert.AreEqual(initial, Height(19), 0.01);
    }

    [STATestMethod]
    public void Bug279_CompactEditorNameRestoresFullTextOnResizeAndLanguageChange()
    {
        var full = new TextBlock { Text = "Expanded player", FontSize = 26 };
        var brief = new TextBlock { Text = "Player", FontSize = 26 };
        var choice = new SettingsChoiceLabel { Children = { full, brief } };
        void Layout(double width, bool compact)
        {
            choice.Measure(new Size(width, 100));
            choice.Arrange(new Rect(0, 0, width, choice.DesiredSize.Height));
            Assert.AreEqual(compact ? Visibility.Hidden : Visibility.Visible, full.Visibility);
            Assert.AreEqual(compact ? Visibility.Visible : Visibility.Hidden, brief.Visibility);
            Assert.IsTrue((compact ? brief : full).RenderSize.Width <= width);
        }
        Layout(300, false);
        Layout(116, true);
        full.Text = "卡片";
        choice.UpdateLayout();
        Layout(116, false);
        full.Text = "Expanded player";
        choice.UpdateLayout();
        Layout(116, true);
        Layout(300, false);
    }
}
