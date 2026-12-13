using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class UpdatePackageRecoveryTests
{
    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void Bug257_EditDuringSetupCreationMustBeSavedBeforeShutdown(bool automatic, bool locked)
    {
        var original = SettingsManager.Current.Clone();
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var setupExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var store = new UpdatePackageStore(_directory);
            store.WritePendingRecord(CreatePending(store) with { InstallAttempted = false });
            var profile = Path.Combine(_directory, "profile");
            using var prefs = new SettingsPersistenceService(profile, TimeSpan.FromMinutes(1));
            prefs.Initialize();
            SettingsManager.Current.Update = UpdateSettings.Default with { AutoCheckEnabled = false };
            prefs.Flush();
            var uiThread = Environment.CurrentManagedThreadId;
            var setupThread = 0;
            var restarts = 0;
            var starts = 0;
            bool safeAtRestart = false;
            using var mutex = new InstallCoordinatorMutex();
            using var service = new UpdateService(new UpdateManifestClient(), new UpdatePackageDownloader(store),
                store, new TestInstallation(_directory), mutex, prefs)
            {
                StartSetup = (_, token) =>
                {
                    Interlocked.Increment(ref starts);
                    setupThread = Environment.CurrentManagedThreadId;
                    entered.Set();
                    return resume.Wait(TimeSpan.FromSeconds(5), token) ? setupExit.Task : null;
                }
            };
            service.RestartRequested += (_, _) =>
            {
                restarts++;
                safeAtRestart = prefs.CanExitForUpdate && Environment.CurrentManagedThreadId == uiThread;
            };

            using var hold = locked ? File.Open(prefs.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            var startup = automatic ? service.TryLaunchPendingInstallOnStartupAsync() : null;
            if (!automatic)
            {
                service.Start();
                service.RequestInstallAndExit();
            }
            PumpUntil(() => entered.IsSet);
            Assert.AreNotEqual(uiThread, setupThread);
            Assert.AreEqual(UpdatePrimaryAction.None, UpdatePresentationPolicy.ResolvePrimaryAction(service.CurrentState));
            SettingsManager.SetUpdateSettings(SettingsManager.Current.Update with { AutoCheckEnabled = true });
            Assert.IsFalse(prefs.CanExitForUpdate);
            resume.Set();
            PumpUntil(() => startup?.IsCompleted ?? (restarts > 0 || !service.CurrentState.IsBusy));
            if (startup is not null)
                Assert.AreEqual(!locked, startup.GetAwaiter().GetResult());
            Assert.AreEqual(!locked && !automatic ? 1 : 0, restarts);
            Assert.AreEqual(restarts > 0, safeAtRestart);
            Assert.AreEqual(!locked, prefs.CanExitForUpdate);
            Assert.IsTrue(store.ReadPendingRecord()!.InstallAttempted);

            if (locked)
            {
                // Start can be deferred until an unsuccessful startup handoff completes.
                service.Start();
                var waiting = service.CurrentState;
                Assert.AreEqual(UpdateInstallMode.WaitingForInstallerExit, waiting.InstallMode);
                Assert.AreEqual(UpdatePrimaryAction.None, UpdatePresentationPolicy.ResolvePrimaryAction(waiting));
                Assert.AreEqual(UpdateTrayAction.OpenUpdatePage, UpdatePresentationPolicy.ResolveTrayAction(waiting));
                service.CancelDownload();
                service.RequestInstallAndExit();
                Assert.IsFalse(service.TryLaunchPendingInstallOnStartupAsync().GetAwaiter().GetResult());
                Assert.AreSame(waiting, service.CurrentState);
                var keepOpen = prefs.TryPrepareForUserExitAsync(_ =>
                    Task.FromResult(SettingsPersistenceService.UserExitChoice.KeepOpen));
                PumpUntil(() => keepOpen.IsCompleted);
                Assert.IsFalse(keepOpen.GetAwaiter().GetResult());
                hold!.Dispose();
                prefs.Flush();
                Assert.AreSame(waiting, service.CurrentState);
                setupExit.SetResult();
                PumpUntil(() => !service.CurrentState.IsInstallerActive);
                Assert.AreEqual(UpdateInstallMode.Manual, service.CurrentState.InstallMode);
                Assert.IsTrue(UpdatePresentationPolicy.CanInstallNow(service.CurrentState));
                Assert.AreEqual(0, restarts, "Neither a successful save nor the old installer's exit authorizes a restart.");
            }

            Assert.AreEqual(1, starts);
            service.Dispose();
            prefs.Dispose();
            using var reopened = new SettingsPersistenceService(profile);
            reopened.Initialize();
            Assert.IsTrue(SettingsManager.Current.Update.AutoCheckEnabled);
        }
        finally
        {
            resume.Set();
            setupExit.TrySetResult();
            SettingsManager.Replace(original, SettingsResetScope.All);
        }
    }

    [STATestMethod]
    public void Bug257_RefusedSetupAndShutdownDuringHandoffCannotReplayACommand()
    {
        var before = SettingsManager.Current.Update;
        var exit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            SettingsManager.Current.Update = UpdateSettings.Default with { AutoCheckEnabled = false };
            var store = new UpdatePackageStore(_directory);
            store.WritePendingRecord(CreatePending(store) with { InstallAttempted = false });
            int attempts = 0;
            int restarts = 0;
            CancellationToken lifetime = default;
            using var mutex = new InstallCoordinatorMutex();
            using var service = new UpdateService(new UpdateManifestClient(), new UpdatePackageDownloader(store),
                store, new TestInstallation(_directory), mutex)
            {
                StartSetup = (_, token) =>
                {
                    lifetime = token;
                    return Interlocked.Increment(ref attempts) == 1 ? null : exit.Task;
                }
            };
            service.RestartRequested += (_, _) => restarts++;
            service.Start();
            service.RequestInstallAndExit();
            PumpUntil(() => !service.CurrentState.IsBusy);
            Assert.IsNotNull(service.CurrentState.FailureReason);
            Assert.AreEqual("Update.Reason.InstallerStartFailed", service.CurrentState.InstallFailureKey);
            Assert.IsTrue(UpdatePresentationPolicy.CanInstallNow(service.CurrentState));
            Assert.IsFalse(service.CurrentState.CanInstallOnStartup);
            service.RequestInstallAndExit();
            service.RequestInstallAndExit();
            PumpUntil(() => restarts == 1);
            service.RequestInstallAndExit();
            service.Dispose();
            Assert.IsTrue(lifetime.IsCancellationRequested);
            Assert.AreEqual(2, attempts);
            Assert.AreEqual(1, restarts);
        }
        finally
        {
            exit.TrySetResult();
            SettingsManager.Current.Update = before;
        }
    }

    [TestMethod]
    [DataRow("Update.Reason.InstallerStartFailed")]
    [DataRow("Update.Reason.SettingsNotSaved")]
    [DataRow("Update.Reason.InstallerInUse")]
    public void Bug260_ReopeningAnInstallFailureShowsCurrentLanguageAndRetriesSetup(string key)
    {
        var ready = UpdateState.Initial("1.0") with
        {
            Phase = UpdatePhase.Ready,
            FailureReason = "previous language",
            InstallFailureKey = key
        };
        Assert.IsTrue(UpdateCardWindowPolicy.ShouldShowFailure(ready));
        Assert.AreEqual(Translations.Get("Update.Card.Phase.InstallBlocked"), UpdateCardWindowPolicy.ResolveFailureHeadline(ready));
        Assert.AreEqual(Translations.Get(key), UpdatePresentationPolicy.ResolveStatusText(ready, null, DateTimeOffset.UtcNow));
        Assert.AreEqual(Translations.Get("Update.Action.RetryInstall"), UpdatePresentationPolicy.ResolvePrimaryActionText(ready));
        Assert.AreEqual(UpdateInvitationPrimaryBehavior.InstallNow, UpdateCardWindowPolicy.ResolveInvitationPrimaryBehavior(ready));
        Assert.AreEqual(UpdatePrimaryAction.InstallAndRestart, UpdatePresentationPolicy.ResolvePrimaryAction(ready));
        Assert.IsFalse(UpdateCardWindowPolicy.ShouldShowFailure(ready with { FailureReason = null, InstallFailureKey = null }));
    }
}
