using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class PlaybackInteractionTests
{
    [STATestMethod]
    public void NativeFocusPrecedesWindowShortcutsOnBothCards_Bug106()
    {
        var buttonCaption = new TextBlock();
        var button = new Button { Content = buttonCaption };
        var slider = new Slider();
        var list = new ComboBox();
        foreach (var desktop in new[] { false, true })
        {
            foreach (var key in new[] { Key.Left, Key.Right, Key.Space })
            {
                Assert.AreEqual(PanelKeyboardAction.None,
                    PlaybackKeyboardRouting.Resolve(slider, key, ModifierKeys.None, false, desktop));
                Assert.AreEqual(PanelKeyboardAction.None,
                    PlaybackKeyboardRouting.Resolve(slider, key, ModifierKeys.Control, false, desktop));
                Assert.AreEqual(PanelKeyboardAction.None,
                    PlaybackKeyboardRouting.Resolve(list, key, ModifierKeys.None, false, desktop));
            }
            Assert.AreEqual(PanelKeyboardAction.None,
                PlaybackKeyboardRouting.Resolve(button, Key.Space, ModifierKeys.None, false, desktop));
            Assert.AreEqual(PanelKeyboardAction.None,
                PlaybackKeyboardRouting.Resolve(buttonCaption, Key.Space, ModifierKeys.None, false, desktop));
            Assert.AreEqual(PanelKeyboardAction.None,
                PlaybackKeyboardRouting.Resolve(null, Key.Space, ModifierKeys.None, true, desktop));
            Assert.AreEqual(PanelKeyboardAction.TogglePlayback,
                PlaybackKeyboardRouting.Resolve(null, Key.Space, ModifierKeys.None, false, desktop));
        }
        Assert.AreEqual(PanelKeyboardAction.NextTrack,
            PlaybackKeyboardRouting.Resolve(null, Key.Right, ModifierKeys.None, false, desktop: true));
        Assert.AreEqual(PanelKeyboardAction.None,
            PlaybackKeyboardRouting.Resolve(null, Key.Right, ModifierKeys.None, true, desktop: true));
        Assert.AreEqual(PanelKeyboardAction.SeekForward,
            PlaybackKeyboardRouting.Resolve(null, Key.Right, ModifierKeys.None, false));
        Assert.AreEqual(25d, PlaybackKeyboardRouting.SliderTarget(Key.Right, 20, 240));
        Assert.AreEqual(0d, PlaybackKeyboardRouting.SliderTarget(Key.Left, 1, 240));
        Assert.AreEqual(240d, PlaybackKeyboardRouting.SliderTarget(Key.End, 1, 240));
        Assert.IsNull(PlaybackKeyboardRouting.SliderTarget(Key.Space, 20, 240));
    }

    [STATestMethod]
    public void HeartDescriptionAndSetupUseActualPlatformAndState_Bug106()
    {
        const string netEase = "cloudmusic.exe";
        const string qq = "Tencent.QQMusic";
        var expired = new QQMusicFavoriteState(QQMusicFavoritePhase.LoginExpired);
        var button = new Button { IsEnabled = false };
        var text = PlaybackFavoritePresentation.Tooltip(expired, netEase);
        Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.NetEaseLoginExpired"), text);
        PlaybackFavoritePresentation.ApplyDescription(button, text);
        Assert.AreEqual(text, AutomationProperties.GetName(button));
        Assert.AreEqual(text, button.ToolTip);
        Assert.IsTrue(ToolTipService.GetShowOnDisabled(button));
        Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.LoginExpired"),
            PlaybackFavoritePresentation.Tooltip(expired, qq));
        Assert.IsTrue(PlaybackFavoritePresentation.OpensSetup(QQMusicFavoritePhase.LoginExpired, netEase));
        Assert.IsTrue(PlaybackFavoritePresentation.OpensSetup(QQMusicFavoritePhase.ClientUnavailable, netEase));
        Assert.IsFalse(PlaybackFavoritePresentation.OpensSetup(QQMusicFavoritePhase.ClientUnavailable, qq));
        Assert.IsFalse(PlaybackFavoritePresentation.OpensSetup(QQMusicFavoritePhase.Error, netEase));

        var ready = new QQMusicFavoriteState(QQMusicFavoritePhase.Ready, Liked: true);
        Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.Unlike"),
            PlaybackFavoritePresentation.Tooltip(ready, qq));
        Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.QQSyncing"),
            PlaybackFavoritePresentation.Tooltip(ready with { PendingLiked = false }, qq));
        Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.Error"),
            PlaybackFavoritePresentation.Tooltip(new(QQMusicFavoritePhase.Error), netEase));
        Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.NetEaseNoMatch"),
            PlaybackFavoritePresentation.Tooltip(new(QQMusicFavoritePhase.NoMatch), netEase));
    }
}
