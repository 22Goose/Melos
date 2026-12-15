using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public class FirstRunPlayerScanTests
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
    [DataRow(LocalizationLanguage.SimplifiedChinese)]
    [DataRow(LocalizationLanguage.TraditionalChinese)]
    [DataRow(LocalizationLanguage.English)]
    public void Bug484_WelcomeKeepsPlayerHelpWithoutTheRetiredUpgradePitch(LocalizationLanguage language)
    {
        const string welcome = "Onboarding.FirstRun.CardGestures";
        const string promotion = "Onboarding.PostUpdate.Headline";
        Assert.AreNotEqual(welcome, Translations.Get(welcome, language));
        Assert.AreEqual(promotion, Translations.Get(promotion, language));
    }
}
