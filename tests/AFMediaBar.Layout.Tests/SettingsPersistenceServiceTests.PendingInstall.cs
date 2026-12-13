using System.Security.Cryptography;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    private sealed class LocalInstallation(string directory) : InstalledApplicationProbe
    {
        public override InstalledApplicationInfo Probe() => new(true, false, directory, "1.0", null);
        internal override bool HasOtherInstanceInCurrentInstallation() => false;
    }

    private UpdateService CreateUpdater(UpdatePackageStore store, InstallCoordinatorMutex mutex,
        SettingsPersistenceService preferences) =>
        new(new UpdateManifestClient(), new UpdatePackageDownloader(store), store,
            new LocalInstallation(_directory), mutex, preferences);

    private UpdatePackageStore PendingPackage(bool attempted = false)
    {
        var store = new UpdatePackageStore(UpdatePackageStore.ResolveDirectory(_directory));
        Directory.CreateDirectory(store.DirectoryPath);
        var path = Path.Combine(store.DirectoryPath, "Melos-Setup-V91.exe");
        byte[] data = [1, 2, 3, 4, 5];
        File.WriteAllBytes(path, data);
        store.WritePendingRecord(new UpdatePendingFileRecord(path, "91.0", Convert.ToHexString(SHA256.HashData(data)),
            data.Length, File.GetLastWriteTimeUtc(path)) { InstallAttempted = attempted });
        return store;
    }

    [STATestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(true, true, false)]
    [DataRow(true, true, true)]
    public void Bug247_RecoveryKeepsTheOldPackageManualEvenIfItsRecordWasLocked(
        bool backup, bool locked, bool allowReading)
    {
        var store = PendingPackage();
        File.WriteAllText(Path.Combine(_directory, "settings.json"), "invalid");
        if (backup)
            SeedPreferences("settings.json.bak",
                """{"update":{"autoCheckEnabled":false,"skippedVersion":"91.0"}}""");

        using var mutex = new InstallCoordinatorMutex();
        for (int boot = 0; boot < 3; boot++)
        {
            var holdRecord = locked && boot == 0;
            using var held = holdRecord ? File.Open(store.PendingRecordPath, FileMode.Open, FileAccess.Read,
                allowReading ? FileShare.Read : FileShare.None) : null;
            using var prefs = new SettingsPersistenceService(_directory);
            prefs.Initialize(() => false);
            if (boot == 0)
                Assert.AreEqual(backup ? SettingsRecoverySource.Backup : SettingsRecoverySource.Defaults, prefs.RecoverySource);
            Assert.AreEqual(boot == 0 || (locked && boot == 1), SettingsManager.Current.Update.PendingInstallNeedsReview);
            SettingsManager.SetUserDefaults(new AppSettings { Update = UpdateSettings.Default with { AutoCheckEnabled = false } });
            SettingsManager.ResetAll();
            using var updates = CreateUpdater(store, mutex, prefs);
            Assert.IsFalse(updates.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
            updates.Start();
            Assert.AreEqual(holdRecord, SettingsManager.Current.Update.PendingInstallNeedsReview);
            Assert.IsFalse(updates.CurrentState.CanInstallOnStartup);
            if (!holdRecord || allowReading)
            {
                Assert.AreEqual(!holdRecord, store.ReadPendingRecord()!.InstallAttempted);
                Assert.IsTrue(updates.CurrentState.IsReady);
                Assert.AreEqual(UpdatePrimaryAction.InstallAndRestart,
                    UpdatePresentationPolicy.ResolvePrimaryAction(updates.CurrentState));
            }
            prefs.Flush();
            Assert.IsFalse(prefs.SaveFailed);
        }
    }

    [STATestMethod]
    public void Bug247_MissingProfileWithLockedPendingRecordKeepsFirstRunWithoutInstalling()
    {
        var store = PendingPackage();
        using var mutex = new InstallCoordinatorMutex();
        using (File.Open(store.PendingRecordPath, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var prefs = new SettingsPersistenceService(_directory))
        {
            prefs.Initialize();
            Assert.IsTrue(prefs.IsFirstRun);
            Assert.IsTrue(prefs.ShouldApplyStartupRegistration);
            Assert.IsTrue(SettingsManager.Current.Update.PendingInstallNeedsReview);
            using var updates = CreateUpdater(store, mutex, prefs);
            updates.Start();
        }
        using var reopened = new SettingsPersistenceService(_directory);
        reopened.Initialize();
        using var retry = CreateUpdater(store, mutex, reopened);
        Assert.IsFalse(retry.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
        retry.Start();
        Assert.IsTrue(retry.CurrentState.IsReady);
        Assert.IsFalse(retry.CurrentState.CanInstallOnStartup);
        Assert.IsFalse(SettingsManager.Current.Update.PendingInstallNeedsReview);
    }

    [STATestMethod]
    public void Bug247_RecoveryWithoutAnOldPackageDoesNotBlockFutureDownloads()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "settings.json"), "invalid");
        using var prefs = new SettingsPersistenceService(_directory);
        prefs.Initialize(() => false);
        Assert.IsTrue(SettingsManager.Current.Update.PendingInstallNeedsReview);
        using var mutex = new InstallCoordinatorMutex();
        using (var updates = CreateUpdater(new UpdatePackageStore(UpdatePackageStore.ResolveDirectory(_directory)), mutex, prefs))
            updates.Start();
        Assert.IsFalse(SettingsManager.Current.Update.PendingInstallNeedsReview);
        prefs.Flush();
        Assert.IsFalse(File.ReadAllText(prefs.SettingsPath).Contains("pendingInstallNeedsReview"));

        var store = PendingPackage();
        using var next = CreateUpdater(store, mutex, prefs);
        next.Start();
        Assert.IsTrue(next.CurrentState.CanInstallOnStartup);
        Assert.IsFalse(store.ReadPendingRecord()!.InstallAttempted);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug248_ReadyMessageMatchesTheAutomaticInstallDecision(bool attempted)
    {
        using var prefs = new SettingsPersistenceService(_directory);
        prefs.Initialize(() => false);
        var store = PendingPackage(attempted);
        using var mutex = new InstallCoordinatorMutex();
        using var updates = CreateUpdater(store, mutex, prefs);
        var before = File.GetLastWriteTimeUtc(store.PendingRecordPath);
        updates.Start();
        var state = updates.CurrentState;
        Assert.IsTrue(state.IsReady);
        Assert.AreEqual(!attempted, state.CanInstallOnStartup);
        Assert.AreEqual(before, File.GetLastWriteTimeUtc(store.PendingRecordPath));
        Assert.AreEqual(Translations.Format(attempted ? "Update.Status.ReadyManual" : "Update.Status.Ready", "V91.0"),
            UpdatePresentationPolicy.ResolveStatusText(state, null, DateTimeOffset.UtcNow));
        var skipped = state with { IsSkipped = true };
        Assert.IsFalse(skipped.CanInstallOnStartup);
        Assert.AreEqual(Translations.Format("Update.Status.ReadyManual", "V91.0"),
            UpdatePresentationPolicy.ResolveStatusText(skipped, null, DateTimeOffset.UtcNow));
    }
}
