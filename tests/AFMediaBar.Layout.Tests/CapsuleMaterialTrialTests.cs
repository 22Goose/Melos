using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public class CapsuleMaterialTrialTests
{
    [TestMethod]
    public async Task Bug110_RescanWaitsForDiscoveryAndAllowsRetryWithoutStartingTwice()
    {
        var scan = new FirstRunPlayerScan();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busyStates = new List<bool>();
        int requests = 0;
        Task Reconnect() { requests++; return pending.Task; }
        Task Click() => scan.RunAsync(Reconnect, () => true, () => busyStates.Add(scan.IsRunning));

        var first = Click();
        Assert.IsTrue(scan.IsRunning);
        await Click();
        Assert.AreEqual(1, requests);
        CollectionAssert.AreEqual(new[] { true }, busyStates);

        pending.SetResult();
        await first;
        Assert.IsFalse(scan.IsRunning);
        await Click();
        Assert.AreEqual(2, requests);
        CollectionAssert.AreEqual(new[] { true, false, true, false }, busyStates);
    }

    [TestMethod]
    public async Task Bug110_FailedScanIsRetryableAndDismissedCardIgnoresLateDiscovery()
    {
        var scan = new FirstRunPlayerScan();
        var busyStates = new List<bool>();
        var active = true;
        Task Click(Func<Task> connect) =>
            scan.RunAsync(connect, () => active, () => busyStates.Add(scan.IsRunning));

        await Click(() => Task.FromException(new InvalidOperationException("offline")));
        Assert.IsFalse(scan.IsRunning);

        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = Click(() => pending.Task);
        Assert.IsTrue(scan.IsRunning);
        active = false; // Closed, opened the guide, or a real title has already arrived.
        pending.SetResult();
        await retry;
        Assert.IsFalse(scan.IsRunning);
        var staleRequests = 0;
        await Click(() => { staleRequests++; return Task.CompletedTask; });
        Assert.AreEqual(0, staleRequests);
        CollectionAssert.AreEqual(new[] { true, false, true }, busyStates);
    }

    [DataTestMethod]
    [DataRow(CapsuleBackgroundMode.Transparent)]
    [DataRow(CapsuleBackgroundMode.SolidColor)]
    [DataRow(CapsuleBackgroundMode.FrostedGlass)]
    public void Bug110_ClosingOrCancellingLeavesTheOriginalMaterialIntact(CapsuleBackgroundMode mode)
    {
        var original = TaskbarExperienceSettings.Default with
        {
            CapsuleBackgroundMode = mode,
            CapsuleSolidColor = "#C33240",
            CapsuleSolidOpacityPercent = 57,
            CapsuleFrostedIntensityPercent = 81
        };
        var trial = new CapsuleMaterialTrial();
        trial.Begin(original);
        Assert.IsTrue(trial.IsActive);
        trial.Cancel();
        Assert.IsFalse(trial.TryKeep(original, out var result));
        Assert.AreEqual(original, result);
    }

    [TestMethod]
    public void Bug110_KeepChangesOnlyTheBackgroundOnceAndPreservesNewerEdits()
    {
        var trial = new CapsuleMaterialTrial();
        var original = TaskbarExperienceSettings.Default with { CapsuleBackgroundMode = CapsuleBackgroundMode.SolidColor };
        trial.Begin(original);
        var latest = original with { CapsuleAlbumOpacityPercent = 65, SpectrumVisible = !original.SpectrumVisible };
        Assert.IsTrue(trial.TryKeep(latest, out var applied));
        Assert.AreEqual(latest with { CapsuleBackgroundMode = CapsuleBackgroundMode.AlbumColor }, applied);
        Assert.IsFalse(trial.TryKeep(latest, out _));
        trial.Begin(applied);
        Assert.IsFalse(trial.IsActive);
        Assert.IsFalse(trial.TryKeep(applied, out var unchanged));
        Assert.AreEqual(applied, unchanged);
    }

    [TestMethod]
    public void Bug110_ChangingTheMaterialElsewhereInvalidatesTheTrial()
    {
        var trial = new CapsuleMaterialTrial();
        var original = TaskbarExperienceSettings.Default;
        var changed = original with { CapsuleBackgroundMode = CapsuleBackgroundMode.FrostedGlass };
        trial.Begin(original);
        Assert.IsFalse(trial.TryKeep(changed, out var result));
        Assert.AreEqual(changed, result);
        trial.Begin(original);
        trial.Observe(changed);
        Assert.IsFalse(trial.IsActive);
        Assert.IsFalse(trial.TryKeep(original, out _));
    }

    [TestMethod]
    public void Bug110_UpgradeCopyMatchesTheActionInAllLanguages()
    {
        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
        {
            string Label(string name)
            {
                var key = "Onboarding.PostUpdate." + name;
                string label = Translations.Get(key, language);
                Assert.AreNotEqual(key, label);
                Assert.IsFalse(label.Contains("歌词") || label.Contains("歌詞") || label.Contains("lyric", StringComparison.OrdinalIgnoreCase));
                return label;
            }
            StringAssert.Contains(Label("Body"), Label("KeepAlbumCapsule"));
            Assert.IsFalse(string.IsNullOrWhiteSpace(Label("SampleTitle")));
            Assert.AreNotEqual(Label("TryAlbumCapsule"), Label("CancelAlbumCapsule"));
            Assert.AreNotEqual(Label("ClosePreview"), Label("KeepAlbumCapsule"));
        }
    }
}
