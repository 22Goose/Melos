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
    public void Bug274_PersonalDefaultsShowTheLastSuccessfulSnapshotWriteIndependentOfQueuedSettings()
    {
        using var culture = new UiCultureCheckpoint();
        using var localization = new LocalizationService();
        var snapshot = SeedPreferences("user-defaults.json", """{"lyricsEnabled":false}""");
        File.SetLastWriteTimeUtc(snapshot, new DateTime(2020, 5, 1, 18, 30, 0, DateTimeKind.Utc));
        var old = new DateTimeOffset(File.GetLastWriteTimeUtc(snapshot));
        using (var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1)))
        {
            store.Initialize();
            SettingsManager.SetUserDefaults(store.LoadUserDefaults());
            var vm = new ApplicationViewModel(store, null!, localization);
            string Expected(DateTimeOffset stamp) =>
                Translations.Format("About.Row.SaveDefaults.SavedAt", stamp.ToLocalTime());
            Assert.AreEqual(old, store.UserDefaultsWrittenUtc);
            Assert.AreEqual(Expected(old), vm.UserDefaultsStatusText);
            SettingsManager.SetLyricsEnabled(false);
            store.Flush();
            var onDisk = File.ReadAllBytes(store.SettingsPath);
            SettingsManager.SetLyricsEnabled(true);
            Assert.IsFalse(store.CanExitForUpdate);
            using (File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                vm.SaveUserDefaults();
                Assert.AreEqual(Translations.Get("About.Status.SaveDefaultsFailed"), vm.DefaultsStatusText);
                Assert.AreEqual(Expected(old), vm.UserDefaultsStatusText);
                Assert.IsFalse(SettingsManager.UserDefaults!.LyricsEnabled);
            }

            vm.SaveUserDefaults();
            var current = new DateTimeOffset(File.GetLastWriteTimeUtc(snapshot));
            Assert.AreNotEqual(old, current);
            Assert.AreEqual(current, store.UserDefaultsWrittenUtc);
            Assert.AreEqual(string.Empty, vm.DefaultsStatusText);
            Assert.IsTrue(SettingsManager.UserDefaults!.LyricsEnabled);
            Assert.IsFalse(store.CanExitForUpdate);
            CollectionAssert.AreEqual(onDisk, File.ReadAllBytes(store.SettingsPath));
            foreach (var language in new[] { InterfaceLanguage.English, InterfaceLanguage.TraditionalChinese, InterfaceLanguage.SimplifiedChinese })
            {
                localization.Apply(language);
                Assert.AreEqual(Expected(current), vm.UserDefaultsStatusText);
            }

            SettingsManager.SetLyricsEnabled(false);
            store.Flush();
            Assert.IsTrue(store.CanExitForUpdate);
            Assert.AreEqual(current, store.UserDefaultsWrittenUtc);
            Assert.AreEqual(Expected(current), vm.UserDefaultsStatusText);
        }

        using var reopened = new SettingsPersistenceService(_directory);
        reopened.Initialize();
        SettingsManager.SetUserDefaults(reopened.LoadUserDefaults());
        Assert.IsTrue(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        Assert.AreEqual(new DateTimeOffset(File.GetLastWriteTimeUtc(snapshot)), reopened.UserDefaultsWrittenUtc);
        var restored = new ApplicationViewModel(reopened, null!, localization);
        restored.ClearUserDefaults();
        Assert.IsNull(reopened.UserDefaultsWrittenUtc);
        Assert.IsFalse(File.Exists(snapshot));
        Assert.AreEqual(Translations.Get("About.Row.SaveDefaults.NotSaved"), restored.UserDefaultsStatusText);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
    }
}
