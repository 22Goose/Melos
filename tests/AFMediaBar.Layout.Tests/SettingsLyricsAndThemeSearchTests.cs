using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 歌词来源、逐字高亮依赖和应用主题的搜索落点。/ Covers lyric sources, highlight prerequisites and theme search destinations.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SettingsLyricsAndThemeSearchTests
{
    private const string Sources = "Common.Group.LyricsSources";
    private const string Theme = "Appearance.Row.Theme.Title";
    private const string Follow = "Settings.Appearance.SystemTheme";
    private const string Light = "Appearance.Theme.Light";
    private const string Dark = "Appearance.Theme.Dark";
    private const string Highlight = "Lyrics.Row.SyllableHighlight.Title";
    private const string Opacity = "Lyrics.Row.UnsungOpacity.Title";

    private static readonly LocalizationLanguage[] Languages =
        [LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English];

    [TestMethod]
    public void Bug304_ProviderNamesRemainDistinctFromAccountsAndTemporaryLinks()
    {
        foreach (var language in Languages)
        {
            var entries = SettingsSearchIndex.Build(language);
            foreach (var id in LyricsSourceCatalog.DefaultOrder)
            {
                var key = $"Lyrics.Source.{id}";
                var entry = entries.Single(e => e.TargetKey == key);
                Assert.AreEqual(Sources, entry.GroupKey);
                Assert.AreEqual(key, SettingsSearchPolicy.Search(entry.Title, entries).FirstOrDefault().TargetKey, entry.Title);
                foreach (var typedLanguage in Languages)
                {
                    var text = Translations.Get(key, typedLanguage);
                    var provider = SettingsSearchPolicy.Search(text, entries).Single(hit => hit.GroupKey == Sources);
                    Assert.AreEqual(key, provider.TargetKey, $"{language} / {text}");
                }
            }
            foreach (var query in new[] { "歌词源", "歌詞來源", "自动匹配", "來源優先順序", "lyric providers" })
            {
                var first = SettingsSearchPolicy.Search(query, entries).First();
                Assert.AreEqual(Sources, first.GroupKey, query);
                Assert.AreEqual(string.Empty, first.TargetKey, query);
            }
            foreach (var query in new[] { "QQ音乐歌词", "QQ音樂歌詞", "QQ Music lyrics" })
                Assert.AreEqual("Lyrics.Source.QQMusic", SettingsSearchPolicy.Search(query, entries).First().TargetKey);
            Assert.AreEqual("Media.QQMusicFavorite.QrLogin.Title", SettingsSearchPolicy.Search("QQ 音乐", entries).First().TargetKey);
            Assert.AreEqual("Media.NetEaseFavorite.QrLogin.Title", SettingsSearchPolicy.Search("网易云登录", entries).First().TargetKey);
            foreach (var query in new[] { "汽水分享", "臨時取詞", "酷我", "share" })
                Assert.AreEqual("Lyrics.SodaShare.Title", SettingsSearchPolicy.Search(query, entries).First().TargetKey, query);
        }
    }

    [STATestMethod]
    public void Bug304_ReorderedAndUncheckedSourcesAreFocusableWithoutTogglingOrResetting()
    {
        var link = new TextBox();
        AutomationProperties.SetName(link, Translations.Get("Lyrics.SodaShare.Title"));
        var heading = new TextBlock { Text = Translations.Get("Lyrics.Sources.Expander.Title") };
        var a = new ToggleButton { Tag = LyricsSourceCatalog.Lrclib };
        var b = new ToggleButton { Tag = LyricsSourceCatalog.QQMusic };
        var group = Group(new Button(), link, heading, new Button(), a, b);
        NameScope.SetNameScope(group, new NameScope());
        group.RegisterName("SourcePriorityHeading", heading);
        Assert.AreSame(a, Locate(group, Sources).Focus);
        Assert.AreSame(heading, Locate(group, Sources).Anchor);
        Assert.AreSame(link, Locate(group, "Lyrics.SodaShare.Title").Focus);
        Assert.AreSame(b, Locate(group, "Lyrics.Source.QQMusic").Focus);
        var panel = (StackPanel)group.Content;
        panel.Children.Remove(a);
        panel.Children.Add(a);
        Assert.AreSame(b, Locate(group, Sources).Focus);
        Assert.AreSame(a, Locate(group, "Lyrics.Source.LRCLIB").Focus);
        Assert.IsFalse(a.IsChecked == true || b.IsChecked == true);

        a.IsEnabled = false;
        var unavailable = Locate(group, "Lyrics.Source.LRCLIB");
        Assert.AreSame(heading, unavailable.Anchor);
        Assert.IsNull(unavailable.Focus);
        Assert.AreEqual(Translations.Get("Search.Lyrics.SourceUnavailable"), unavailable.Notice);
        b.Visibility = Visibility.Collapsed;
        Assert.AreSame(heading, Locate(group, Sources).Anchor);
        Assert.IsNull(Locate(group, Sources).Focus);
    }

    [TestMethod]
    public void Bug305_ExplicitThemeNamesFindTheRequestedChoiceAndLeaveOtherSurfacesAlone()
    {
        foreach (var language in Languages)
        {
            var index = SettingsSearchIndex.Build(language);
            foreach (var (query, target) in new[]
            {
                ("固定浅色", Light), ("淺色模式", Light), ("light mode", Light), ("light theme", Light),
                ("固定深色", Dark), ("深色模式", Dark), ("dark mode", Dark), ("dark theme", Dark),
                ("跟随系统", Follow), ("跟隨系統", Follow), ("follow the system", Follow), ("system theme", Follow),
                ("浅色文字", "Appearance.Row.TextColor.Title"), ("胶囊材质", "DisplayModes.CapsuleBackground.Title")
            })
                Assert.AreEqual(target, SettingsSearchPolicy.Search(query, index).First().TargetKey, $"{language} / {query}");
        }
    }

    [STATestMethod]
    public void Bug305_ThemeNavigationDoesNotSelectAThemeUntilActivated()
    {
        RadioButton Option(string name)
        {
            var radio = new RadioButton { GroupName = "SettingsTheme" };
            AutomationProperties.SetName(radio, Translations.Get(name));
            return radio;
        }
        var automatic = Option(Follow);
        var light = Option(Light);
        var dark = Option(Dark);
        var group = Group(automatic, light, dark);
        automatic.IsChecked = true;
        Assert.AreSame(dark, Locate(group, Dark).Focus);
        Assert.AreSame(light, Locate(group, Light).Focus);
        Assert.AreSame(automatic, Locate(group, Theme).Focus);
        Assert.IsTrue(automatic.IsChecked == true && dark.IsChecked == false && light.IsChecked == false);
        dark.IsChecked = true;
        Assert.AreSame(automatic, Locate(group, Follow).Focus);
        Assert.AreSame(dark, Locate(group, Theme).Focus);
        Assert.IsTrue(dark.IsChecked == true);
    }

    [STATestMethod]
    public void Bug306_UnsungOpacityOffersHighlightingInItsOwnGroupWithoutEnablingIt()
    {
        var slider = new Slider { IsEnabled = false };
        var row = new SettingsRow { Title = Translations.Get(Opacity), Content = slider };
        var group = Group(row);
        var unavailable = Locate(group, Opacity);
        Assert.AreEqual(Highlight, unavailable.AlternativeTarget);
        Assert.AreEqual(Translations.Format("Settings.Search.Requires", Translations.Get(Opacity), Translations.Get(Highlight)), unavailable.Notice);
        Assert.IsFalse(slider.IsEnabled);
        var highlight = new ToggleButton();
        var display = Group(new SettingsRow { Title = Translations.Get(Highlight), Content = highlight });
        Assert.AreSame(highlight, Locate(display, Highlight).Focus);
        Assert.IsFalse(highlight.IsChecked == true);
        slider.IsEnabled = true;
        var available = Locate(group, Opacity);
        Assert.AreSame(slider, available.Focus);
        Assert.IsNull(available.AlternativeTarget);
        Assert.IsNull(available.Notice);
        foreach (var language in Languages)
        {
            var index = SettingsSearchIndex.Build(language);
            StringAssert.Contains(Translations.Get("Lyrics.Row.UnsungOpacity.Badge", language), Translations.Get(Highlight, language));
            foreach (var query in new[] { "逐字擦亮", "word highlighting", "syllable reveal" })
                Assert.AreEqual(Highlight, SettingsSearchPolicy.Search(query, index).First().TargetKey);
        }
    }

    private static SettingsSearchLocator.Destination Locate(SettingsGroup group, string key) =>
        SettingsSearchLocator.Locate(group, SettingsSearchIndex.FindTarget(key)!.Value);

    private static SettingsGroup Group(params FrameworkElement[] controls)
    {
        var panel = new StackPanel();
        foreach (var control in controls)
            panel.Children.Add(control);
        var group = new SettingsGroup { Content = panel };
        group.Measure(new Size(440, 460));
        group.Arrange(new Rect(0, 0, 440, 460));
        return group;
    }
}
