using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    public void Bug392_ReopeningSeesAnAddedOrRemovedSnapshotWithoutApplyingIt()
    {
        SeedPreferences("settings.json", """{"lyricsEnabled":true,"launchAtStartup":false}""");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        using var language = new LocalizationService();
        var vm = new ApplicationViewModel(store, null!, language);

        var file = SeedPreferences("user-defaults.json", """{"lyricsEnabled":false,"launchAtStartup":true}""");
        var original = File.ReadAllBytes(file);
        store.RetryUserDefaultsRead();
        Assert.IsTrue(vm.WillReplaceDefaults && vm.CanClearUserDefaults);
        Assert.IsTrue(SettingsManager.Current.LyricsEnabled);
        Assert.IsFalse(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.AreEqual(Translations.Get("About.Defaults.Personal"), vm.UserDefaultsSourceText);

        // A second visit must not invalidate a reset confirmation made for the same snapshot.
        var snapshot = SettingsManager.UserDefaults;
        store.RetryUserDefaultsRead();
        Assert.AreSame(snapshot, SettingsManager.UserDefaults);
        vm.ResetAll();
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        Assert.IsFalse(SettingsManager.Current.LaunchAtStartup);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(file));

        File.Move(file, file + ".saved");
        store.RetryUserDefaultsRead();
        Assert.IsFalse(vm.WillReplaceDefaults || vm.CanClearUserDefaults);
        Assert.AreEqual(Translations.Get("About.Defaults.Factory"), vm.UserDefaultsSourceText);
        Assert.IsNull(SettingsManager.UserDefaults);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
    }

    [TestMethod]
    public void Bug392_ReplacedSnapshotWithSameWriteTimeIsRecheckedAndLocksKeepThePriorBaseline()
    {
        var file = SeedPreferences("user-defaults.json", """{"lyricsEnabled":false}""");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        var previous = SettingsManager.UserDefaults;
        var time = File.GetLastWriteTimeUtc(file);
        SeedPreferences("user-defaults.json", """{"lyricsEnabled":true,"launchAtStartup":true}""");
        File.SetLastWriteTimeUtc(file, time);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.RetryUserDefaultsRead();
            Assert.IsFalse(store.CanRestoreDefaults);
            Assert.AreSame(previous, SettingsManager.UserDefaults);
        }
        store.RetryUserDefaultsRead();
        Assert.IsTrue(store.CanRestoreDefaults);
        Assert.IsTrue(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.AreNotSame(previous, SettingsManager.UserDefaults);
    }

    [TestMethod]
    public void Bug392_SameSizeAndWriteTimeCannotHideReplacedDefaults()
    {
        SeedPreferences("settings.json", """{"lyricsEnabled":false}""");
        var file = SeedPreferences("user-defaults.json", """{"lyricsEnabled":false}""");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        var before = SettingsManager.UserDefaults;
        var written = File.GetLastWriteTimeUtc(file);
        var length = new FileInfo(file).Length;
        SeedPreferences("user-defaults.json", """{"lyricsEnabled":true }""");
        File.SetLastWriteTimeUtc(file, written);
        Assert.AreEqual(length, new FileInfo(file).Length);
        Assert.AreEqual(written, File.GetLastWriteTimeUtc(file));

        store.RetryUserDefaultsRead();
        Assert.AreNotSame(before, SettingsManager.UserDefaults);
        Assert.IsTrue(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug392_ExclusiveLockSuspendsResetEvenForAnUnchangedSnapshot(bool savedInSession)
    {
        var file = SeedPreferences("user-defaults.json", """{"lyricsEnabled":false}""");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        if (savedInSession) Assert.IsNull(store.SaveCurrentAsUserDefaults());
        else SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        var snapshot = SettingsManager.UserDefaults;
        using var language = new LocalizationService();
        var vm = new ApplicationViewModel(store, null!, language);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            vm.OnApplicationPageLoaded();
            Assert.IsFalse(store.CanRestoreDefaults);
            Assert.IsFalse(vm.CanClearUserDefaults);
            Assert.AreEqual(Translations.Get("About.Defaults.Unavailable"), vm.UserDefaultsSourceText);
            Assert.AreSame(snapshot, SettingsManager.UserDefaults);
        }

        store.RetryUserDefaultsRead();
        Assert.IsTrue(store.CanRestoreDefaults);
        Assert.AreSame(snapshot, SettingsManager.UserDefaults);
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-5));
        vm.OnApplicationPageLoaded();
        Assert.AreEqual(new DateTimeOffset(File.GetLastWriteTimeUtc(file)), store.UserDefaultsWrittenUtc);
        Assert.AreSame(snapshot, SettingsManager.UserDefaults);
    }

    [TestMethod]
    public void Bug392_InspectingOtherDefaultsDoesNotMarkThemAsApplied()
    {
        SeedPreferences("user-defaults.json", """{"lyricsEnabled":false}""");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        SettingsManager.SetUserDefaults(store.LoadUserDefaults());
        var active = SettingsManager.UserDefaults;
        Assert.IsFalse(store.LoadUserDefaults()!.LyricsEnabled);
        store.RetryUserDefaultsRead();
        Assert.AreSame(active, SettingsManager.UserDefaults);

        SeedPreferences("user-defaults.json", """{"lyricsEnabled":true}""");
        Assert.IsTrue(store.LoadUserDefaults()!.LyricsEnabled);
        Assert.IsTrue(store.LoadUserDefaults()!.LyricsEnabled);
        Assert.AreSame(active, SettingsManager.UserDefaults);
        store.RetryUserDefaultsRead();
        Assert.IsTrue(SettingsManager.UserDefaults!.LyricsEnabled);
        Assert.AreNotSame(active, SettingsManager.UserDefaults);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug392_DefaultsFeedbackEndsOnNextVisitButNotOnRefresh(bool clear)
    {
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        using var language = new LocalizationService();
        var vm = new ApplicationViewModel(store, null!, language);
        vm.SaveUserDefaults();
        var file = Path.Combine(_directory, "user-defaults.json");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (clear) vm.ClearUserDefaults();
            else vm.SaveUserDefaults();
            vm.RefreshDefaults();
            Assert.AreEqual(Translations.Get(clear ? "About.Status.ClearDefaultsFailed" : "About.Status.SaveDefaultsFailed"),
                vm.DefaultsStatusText);
        }

        if (clear) File.Move(file, file + ".saved");
        vm.OnApplicationPageLoaded();
        Assert.AreEqual(string.Empty, vm.DefaultsStatusText);
        Assert.AreEqual(!clear, vm.WillReplaceDefaults);
        Assert.AreEqual(!clear, vm.CanClearUserDefaults);
    }

    [TestMethod]
    public void Bug391_PanelResetRequiresBothSettingsFilesAndAChangedPanel()
    {
        var main = SeedPreferences("settings.json", """{"fullPanelPresentation":{"stayOpen":true}}""");
        File.Copy(main, main + ".bak");
        using var store = new SettingsPersistenceService(_directory);
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Initialize();
            Assert.IsTrue(SettingsManager.CanReset(SettingsResetScope.FullPanel));
            Assert.IsFalse(FullPanelPreferencesWindow.CanResetPanel(store));
        }
        store.Flush();
        Assert.IsTrue(FullPanelPreferencesWindow.CanResetPanel(store));

        var defaults = SeedPreferences("user-defaults.json", """{"fullPanelPresentation":{"stayOpen":false}}""");
        using (File.Open(defaults, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SettingsManager.SetUserDefaults(store.LoadUserDefaults());
            Assert.IsFalse(FullPanelPreferencesWindow.CanResetPanel(store));
        }
        File.WriteAllText(defaults, "{");
        store.RetryUserDefaultsRead();
        Assert.IsTrue(store.IsUserDefaultsDamaged);
        Assert.IsFalse(FullPanelPreferencesWindow.CanResetPanel(store));
        Assert.IsTrue(SettingsManager.Current.FullPanelPresentation.StayOpen);

        SeedPreferences("user-defaults.json", """{"fullPanelPresentation":{"stayOpen":false}}""");
        store.RetryUserDefaultsRead();
        Assert.IsTrue(FullPanelPreferencesWindow.CanResetPanel(store));
        SettingsManager.ResetFullPanel();
        Assert.IsFalse(SettingsManager.Current.FullPanelPresentation.StayOpen);
        Assert.IsFalse(FullPanelPreferencesWindow.CanResetPanel(store));
    }
}
