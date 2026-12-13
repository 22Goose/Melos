using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 共享输入队列中的设置窗口激活和迟到结果保护。
/// Settings activation in a shared input queue and rejection of stale replies.
/// </summary>
[TestClass]
public sealed class SettingsActivationGuardTests
{
    [TestMethod]
    public void Bug321_TheActiveWindowAndItsFocusedChildCanBelongToDifferentProcesses()
    {
        var app = new SettingsActivationGuard.Target(1, 1, Environment.ProcessId);
        var child = new SettingsActivationGuard.Target(2, 2, Environment.ProcessId + 1);
        var input = new SettingsActivationGuard(app, child, 3);
        Assert.IsFalse(default(SettingsActivationGuard.Target).Foreign);
        Assert.IsFalse(input.Active.Foreign);
        Assert.IsTrue(input.Focus.Foreign);
        Assert.AreNotEqual(input, input with { Active = child });
        Assert.AreNotEqual(input, input with { Focus = child with { ProcessId = child.ProcessId + 1 } });
        Assert.AreNotEqual(input, input with { Focus = child with { ThreadId = 9 } });
        Assert.AreNotEqual(input, input with { Foreground = 4 });
    }

    [TestMethod]
    public void Bug321_ExitConfirmationRequiresSuccessfulForegroundActivation()
    {
        Assert.AreEqual(SettingsActivation.Inactive, SettingsActivationGuard.AfterActivation(false, true, 8, 8));
        Assert.AreEqual(SettingsActivation.Inactive, SettingsActivationGuard.AfterActivation(true, true, 0, 0));
        Assert.AreEqual(SettingsActivation.Local, SettingsActivationGuard.AfterActivation(true, false, 8, 8));
        Assert.AreEqual(SettingsActivation.Local, SettingsActivationGuard.AfterActivation(true, true, 8, 9));
        Assert.AreEqual(SettingsActivation.Foreground, SettingsActivationGuard.AfterActivation(true, true, 8, 8));
    }

    [TestMethod]
    public async Task Bug321_ResponsivePeerDoesNotWaitForARetry()
    {
        int attempts = 0;
        Assert.IsTrue(await SettingsActivationGuard.CanActivateAsync(() => true, () => ++attempts == 1));
        Assert.AreEqual(1, attempts);
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Bug321_TransientDelayCanRecoverButAPermanentHangOnlyGetsOneRetry(bool recovers)
    {
        int attempts = 0;
        bool result = await SettingsActivationGuard.CanActivateAsync(() => true, () => ++attempts == 2 && recovers);
        Assert.AreEqual(recovers, result);
        Assert.AreEqual(2, attempts);
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public async Task Bug321_AChangedRequestCannotTakeFocusAtAnyAttempt(int cancelAtAttempt)
    {
        int attempts = 0;
        bool result = await SettingsActivationGuard.CanActivateAsync(
            () => attempts < cancelAtAttempt,
            () => ++attempts == cancelAtAttempt);
        Assert.IsFalse(result);
        Assert.AreEqual(cancelAtAttempt, attempts);
    }

    [TestMethod]
    public async Task Bug321_AnOldPositiveReplyCannotActivateTheWindow()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = SettingsActivationGuard.CanActivateAsync(() => true, () =>
        {
            release.Task.Wait(TimeSpan.FromSeconds(3));
            return true;
        });
        try
        {
            Assert.IsFalse(task.IsCompleted, "A responsiveness probe must not block the caller.");
            await Task.Delay(550);
        }
        finally { release.SetResult(); }
        Assert.IsFalse(await task);
    }
}
