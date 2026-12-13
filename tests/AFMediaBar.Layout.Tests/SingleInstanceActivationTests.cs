using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class SingleInstanceActivationTests
{
    [TestMethod]
    public async Task ConcurrentBackgroundLaunchesClaimOneHostAndReleaseItOnExit()
    {
        var name = $"Melos.Tests.{Guid.NewGuid():N}";
        var claims = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => SingleInstanceActivation.StartOrNotify(name, false))));
        try
        {
            Assert.AreEqual(1, claims.Count(claim => claim is not null));
        }
        finally
        {
            foreach (var claim in claims)
                claim?.Dispose();
        }

        using var next = SingleInstanceActivation.StartOrNotify(name, false);
        Assert.IsNotNull(next);
    }

    [TestMethod]
    public async Task ManualActivationSurvivesColdStartupAndBackgroundLaunchesStayQuiet()
    {
        var name = $"Melos.Tests.{Guid.NewGuid():N}";
        using var host = SingleInstanceActivation.StartOrNotify(name, false);
        Assert.IsNotNull(host);
        using var notifications = new SemaphoreSlim(0);
        Assert.IsNull(SingleInstanceActivation.StartOrNotify(name, true));
        host.Listen(() => notifications.Release());
        Assert.IsTrue(await notifications.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.IsNull(SingleInstanceActivation.StartOrNotify(name, false));
        Assert.IsFalse(await notifications.WaitAsync(TimeSpan.FromMilliseconds(150)));
        Assert.IsNull(SingleInstanceActivation.StartOrNotify(name, true));
        Assert.IsTrue(await notifications.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task Bug148_LocalRelaunchTargetsTheHostWithoutOpeningSettingsAndReleasesItsSignal()
    {
        var name = $"Melos.Tests.{Guid.NewGuid():N}";
        var signal = SingleInstanceActivation.UpdateExitName(Environment.ProcessId);
        using var requests = new SemaphoreSlim(0);
        int activations = 0;
        using (var host = SingleInstanceActivation.StartOrNotify(name, false))
        {
            Assert.IsNotNull(host);
            host.Listen(() => Interlocked.Increment(ref activations), () => requests.Release());
            using var request = EventWaitHandle.OpenExisting(signal);
            // A locked settings file may veto the first attempt. A later retry must still reach the host.
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                request.Set();
                Assert.IsTrue(await requests.WaitAsync(TimeSpan.FromSeconds(3)));
            }
            Assert.AreEqual(0, Volatile.Read(ref activations));
        }
        Assert.IsFalse(EventWaitHandle.TryOpenExisting(signal, out var leaked));
        leaked?.Dispose();
    }
}
