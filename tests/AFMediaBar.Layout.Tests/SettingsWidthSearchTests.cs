using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AFMediaBar.Classes.Services;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>固定宽度的模式与数值共享标题，但需要不同的焦点。 / Width mode and value share a title but need different focus targets.</summary>
[TestClass, DoNotParallelize]
public sealed class SettingsWidthSearchTests
{
    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Bug307_FixedWidthGoesToTheRequestedModeOrItsAvailableControl(bool isFixed, bool constrained)
    {
        const string key = "DisplayModes.Width.Row.Fixed.Title";
        var automatic = new RadioButton { GroupName = "TaskbarWidth", IsChecked = !isFixed };
        var fixedMode = new RadioButton { GroupName = "TaskbarWidth", IsChecked = isFixed };
        AutomationProperties.SetName(automatic, Translations.Get("Settings.Capsule.AutoWidth"));
        AutomationProperties.SetName(fixedMode, Translations.Get("Settings.Capsule.FixedWidth"));
        var modeRow = new SettingsRow
        {
            Title = Translations.Get("Common.Group.MediaBarWidth"),
            Content = new StackPanel { Children = { automatic, fixedMode } }
        };
        var slider = new Slider { Visibility = constrained ? Visibility.Collapsed : Visibility.Visible };
        var placement = new Button { Visibility = constrained ? Visibility.Visible : Visibility.Collapsed };
        var valueRow = new SettingsRow
        {
            Title = Translations.Get(key),
            Content = new StackPanel { Children = { slider, placement } },
            Visibility = isFixed ? Visibility.Visible : Visibility.Collapsed
        };
        var group = new SettingsGroup { Content = new StackPanel { Children = { modeRow, valueRow } } };
        group.Measure(new Size(440, 460));
        group.Arrange(new Rect(0, 0, 440, 460));
        var result = SettingsSearchLocator.Locate(group, SettingsSearchIndex.FindTarget(key)!.Value);
        Assert.AreSame(isFixed ? valueRow : modeRow, result.Anchor);
        FrameworkElement expected = !isFixed ? fixedMode : constrained ? placement : slider;
        Assert.AreSame(expected, result.Focus);
        Assert.AreEqual(!isFixed, result.FollowAfterActivation);
        Assert.AreEqual(isFixed ? null : Translations.Get("Settings.Search.SelectFixedWidth"), result.Notice);
        Assert.AreEqual(isFixed, fixedMode.IsChecked);
        Assert.AreEqual(!isFixed, automatic.IsChecked);
    }
}
