using System.Text.Json;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class UpdatePackageRecoveryTests
{
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug267_PostponedInstallerStaysReadyAcrossRestartsAndAllowsManualInstall(bool installEarly)
    {
        var original = SettingsManager.Current.Update;
        try
        {
            var store = new UpdatePackageStore(_directory);
            var pending = CreatePending(store) with { InstallAttempted = false };
            store.WritePendingRecord(pending);
            SettingsManager.SetUpdateSettings(UpdateSettings.Default with { AutoCheckEnabled = false });
            using var mutex = new InstallCoordinatorMutex();
            var starts = 0;
            UpdateService Create() => new(new UpdateManifestClient(), new UpdatePackageDownloader(store),
                store, new TestInstallation(_directory), mutex)
            {
                StartSetup = (_, _) => { Interlocked.Increment(ref starts); return Task.CompletedTask; }
            };

            using (var service = Create())
            {
                service.Start();
                Assert.IsTrue(service.CurrentState.CanInstallOnStartup, "Turning off daily checks alone must leave a downloaded update intact.");
                var delayed = UpdateCardSnoozePolicy.Snooze(SettingsManager.Current.Update, service.CurrentState, DateTimeOffset.UtcNow);
                Assert.IsNull(delayed.PendingInstallDeferral);
                Assert.IsFalse(JsonSerializer.Serialize(delayed).Contains("PendingInstallDeferral", StringComparison.Ordinal));
                SettingsManager.SetUpdateSettings(delayed);
                Assert.IsFalse(service.CurrentState.CanInstallOnStartup);
                Assert.AreEqual(Translations.Format("Update.Status.ReadyDeferred", "V91.0", delayed.SnoozedUntilUtc!.Value.ToLocalTime()),
                    UpdatePresentationPolicy.ResolveStatusText(service.CurrentState, null, DateTimeOffset.UtcNow));
                Assert.AreEqual(pending, store.ReadPendingRecord());
            }

            using (var reopened = Create())
            {
                Assert.IsFalse(reopened.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
                reopened.Start();
                var state = reopened.CurrentState;
                Assert.IsFalse(state.CanInstallOnStartup);
                Assert.AreEqual(UpdatePrimaryAction.InstallAndRestart, UpdatePresentationPolicy.ResolvePrimaryAction(state));
                Assert.AreEqual(UpdateTrayAction.InstallAndRestart, UpdatePresentationPolicy.ResolveTrayAction(state));
                Assert.AreEqual(pending, store.ReadPendingRecord());
                Assert.AreEqual(0, starts);
                if (installEarly)
                {
                    var restart = false;
                    reopened.RestartRequested += (_, _) => restart = true;
                    reopened.RequestInstallAndExit();
                    reopened.RequestInstallAndExit();
                    PumpUntil(() => restart);
                    Assert.AreEqual(1, starts);
                }
                else
                {
                    SettingsManager.SetUpdateSettings(SettingsManager.Current.Update with { SnoozedUntilUtc = DateTimeOffset.UtcNow.AddSeconds(-1) });
                    Assert.IsTrue(reopened.CurrentState.CanInstallOnStartup);
                    Assert.AreEqual(0, starts, "Expiry must not launch Setup in a running session.");
                }
            }
            using var next = Create();
            Assert.AreEqual(!installEarly, next.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
            Assert.AreEqual(1, starts);
            Assert.IsTrue(store.ReadPendingRecord()!.InstallAttempted);
        }
        finally { SettingsManager.SetUpdateSettings(original); }
    }

    [STATestMethod]
    public void Bug267_AnotherReminderCannotReleaseAnOlderInstallerBeforeItsOwnDeadline()
    {
        var original = SettingsManager.Current.Update;
        try
        {
            var now = DateTimeOffset.UtcNow;
            var store = new UpdatePackageStore(_directory);
            var package = CreatePending(store) with { InstallAttempted = false };
            store.WritePendingRecord(package);
            var before = UpdateCardSnoozePolicy.CreateSnoozedSettings(UpdateSettings.Default with { AutoCheckEnabled = false }, "V91.0.0", now);
            SettingsManager.SetUpdateSettings(before);
            using var mutex = new InstallCoordinatorMutex();
            using var service = new UpdateService(new UpdateManifestClient(), new UpdatePackageDownloader(store),
                store, new TestInstallation(_directory), mutex)
            {
                StartSetup = (_, _) => throw new AssertFailedException("Suppressed package reached Setup.")
            };
            service.Start();
            var ready = service.CurrentState;
            var offer = ready with { Phase = UpdatePhase.Available, Manifest = ready.Manifest! with { Version = "92.0" } };
            Assert.IsTrue(UpdateCardSnoozePolicy.ShouldPresentUpdateCard(offer, before, now.AddHours(2), false, false));
            var later = UpdateCardSnoozePolicy.Snooze(before, offer, now.AddHours(2));
            later = JsonSerializer.Deserialize<UpdateSettings>(JsonSerializer.Serialize(later)).Normalize();
            Assert.AreEqual(now.AddHours(24), later.PendingInstallDeferral?.UntilUtc);
            Assert.AreEqual(now.AddHours(26), later.SnoozedUntilUtc);
            Assert.IsFalse(UpdateCardSnoozePolicy.ShouldPresentUpdateCard(ready, later, now.AddDays(-1), false, false));
            Assert.IsFalse(UpdateCardSnoozePolicy.ShouldPresentUpdateCard(ready, later, now.AddHours(24).AddTicks(-1), false, false));
            Assert.IsTrue(UpdateCardSnoozePolicy.ShouldPresentUpdateCard(ready, later, now.AddHours(24), false, false));
            Assert.IsFalse(UpdateCardSnoozePolicy.ShouldPresentUpdateCard(offer, later, now.AddHours(25), false, false));
            Assert.IsTrue(UpdateCardSnoozePolicy.ShouldPresentUpdateCard(offer, later, now.AddHours(26), false, false));
            Assert.IsNull(UpdateCardSnoozePolicy.ResolveDeferral(later, "93.0", now.AddHours(3)));
            SettingsManager.SetUpdateSettings(later);
            Assert.IsFalse(service.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
            var extended = UpdateCardSnoozePolicy.Snooze(later, ready, now.AddHours(4));
            Assert.AreEqual(now.AddHours(28), extended.PendingInstallDeferral?.UntilUtc);
            Assert.AreEqual(now.AddHours(26), extended.SnoozedUntilUtc);
            Assert.AreEqual("92.0", extended.SnoozedVersion);
            SettingsManager.SetUpdateSettings(before with { SkippedVersion = "91.0", SnoozedUntilUtc = now.AddMinutes(-10) });
            Assert.IsFalse(service.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
            Assert.AreEqual(package, store.ReadPendingRecord());
        }
        finally { SettingsManager.SetUpdateSettings(original); }
    }
}
