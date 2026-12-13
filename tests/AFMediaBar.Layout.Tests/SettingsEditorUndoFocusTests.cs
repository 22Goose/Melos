using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;
using AFMediaBar.Views.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证编辑页撤销的键盘范围和焦点保护。 / Checks the scope and focus rules of surface undo.</summary>
[TestClass]
public sealed class SettingsEditorUndoFocusTests
{
    [STATestMethod]
    public void Bug268_EditorClaimsOnlyCtrlZOutsideTextEntry()
    {
        var slider = new Slider();
        Assert.IsTrue(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.Control, slider));
        Assert.IsTrue(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.Control, new Button()));
        Assert.IsFalse(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.Control, new TextBox()));
        Assert.IsFalse(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.Control, new RichTextBox()));
        Assert.IsFalse(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.Control, new PasswordBox()));
        Assert.IsFalse(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.Control | ModifierKeys.Shift, slider));
        Assert.IsFalse(DisplayModesPage.IsEditorUndoKey(Key.Z, ModifierKeys.None, slider));
        Assert.IsFalse(DisplayModesPage.IsEditorUndoKey(Key.Right, ModifierKeys.Control, slider));
    }

    [STATestMethod]
    public void Bug268_DisappearingEditorCanRecoverFromItsContainerWithoutStealingAnotherControl()
    {
        var shell = new Grid();
        var presenter = new Grid();
        var root = new StackPanel();
        var slider = new Slider { Visibility = Visibility.Collapsed };
        var undo = new Button { IsEnabled = false };
        var search = new TextBox();
        var reset = new Button();
        shell.Children.Add(presenter);
        shell.Children.Add(search);
        presenter.Children.Add(root);
        presenter.Children.Add(undo);
        root.Children.Add(slider);
        root.Children.Add(reset);

        Assert.IsTrue(DisplayModesPage.LostUndoTarget(root, slider, presenter));
        Assert.IsTrue(DisplayModesPage.LostUndoTarget(root, slider, null));
        Assert.IsTrue(DisplayModesPage.LostUndoTarget(root, undo, undo));
        Assert.IsTrue(DisplayModesPage.LostUndoTarget(root, undo, shell));
        Assert.IsFalse(DisplayModesPage.LostUndoTarget(root, undo, search));
        Assert.IsFalse(DisplayModesPage.LostUndoTarget(root, slider, reset));
        Assert.IsFalse(DisplayModesPage.LostUndoTarget(root, slider, new Button()));
    }

    [TestMethod]
    public void Bug268_UndoAndItsFallbackControlsShareThePageKeyboardRoute()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Pages/DisplayModesPage.xaml"));
        var page = XDocument.Load(path);
        var editor = page.Descendants().Single(e => (string?)e.Attribute("PreviewKeyDown") == "OnEditorKeyDown");
        foreach (string control in new[] { "UndoEdit", "TogglePreview", "ResetEdit", "AutomaticWidthOption", "FixedWidthSlider" })
        {
            var item = editor.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == control));
            Assert.AreNotEqual("False", (string?)item.Attribute("Focusable"), control);
            if (control is "UndoEdit" or "TogglePreview" or "AutomaticWidthOption")
                Assert.IsNotNull(item.Attribute("AutomationProperties.Name"), control);
        }
    }

    [TestMethod]
    public void Bug358_OnlyTheAdjustingKeyOrDragCanFinishContinuousInput()
    {
        var gesture = new DisplayModesPage.SliderGesture();
        gesture.StartDrag();
        Assert.IsFalse(gesture.Press(Key.LeftShift));
        Assert.IsFalse(gesture.Release(Key.LeftShift));
        Assert.IsFalse(gesture.LoseFocus());
        Assert.IsTrue(gesture.FinishDrag());
        Assert.IsFalse(gesture.FinishDrag());

        Assert.IsTrue(gesture.Press(Key.Right));
        Assert.IsFalse(gesture.Press(Key.LeftCtrl));
        Assert.IsFalse(gesture.Release(Key.LeftCtrl));
        Assert.IsTrue(gesture.Press(Key.Left));
        Assert.IsFalse(gesture.Release(Key.Right));
        Assert.IsTrue(gesture.Release(Key.Left));
        Assert.IsFalse(gesture.Release(Key.Left));
    }

    [TestMethod]
    public void Bug358_OverlappingSliderInputEndsOnceAndResetsAcrossPageChanges()
    {
        var gesture = new DisplayModesPage.SliderGesture();
        gesture.StartDrag();
        Assert.IsTrue(gesture.Press(Key.PageDown));
        Assert.IsFalse(gesture.Release(Key.PageDown));
        Assert.IsTrue(gesture.FinishDrag());

        Assert.IsTrue(gesture.Press(Key.Home));
        gesture.StartDrag();
        Assert.IsFalse(gesture.FinishDrag());
        Assert.IsTrue(gesture.LoseFocus());
        Assert.IsFalse(gesture.Release(Key.Home));

        gesture.StartDrag();
        Assert.IsTrue(gesture.Press(Key.Up));
        gesture.Reset();
        Assert.IsFalse(gesture.FinishDrag());
        Assert.IsFalse(gesture.Release(Key.Up));
    }
}
