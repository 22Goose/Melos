using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("[]")]
    [DataRow("{}")]
    [DataRow("null")]
    [DataRow("{\"schemaVersion\":2,\"settings\":null}")]
    [DataRow("{\"schemaVersion\":2,\"settings\":[]}")]
    [DataRow("{\"schemaVersion\":2,\"settings\":{\"lyricsEnabled\":[]}}")]
    public void Bug281_BrokenDefaultsRequireConfirmationAndPreserveTheOriginal(string broken)
    {
        using var localization = new LocalizationService();
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        var path = Path.Combine(_directory, "user-defaults.json");
        File.WriteAllText(path, broken);
        var original = File.ReadAllBytes(path);
        SettingsManager.SetLyricsEnabled(false);
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        var page = new ApplicationViewModel(store, null!, localization);
        Assert.IsTrue(store.IsUserDefaultsDamaged);
        Assert.IsFalse(store.CanRestoreDefaults);
        Assert.IsTrue(page.CanClearUserDefaults);
        Assert.IsFalse(page.HasUserDefaults);
        Assert.IsFalse(page.CanSaveUserDefaults);
        Assert.AreEqual(Translations.Get("About.Defaults.Archive"), page.ClearDefaultsLabel);
        Assert.AreEqual(Translations.Get("About.Defaults.Damaged"), page.UserDefaultsSourceText);
        Assert.IsNotNull(store.SaveCurrentAsUserDefaults());
        Assert.IsNotNull(store.ClearUserDefaults());
        store.RetryUserDefaultsRead();
        page.ResetAll();
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        Assert.AreEqual(0, Directory.GetFiles(_directory, "user-defaults.json.*-*").Length);

        page.ArchiveDamagedDefaults();
        Assert.IsFalse(File.Exists(path));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Directory.GetFiles(_directory, "user-defaults.json.invalid-*").Single()));
        Assert.IsTrue(store.CanRestoreDefaults);
        Assert.IsFalse(page.CanClearUserDefaults);
        Assert.IsTrue(page.CanSaveUserDefaults);
        Assert.AreEqual(Translations.Get("About.Status.DefaultsArchived"), page.DefaultsStatusText);
        Assert.AreEqual(Translations.Get("About.Defaults.Factory"), page.UserDefaultsSourceText);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        Assert.IsNull(SettingsManager.UserDefaults);
        page.SaveUserDefaults();
        Assert.IsTrue(page.CanClearUserDefaults);
        Assert.IsTrue(page.CanSaveUserDefaults);
        Assert.IsFalse(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.AreEqual(string.Empty, page.DefaultsStatusText);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug281_ConfirmationDoesNotMoveARepairedOrMissingFile(bool repaired)
    {
        using var localization = new LocalizationService();
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        SettingsManager.SetLyricsEnabled(true);
        var path = SeedPreferences("user-defaults.json", "null");
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        Assert.IsTrue(store.IsUserDefaultsDamaged);
        var page = new ApplicationViewModel(store, null!, localization);
        if (repaired) SeedPreferences("user-defaults.json", """{"lyricsEnabled":false}""");
        else File.Delete(path);
        page.ArchiveDamagedDefaults();
        Assert.AreEqual(repaired, File.Exists(path));
        Assert.AreEqual(repaired, page.HasUserDefaults);
        Assert.AreEqual(repaired, page.CanClearUserDefaults);
        Assert.AreEqual(0, Directory.GetFiles(_directory, "user-defaults.json.*-*").Length);
        Assert.IsTrue(store.CanRestoreDefaults);
        Assert.IsTrue(SettingsManager.Current.LyricsEnabled);
        if (repaired) Assert.IsFalse(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.AreEqual(string.Empty, page.DefaultsStatusText);
    }

    [TestMethod]
    public void Bug281_AnExclusiveLockIsDifferentFromAReadableFileThatCannotBeMoved()
    {
        using var culture = new UiCultureCheckpoint();
        using var localization = new LocalizationService();
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        var path = SeedPreferences("user-defaults.json", "null");
        var page = new ApplicationViewModel(store, null!, localization);
        int updates = 0;
        store.SaveStatusChanged += (_, _) => updates++;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SettingsManager.SetUserDefaults(store.LoadUserDefaults());
            Assert.IsTrue(store.IsUserDefaultsReadPending);
            Assert.IsFalse(store.IsUserDefaultsDamaged);
            Assert.IsFalse(page.CanClearUserDefaults);
            Assert.IsTrue(page.CanSaveUserDefaults);
            Assert.AreEqual(Translations.Get("About.Defaults.Unavailable"), page.UserDefaultsSourceText);
        }
        store.RetryUserDefaultsRead();
        Assert.AreEqual(2, updates);
        Assert.IsTrue(page.CanClearUserDefaults);
        var original = File.ReadAllBytes(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            page.ArchiveDamagedDefaults();
            foreach (var language in new[] { InterfaceLanguage.TraditionalChinese, InterfaceLanguage.English, InterfaceLanguage.SimplifiedChinese })
            {
                localization.Apply(language);
                Assert.AreEqual(Translations.Get("About.Status.ArchiveFailed"), page.DefaultsStatusText);
                Assert.AreEqual(Translations.Get("About.Defaults.ArchiveHint"), page.ClearDefaultsDescription);
            }
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            Assert.IsTrue(store.IsUserDefaultsDamaged);
            Assert.IsFalse(store.CanRestoreDefaults);
            Assert.IsTrue(page.CanClearUserDefaults);
        }
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            page.ArchiveDamagedDefaults();
            Assert.IsFalse(store.IsUserDefaultsDamaged);
            Assert.IsTrue(store.IsUserDefaultsReadPending);
            Assert.IsFalse(page.CanClearUserDefaults);
        }
        store.RetryUserDefaultsRead();
        page.ArchiveDamagedDefaults();
        Assert.IsTrue(store.CanRestoreDefaults);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Directory.GetFiles(_directory, "user-defaults.json.invalid-*").Single()));
    }

    [TestMethod]
    public void Bug281_StartupReadAndOtherSchemaPoliciesArePreserved()
    {
        using var localization = new LocalizationService();
        var main = SeedPreferences("settings.json", """{"lyricsEnabled":false}""");
        var path = SeedPreferences("user-defaults.json", "null");
        using var store = new SettingsPersistenceService(_directory);
        var page = new ApplicationViewModel(store, null!, localization);
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Initialize();
            SettingsManager.SetUserDefaults(store.LoadUserDefaults());
            Assert.IsFalse(page.SettingsReady);
            Assert.IsFalse(page.CanSaveUserDefaults);
            Assert.IsFalse(page.CanClearUserDefaults);
            Assert.IsFalse(store.TryArchiveDamagedDefaults());
            Assert.IsTrue(File.Exists(path));
        }
        store.Flush();
        Assert.IsTrue(page.SettingsReady);
        Assert.IsTrue(page.CanClearUserDefaults);
        Assert.IsFalse(page.CanSaveUserDefaults);
        File.WriteAllText(path, """{"SchemaVersion":999,"settings":["new shape"]}""");
        store.RetryUserDefaultsRead();
        Assert.IsFalse(store.IsUserDefaultsDamaged);
        Assert.AreEqual(1, Directory.GetFiles(_directory, "user-defaults.json.unsupported-*").Length);
        Assert.AreEqual(0, Directory.GetFiles(_directory, "user-defaults.json.invalid-*").Length);
        Assert.IsTrue(page.CanSaveUserDefaults);
        Assert.IsFalse(page.CanClearUserDefaults);
    }
}
