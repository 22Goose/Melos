using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class TaskbarSpaceHintTests
{
    [TestMethod]
    public void Bug316_OnlyAHiddenCapsuleNeedsTheSpaceHint()
    {
        var idle = new MediaBarSizeRequest(LayoutOrientation.Horizontal, 49, 36, "", false);
        var playing = idle with { Width = 285 };

        // Win10 weather leaves [743,751). With weather hidden [743,829) fits compact controls.
        Assert.IsTrue(Horizontal(8, idle, empty: true));
        Assert.IsTrue(Horizontal(8, playing, empty: true));
        Assert.IsFalse(Horizontal(86, playing, empty: false));
        Assert.IsTrue(Horizontal(0, playing, empty: false)); // zero slot preserves the last layout
        Assert.IsFalse(Horizontal(49, idle, empty: true)); // enough room, awaiting layout
        Assert.IsFalse(Horizontal(305, playing, empty: false));
    }

    [TestMethod]
    public void Bug316_EmptyIdleSettingsAndStaleRequestsSuppressTheHint()
    {
        var disabled = new MediaBarSizeRequest(LayoutOrientation.Horizontal, 0, 36, "", false);
        Assert.IsFalse(Horizontal(0, disabled, empty: true));
        Assert.IsFalse(Horizontal(8, disabled, empty: true));
        Assert.IsFalse(Horizontal(0, null, empty: false));
        Assert.IsFalse(Horizontal(0, disabled with { Orientation = LayoutOrientation.Vertical, Width = 40 }, empty: false));
    }

    [TestMethod]
    public void Bug316_VerticalIdleUsesCoverVisibilityDespiteASquareRequest()
    {
        var square = new MediaBarSizeRequest(LayoutOrientation.Vertical, 40, 40, "", false);
        Assert.IsTrue(TaskbarWindow.ShouldShowSpaceHint(LayoutOrientation.Vertical, 0, square, restLayerEmpty: false));
        Assert.IsFalse(TaskbarWindow.ShouldShowSpaceHint(LayoutOrientation.Vertical, 0, square, restLayerEmpty: true));
        Assert.IsFalse(TaskbarWindow.ShouldShowSpaceHint(LayoutOrientation.Vertical, 8, square, restLayerEmpty: true));
        Assert.IsFalse(TaskbarWindow.ShouldShowSpaceHint(LayoutOrientation.Vertical, 40, square, restLayerEmpty: false));
    }

    private static bool Horizontal(double available, MediaBarSizeRequest? request, bool empty) =>
        TaskbarWindow.ShouldShowSpaceHint(LayoutOrientation.Horizontal, available, request, empty);
}
