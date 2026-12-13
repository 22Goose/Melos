using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [STATestMethod]
    [DataRow("")]
    [DataRow("""{"schemaVersion":""")]
    [DataRow("[]")]
    [DataRow("""{"schemaVersion":9999,"settings":{}}""")]
    public void Bug263_RetryAfterAnInterruptedExternalWritePreservesTheUsableBackup(string incomplete)
    {
        var main = SeedPreferences("settings.json", """{"taskbarBarManualPadding":222}""");
        var backup = SeedPreferences("settings.json.bak", """{"taskbarBarManualPadding":111,"lyricsEnabled":false}""");
        var previous = File.ReadAllText(backup);
        using (var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1)))
        {
            store.Initialize();
            using (var other = File.Open(main, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                other.Write(System.Text.Encoding.UTF8.GetBytes(incomplete));
                SettingsManager.Current.TaskbarBarManualPadding = 333;
                store.Flush();
                Assert.IsTrue(store.SaveFailed);
                SettingsManager.Current.TaskbarBarManualPadding = 444;
                store.Flush();
                Assert.IsTrue(store.SaveFailed);
                Assert.AreEqual(previous, File.ReadAllText(backup));
            }
            store.Flush();
            Assert.IsTrue(store.CanExitForUpdate);
            Assert.AreEqual(previous, File.ReadAllText(backup));
        }

        var quarantined = Directory.GetFiles(_directory, incomplete.Contains("9999")
            ? "settings.json.unsupported-*" : "settings.json.invalid-*").Single();
        Assert.AreEqual(incomplete, File.ReadAllText(quarantined));
        using (var reopened = new SettingsPersistenceService(_directory))
        {
            reopened.Initialize();
            Assert.AreEqual(444, SettingsManager.Current.TaskbarBarManualPadding);
            Assert.AreEqual(SettingsRecoverySource.None, reopened.RecoverySource);
        }

        File.Delete(main);
        var package = PendingPackage();
        using var recovery = new SettingsPersistenceService(_directory);
        recovery.Initialize(() => false);
        Assert.AreEqual(SettingsRecoverySource.Backup, recovery.RecoverySource);
        Assert.AreEqual(111, SettingsManager.Current.TaskbarBarManualPadding);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        Assert.IsTrue(SettingsManager.Current.Update.PendingInstallNeedsReview);
        using var mutex = new InstallCoordinatorMutex();
        using var updates = CreateUpdater(package, mutex, recovery);
        Assert.IsFalse(updates.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
        updates.Start();
        Assert.IsFalse(updates.CurrentState.CanInstallOnStartup);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug263_AValidPrimaryStillRotatesAfterAWriteLock(bool lockBackup)
    {
        var main = SeedPreferences("settings.json", """{"taskbarBarManualPadding":222}""");
        var backup = SeedPreferences("settings.json.bak", """{"taskbarBarManualPadding":111}""");
        var original = File.ReadAllText(main);
        using var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1));
        store.Initialize();
        using (File.Open(lockBackup ? backup : main, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            SettingsManager.Current.TaskbarBarManualPadding = 333;
            store.Flush();
            Assert.IsTrue(store.SaveFailed);
            Assert.AreEqual(original, File.ReadAllText(main));
        }
        store.Flush();
        Assert.IsTrue(store.CanExitForUpdate);
        Assert.AreEqual(original, File.ReadAllText(backup));
        Assert.AreEqual(0, Directory.GetFiles(_directory, "*.invalid-*").Length);
        var saved = File.ReadAllText(main);
        SettingsManager.Current.TaskbarBarManualPadding = 444;
        store.Flush();
        Assert.AreEqual(saved, File.ReadAllText(backup));
    }
}
