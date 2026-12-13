using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using AFMediaBar.ViewModels.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug287_RecoveryAndAnUnreadablePersonalSnapshotStayIndependentlyActionable(bool backup)
    {
        using var localization = new LocalizationService();
        var main = SeedPreferences("settings.json", "null");
        if (backup) SeedPreferences("settings.json.bak", """{"lyricsEnabled":false}""");
        SeedPreferences("user-defaults.json", "null");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize(() => false);
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());

        var window = new SettingsWindowViewModel();
        var page = new ApplicationViewModel(store, null!, localization);
        var expected = backup ? "Settings.Recovery.Backup" : "Settings.Recovery.Defaults";
        string? Notice() => window.RecoveryNoticeKey(store.RecoverySource, store.IsStartupReadPending);
        Assert.AreEqual(expected, Notice());
        Assert.IsTrue(page.CanClearUserDefaults);
        Assert.IsFalse(store.CanRestoreDefaults);
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            SettingsManager.Current.TaskbarBarManualPadding = 175;
            store.Flush();
            Assert.IsTrue(store.SaveFailed);
            Assert.AreEqual(expected, Notice());
            Assert.AreEqual(Translations.Get("About.Row.OpenFolder.Pending"), page.SettingsFolderDescription);
        }
        store.Flush();
        Assert.AreEqual(Translations.Get("About.Row.OpenFolder.DefaultsUnavailable"), page.SettingsFolderDescription);
        Assert.AreEqual(expected, Notice());
        if (backup)
        {
            window.DismissRecovery();
            Assert.IsNull(Notice());
            Assert.IsTrue(store.IsUserDefaultsDamaged);
            Assert.IsTrue(page.CanClearUserDefaults);
        }
        SeedPreferences("user-defaults.json", """{"lyricsEnabled":true}""");
        store.RetryUserDefaultsRead();
        Assert.IsTrue(store.CanRestoreDefaults);
        Assert.AreEqual(backup ? null : expected, Notice());
        Assert.AreEqual(!backup, SettingsManager.Current.LyricsEnabled);
    }

    [STATestMethod]
    public void Bug288_BackupSearchFocusesTheFolderButtonWithTheExplanationInView()
    {
        const string key = "About.Row.OpenFolder.Button";
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            var index = SettingsSearchIndex.Build(language);
            foreach (var query in new[] { "备份", "设置备份", "备份设置", "備份", "備份設定", "backup",
                         "back up settings", "settings.json", "settings.json.bak", "user-defaults.json" })
                Assert.AreEqual(key, SettingsSearchPolicy.Search(query, index).First().TargetKey, query);
            foreach (var query in new[] { "导入设置", "匯入設定", "import settings" })
                Assert.IsFalse(SettingsSearchPolicy.Search(query, index).Any(hit => hit.TargetKey == key), query);
        }

        var button = new Button { Content = Translations.Get(key) };
        button.Click += (_, _) => Assert.Fail("Searching must not launch Explorer.");
        var row = new SettingsRow { Title = Translations.Get("About.Row.OpenFolder.Title"), Content = button };
        row.Template = new ControlTemplate(typeof(SettingsRow))
        {
            VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
        };
        row.Measure(new Size(414, 138));
        row.Arrange(new Rect(0, 0, 414, 138));
        var group = new SettingsGroup { Content = row };
        var result = SettingsSearchLocator.Locate(group, SettingsSearchIndex.FindTarget(key)!.Value);
        Assert.AreSame(row, result.Anchor);
        Assert.AreSame(button, result.Focus);
    }

    [TestMethod]
    public async Task Bug288_BackupGuidanceTracksUnwrittenEditsAndSuccessfulRetry()
    {
        using var culture = new UiCultureCheckpoint();
        using var localization = new LocalizationService();
        var main = SeedPreferences("settings.json", """{"lyricsEnabled":false}""");
        using var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1));
        var page = new ApplicationViewModel(store, null!, localization);
        store.Initialize(() => false);
        var before = File.ReadAllBytes(main);
        SettingsManager.SetLyricsEnabled(true);
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await store.FlushAsync();
            Assert.IsTrue(store.SaveFailed);
            foreach (var language in new[] { InterfaceLanguage.SimplifiedChinese, InterfaceLanguage.TraditionalChinese, InterfaceLanguage.English })
            {
                localization.Apply(language);
                Assert.AreEqual(Translations.Get("About.Row.OpenFolder.Pending"), page.SettingsFolderDescription);
            }
            CollectionAssert.AreEqual(before, File.ReadAllBytes(main));
        }
        await store.FlushAsync();
        Assert.IsFalse(store.SaveFailed);
        Assert.AreEqual(Translations.Get("About.Row.OpenFolder.Description"), page.SettingsFolderDescription);
        StringAssert.Contains(page.SettingsFolderDescription, "user-defaults.json");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(main + ".bak"));
        Assert.IsFalse(File.ReadAllBytes(main).SequenceEqual(before));
    }
}
