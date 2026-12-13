using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Wpf.Ui.Markup;

namespace AFMediaBar.Layout.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PopupScrollBarHitTests
{
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug407_PageButtonFillsItsSideOfThePopupTrackWithApplicationStyles(bool up)
    {
        _ = Application.ResourceAssembly;
        var resources = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AFMediaBar;component/Resources/SettingsAppearanceResources.xaml")
        };
        var bar = new ScrollBar
        {
            Style = (Style)resources["AfPopupScrollBarStyle"],
            Orientation = Orientation.Vertical,
            Maximum = 800,
            ViewportSize = 200,
            Value = 400
        };
        bar.Resources.MergedDictionaries.Add(new ControlsDictionary());
        bar.Measure(new Size(20, 206));
        bar.Arrange(new Rect(0, 0, 20, 206));

        var track = (Track)bar.Template.FindName("PART_Track", bar);
        var button = up ? track.DecreaseRepeatButton : track.IncreaseRepeatButton;
        Assert.AreSame(up ? ScrollBar.PageUpCommand : ScrollBar.PageDownCommand, button.Command);
        var slot = LayoutInformation.GetLayoutSlot(button);
        Assert.IsTrue(slot.Width > 0 && slot.Height > 0);
        Assert.AreEqual(slot.Width, button.ActualWidth, 0.01);
        Assert.AreEqual(slot.Height, button.ActualHeight, 0.01);
        var point = new Point(slot.Left + slot.Width / 2, slot.Top + slot.Height / 2);
        Assert.IsTrue(button.IsHitTestVisible);
        var hit = VisualTreeHelper.HitTest(track, point)?.VisualHit as Visual;
        Assert.IsTrue(hit == button || hit?.IsDescendantOf(button) == true);
    }
}
