using System.Reflection;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Audio;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>音频两路读取的超时隔离。 / Independent deadlines for endpoint and mixer reads.</summary>
[TestClass]
public sealed class AudioRefreshTests
{
    private static readonly IReadOnlyList<AudioDeviceOption> Devices = [new("speaker", "speaker", "Speaker", true)];

    [TestMethod]
    public async Task Bug692_VolumeAppearsBeforeHungDeviceListAndLateDevicesCannotOverwriteIt()
    {
        var slow = new TaskCompletionSource<IReadOnlyList<AudioDeviceOption>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = 0;
        AudioReadPart? failed = null;
        var refresh = AudioRefresh.RunAsync(() => slow.Task, _ => 35, _ => applied++,
            value => ready.SetResult(value), part => failed = part, limit: TimeSpan.FromMilliseconds(500));
        Assert.AreEqual(35, await ready.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.IsFalse(refresh.IsCompleted);
        await refresh;
        Assert.AreEqual(AudioReadPart.Devices, failed);
        slow.SetResult(Devices);
        Assert.AreEqual(0, applied);
    }

    [TestMethod]
    public async Task Bug692_MixerTimeoutCancelsTheScanAndKeepsDeviceSelection()
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AudioReadPart? failed = null;
        IReadOnlyList<AudioDeviceOption>? selected = null;
        var refresh = AudioRefresh.RunAsync(() => Task.FromResult(Devices), token =>
        {
            try
            {
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
                token.ThrowIfCancellationRequested();
                return 21;
            }
            finally { stopped.TrySetResult(); }
        }, value => selected = value, _ => Assert.Fail(), part => failed = part, limit: TimeSpan.FromMilliseconds(500));
        Assert.AreSame(Devices, selected);
        await refresh;
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.AreEqual(AudioReadPart.Volume, failed);
    }

    [TestMethod]
    public async Task Bug692_ClosingSuppressesBothResultsAndFailureNotices()
    {
        using var lifetime = new CancellationTokenSource();
        var slow = new TaskCompletionSource<IReadOnlyList<AudioDeviceOption>>();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var refresh = AudioRefresh.RunAsync(() => slow.Task, _ => release.Task.GetAwaiter().GetResult(),
            _ => calls++, _ => calls++, _ => calls++, lifetime.Token);
        lifetime.Cancel();
        release.SetResult(3);
        slow.SetResult(Devices);
        await refresh;
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public async Task Bug692_BothEndpointsCanRecoverAfterIndependentFailures()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<AudioReadPart>();
        await AudioRefresh.RunAsync<int>(() => throw new UnauthorizedAccessException(), _ => throw new TimeoutException(),
            _ => Assert.Fail(), _ => Assert.Fail(), failures.Add);
        CollectionAssert.AreEquivalent(new[] { AudioReadPart.Devices, AudioReadPart.Volume }, failures.ToArray());
        var count = 0;
        await AudioRefresh.RunAsync(() => Task.FromResult(Devices), _ => 45,
            _ => Interlocked.Increment(ref count), _ => Interlocked.Increment(ref count), _ => Assert.Fail());
        Assert.AreEqual(2, count);
    }

    [TestMethod]
    public async Task Bug692_PartialListRequiresAnActualDefaultAndNeverReplacesCompleteResults()
    {
        var slow = new TaskCompletionSource<IReadOnlyList<AudioDeviceOption>>();
        const string id = "MMDEVAPI#speaker#interface";
        var fallback = await AudioDeviceService.ReadForDisplayAsync(slow.Task, () => Task.FromResult<string?>(id), TimeSpan.Zero);
        Assert.AreEqual(1, fallback.Count);
        Assert.AreEqual(id, fallback[0].Id);
        Assert.IsTrue(fallback[0].IsDefault);
        await Assert.ThrowsExceptionAsync<TimeoutException>(() =>
            AudioDeviceService.ReadForDisplayAsync(slow.Task, () => Task.FromResult<string?>(null), TimeSpan.Zero));
        slow.SetResult(Devices);
        Assert.AreSame(Devices, await AudioDeviceService.ReadForDisplayAsync(slow.Task, () => throw new Exception(), TimeSpan.Zero));
    }

    [TestMethod]
    public async Task Bug692_BlockedNativeSessionScanCannotAccumulateUnboundedWaiters()
    {
        var service = new ApplicationVolumeService(null!, null!, null!);
        var gate = typeof(ApplicationVolumeService).GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        using var release = new ManualResetEventSlim();
        var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = Task.Run(() =>
        {
            lock (gate)
            {
                busy.SetResult();
                release.Wait(TimeSpan.FromSeconds(6));
            }
        });
        try
        {
            await busy.Task;
            await Assert.ThrowsExceptionAsync<TimeoutException>(() => Task.Run(() => service.GetApplications(null, null)));
            Assert.IsFalse(holder.IsCompleted);
        }
        finally
        {
            release.Set();
            await holder;
        }
    }
}
