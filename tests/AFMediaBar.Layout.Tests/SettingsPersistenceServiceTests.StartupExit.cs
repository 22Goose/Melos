using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Choice = AFMediaBar.Classes.Services.SettingsPersistenceService.UserExitChoice;

namespace AFMediaBar.Layout.Tests;

/// <summary>登录启动、延迟读取和主动退出的设置边界。/ Startup registration, deferred reads and explicit user exit.</summary>
public sealed partial class SettingsPersistenceServiceTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Bug385_AutomaticRestoreCannotMoveAnEntryOrAdoptAPortableCopy(bool installed)
    {
        const string path = @"C:\Example Melos\AFMediaBar.exe";
        const string other = @"C:\Melos\AFMediaBar.exe";
        var owned = StartupRegistrationPolicy.Classify(StartupRegistrationPolicy.BuildCommandLine(path), path, installed);
        var missing = StartupRegistrationPolicy.Classify(null, path, installed);
        var foreign = StartupRegistrationPolicy.Classify(StartupRegistrationPolicy.BuildCommandLine(other), path, installed);

        Assert.AreEqual(StartupRegistrationState.Registered, owned);
        Assert.IsTrue(StartupRegistrationPolicy.CanRestore(owned));
        Assert.AreEqual(true, StartupRegistrationPolicy.RecoveredPreference(owned));
        Assert.AreEqual(installed ? StartupRegistrationState.Missing : StartupRegistrationState.Portable, missing);
        Assert.AreEqual(installed, StartupRegistrationPolicy.CanRestore(missing));
        Assert.AreEqual(false, StartupRegistrationPolicy.RecoveredPreference(missing));
        Assert.AreEqual(StartupRegistrationState.OtherCopy, foreign);
        Assert.IsFalse(StartupRegistrationPolicy.CanRestore(foreign));
        Assert.IsNull(StartupRegistrationPolicy.RecoveredPreference(foreign));
        Assert.IsFalse(StartupRegistrationPolicy.CanRestore(StartupRegistrationState.Unknown));
        Assert.IsFalse(StartupRegistrationPolicy.CanRestore(StartupRegistrationPolicy.Classify("\"unclosed", path, installed)));
    }

    [TestMethod]
    public void Bug385_RecoveryInAnotherCopyCannotTurnOffTheOwnersRegistration()
    {
        System.IO.Directory.CreateDirectory(_directory);
        System.IO.File.WriteAllText(System.IO.Path.Combine(_directory, "settings.json"), "invalid");
        using (var portable = new SettingsPersistenceService(_directory))
        {
            portable.Initialize(() => StartupRegistrationPolicy.RecoveredPreference(StartupRegistrationState.OtherCopy));
            Assert.IsFalse(portable.ShouldApplyStartupRegistration);
            Assert.IsTrue(portable.RecoveredStartupUnknown);
            SettingsManager.Current.LyricsEnabled = false;
            portable.Flush();
            AssertRecoveryEnvelope(portable.SettingsPath, pending: true, launch: false);
        }

        using var owner = new SettingsPersistenceService(_directory);
        owner.Initialize(() => StartupRegistrationPolicy.RecoveredPreference(StartupRegistrationState.Registered));
        Assert.IsFalse(owner.ShouldApplyStartupRegistration);
        Assert.IsFalse(owner.RecoveredStartupUnknown);
        Assert.IsTrue(SettingsManager.Current.LaunchAtStartup);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
    }

    [TestMethod]
    public void Bug217_StartupOnlyRequestsWriteAccessForAnActualChange()
    {
        const string executable = @"C:\Synthetic Melos\AFMediaBar.exe";
        string current = StartupRegistrationPolicy.BuildCommandLine(executable);
        Assert.IsFalse(StartupRegistrationPolicy.NeedsChange(current, executable, true));
        Assert.IsTrue(StartupRegistrationPolicy.NeedsChange(current, executable, false));
        Assert.IsTrue(StartupRegistrationPolicy.NeedsChange($"\"{executable}\"", executable, true));
        Assert.IsTrue(StartupRegistrationPolicy.NeedsChange(null, executable, true));
        Assert.IsFalse(StartupRegistrationPolicy.NeedsChange(null, executable, false));
        Assert.IsFalse(StartupRegistrationPolicy.NeedsChange(@"C:\Elsewhere\AFMediaBar.exe --startup", executable, false));
    }

    [TestMethod]
    public void Bug217_StartupIsolationDoesNotClaimWindowsRegistration()
    {
        const string variable = SettingsPersistenceService.DataDirectoryEnvironmentVariable;
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, _directory);
            var startup = new StartupRegistrationService();
            Assert.IsTrue(startup.IsIsolated);
            Assert.IsNull(startup.IsRegistered());
            using var store = new SettingsPersistenceService(_directory);
            using var localization = new LocalizationService();
            store.Initialize();
            var vm = new ApplicationViewModel(store, startup, localization);
            vm.RefreshSettings();
            Assert.IsFalse(vm.CanChangeStartup);
            Assert.IsFalse(vm.CanRetryStartup);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.StartupDescription));
            var original = vm.LaunchAtStartup;
            vm.LaunchAtStartup = !original;
            Assert.AreEqual(original, vm.LaunchAtStartup);
        }
        finally { Environment.SetEnvironmentVariable(variable, previous); }
    }

    [TestMethod]
    public void Bug443_IsolatedStartupExplainsTheSettingWithoutOfferingTheWindowsAction()
    {
        const string variable = SettingsPersistenceService.DataDirectoryEnvironmentVariable;
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, _directory);
            using var store = new SettingsPersistenceService(_directory);
            using var localization = new LocalizationService();
            store.Initialize();
            SettingsManager.Current.LaunchAtStartup = true;
            var vm = new ApplicationViewModel(store, new StartupRegistrationService(), localization);
            vm.RefreshSettings();
            Assert.IsFalse(vm.ShowsStartupControls);
            Assert.IsFalse(vm.LaunchAtStartup);
            vm.LaunchAtStartup = false;
            Assert.IsTrue(SettingsManager.Current.LaunchAtStartup);
            Assert.IsNull(SettingsSearchIndex.FindTarget("About.Startup.OpenWindows"));
            foreach (string term in new[] { "Windows 启动应用", "Windows 啟動應用程式", "Windows startup apps" })
                Assert.AreEqual("About.Row.Startup.Title", SettingsSearchPolicy.Search(term, SettingsSearchIndex.Entries).First().TargetKey);

            Environment.SetEnvironmentVariable(variable, null);
            Assert.IsTrue(vm.ShowsStartupControls);
            Assert.IsNotNull(SettingsSearchIndex.FindTarget("About.Startup.OpenWindows"));
        }
        finally { Environment.SetEnvironmentVariable(variable, previous); }
    }

    [TestMethod]
    public void Bug218_StartupWaitsForTheOriginalFileBeforeChangingLoginOrDefaults()
    {
        using (var writer = new SettingsPersistenceService(_directory))
        {
            writer.Initialize();
            SettingsManager.Current.LaunchAtStartup = false;
            SettingsManager.Current.LyricsEnabled = false;
            Assert.IsNull(writer.SaveCurrentAsUserDefaults());
        }
        using var store = new SettingsPersistenceService(_directory);
        using var localization = new LocalizationService();
        var vm = new ApplicationViewModel(store, null!, localization);
        using (File.Open(store.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Initialize();
            Assert.IsFalse(store.IsFirstRun);
            Assert.IsFalse(vm.SettingsReady);
            Assert.IsFalse(vm.CanChangeStartup);
            bool fallback = vm.LaunchAtStartup;
            vm.LaunchAtStartup = !fallback;
            Assert.AreEqual(fallback, vm.LaunchAtStartup);
            vm.RetryStartup();
            vm.ResetAll();
            Assert.IsNotNull(store.SaveCurrentAsUserDefaults());
            Assert.IsNotNull(store.ClearUserDefaults());
            Assert.IsTrue(store.HasStoredUserDefaults);
        }
        store.Flush();
        Assert.IsTrue(vm.SettingsReady);
        Assert.IsFalse(vm.LaunchAtStartup);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        vm.ResetAll();
        Assert.IsFalse(vm.LaunchAtStartup);
    }

    [TestMethod]
    public async Task Bug219_UserExitRetriesUntilTheActualSettingsAreSafe()
    {
        using (var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1)))
        {
            store.Initialize();
            using var held = File.Open(store.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None);
            SettingsManager.Current.LaunchAtStartup = false;
            int prompts = 0;
            bool canExit = await store.TryPrepareForUserExitAsync(waiting =>
            {
                Assert.IsFalse(waiting);
                prompts++;
                if (prompts == 1) return Task.FromResult(Choice.Retry);
                Assert.AreEqual(2, prompts);
                held.Dispose();
                SettingsManager.Current.LyricsEnabled = false;
                return Task.FromResult(Choice.Retry);
            });
            Assert.IsTrue(canExit);
            Assert.AreEqual(2, prompts);
            Assert.IsFalse(store.SaveFailed);
        }
        using var reloaded = new SettingsPersistenceService(_directory);
        reloaded.Initialize();
        Assert.IsFalse(SettingsManager.Current.LaunchAtStartup);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
    }

    [TestMethod]
    public async Task Bug219_UserExitKeepsLockedChangesUnlessExplicitlyDiscarded()
    {
        using var store = new SettingsPersistenceService(_directory, TimeSpan.FromMinutes(1));
        store.Initialize();
        Assert.IsTrue(await store.TryPrepareForUserExitAsync(_ => throw new AssertFailedException("No edits.")));
        using (File.Open(store.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            SettingsManager.Current.LaunchAtStartup = false;
            Assert.IsFalse(await store.TryPrepareForUserExitAsync(_ => Task.FromResult(default(Choice))));
            Assert.IsTrue(store.SaveFailed);
            Assert.IsFalse(SettingsManager.Current.LaunchAtStartup);
            Assert.IsTrue(await store.TryPrepareForUserExitAsync(_ => Task.FromResult(Choice.ExitAnyway)));
        }
        Assert.IsTrue(await store.TryPrepareForUserExitAsync(_ => throw new AssertFailedException("File unlocked.")));
        Assert.IsFalse(store.SaveFailed);
    }

    [TestMethod]
    public async Task Bug219_UserExitDoesNotReplaceUnreadPreferencesOrPromptWithoutEdits()
    {
        using (var writer = new SettingsPersistenceService(_directory))
        {
            writer.Initialize();
            SettingsManager.Current.LaunchAtStartup = false;
        }
        using var store = new SettingsPersistenceService(_directory);
        using (File.Open(store.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Initialize();
            Assert.IsTrue(store.IsStartupReadPending);
            Assert.IsTrue(await store.TryPrepareForUserExitAsync(_ => throw new AssertFailedException("No edits.")));
            SettingsManager.Current.LyricsEnabled = false;
            var exit = await store.TryPrepareForUserExitAsync(waiting =>
            {
                Assert.IsTrue(waiting);
                return Task.FromResult(Choice.KeepOpen);
            });
            Assert.IsFalse(exit);
        }
        Assert.IsTrue(await store.TryPrepareForUserExitAsync(_ => throw new AssertFailedException("File unlocked.")));
        Assert.IsFalse(SettingsManager.Current.LaunchAtStartup);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
    }
}
