using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    [DataRow("", "invalid", false)]
    [DataRow("{", "invalid", true)]
    [DataRow("""{"schemaVersion":1,"settings":{"lyricsEnabled":false}}""", "unsupported", false)]
    [DataRow("""{"schemaVersion":917,"settings":{"lyricsEnabled":false}}""", "unsupported", true)]
    [DataRow("""{"SchemaVersion":917,"settings":["future shape"]}""", "unsupported", false)]
    public void Bug282_TheLastUnusableBackupSurvivesOrdinarySaves(string contents, string reason, bool badPrimary)
    {
        Directory.CreateDirectory(_directory);
        var main = Path.Combine(_directory, "settings.json");
        var backup = main + ".bak";
        if (badPrimary) File.WriteAllText(main, "{");
        File.WriteAllText(backup, contents);
        var original = File.ReadAllBytes(backup);
        using (var store = new SettingsPersistenceService(_directory))
        {
            store.Initialize(() => false);
            Assert.AreEqual(SettingsRecoverySource.Defaults, store.RecoverySource);
            Assert.IsFalse(store.IsFirstRun);
            Assert.IsFalse(store.ShouldApplyStartupRegistration);
            Assert.IsTrue(SettingsManager.Current.LyricsEnabled);
            Assert.IsTrue(SettingsManager.Current.Update.PendingInstallNeedsReview);
            var first = File.ReadAllBytes(main);
            SettingsManager.Current.TaskbarBarManualPadding = 245;
            store.Flush();
            CollectionAssert.AreEqual(first, File.ReadAllBytes(backup));
            var second = File.ReadAllBytes(main);
            SettingsManager.Current.TaskbarBarManualPadding = 255;
            store.Flush();
            CollectionAssert.AreEqual(second, File.ReadAllBytes(backup));
        }

        using var reopened = new SettingsPersistenceService(_directory);
        reopened.Initialize(() => false);
        Assert.AreEqual(255, SettingsManager.Current.TaskbarBarManualPadding);
        Assert.AreEqual(SettingsRecoverySource.None, reopened.RecoverySource);
        var archived = Directory.GetFiles(_directory, $"settings.json.bak.{reason}-*").Single();
        CollectionAssert.AreEqual(original, File.ReadAllBytes(archived));
    }

    [TestMethod]
    [DataRow(FileShare.Read, false)]
    [DataRow(FileShare.None, false)]
    [DataRow(FileShare.Read, true)]
    public void Bug282_BackupRenameWaitsAndRechecksAFileThatWasRepaired(FileShare share, bool repaired)
    {
        Directory.CreateDirectory(_directory);
        var main = Path.Combine(_directory, "settings.json");
        var backup = main + ".bak";
        const string old = """{"schemaVersion":999,"settings":{}}""";
        File.WriteAllText(backup, old);
        using var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1));
        using (File.Open(backup, FileMode.Open, FileAccess.Read, share))
        {
            store.Initialize(() => false);
            Assert.IsTrue(store.IsStartupReadPending);
            SettingsManager.Current.TaskbarBarManualPadding = 240;
            store.Flush();
            Assert.IsTrue(store.SaveFailed);
            Assert.IsFalse(store.CanExitForUpdate);
            Assert.IsFalse(File.Exists(main));
            Assert.AreEqual(0, Directory.GetFiles(_directory, "settings.json.bak.unsupported-*").Length);
        }
        Assert.AreEqual(old, File.ReadAllText(backup));
        if (repaired) SeedPreferences("settings.json.bak", """{"lyricsEnabled":false}""");
        store.Flush();
        Assert.IsTrue(store.CanExitForUpdate);
        Assert.IsFalse(store.IsStartupReadPending);
        Assert.AreEqual(repaired ? SettingsRecoverySource.Backup : SettingsRecoverySource.Defaults, store.RecoverySource);
        Assert.AreEqual(240, SettingsManager.Current.TaskbarBarManualPadding);
        Assert.AreEqual(!repaired, SettingsManager.Current.LyricsEnabled);
        var copies = Directory.GetFiles(_directory, "settings.json.bak.unsupported-*");
        if (repaired) Assert.AreEqual(0, copies.Length);
        else Assert.AreEqual(old, File.ReadAllText(copies.Single()));
    }

    [TestMethod]
    public void Bug282_AHealthyPrimaryUnderATemporaryLockKeepsNormalRotation()
    {
        var main = SeedPreferences("settings.json", """{"lyricsEnabled":false}""");
        var backup = main + ".bak";
        const string marker = """{"schemaVersion":999,"settings":{}}""";
        File.WriteAllText(backup, marker);
        var original = File.ReadAllBytes(main);
        using var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1));
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Initialize(() => false);
            Assert.IsTrue(store.IsStartupReadPending);
            Assert.AreEqual(marker, File.ReadAllText(backup));
        }
        store.Flush();
        Assert.AreEqual(SettingsRecoverySource.None, store.RecoverySource);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        Assert.AreEqual(marker, File.ReadAllText(backup));
        SettingsManager.Current.TaskbarBarManualPadding = 250;
        store.Flush();
        CollectionAssert.AreEqual(original, File.ReadAllBytes(backup));
        Assert.AreEqual(0, Directory.GetFiles(_directory, "settings.json.bak.unsupported-*").Length);
    }
}
