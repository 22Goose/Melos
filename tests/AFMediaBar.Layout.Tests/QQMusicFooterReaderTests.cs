using System.Diagnostics;
using System.Windows.Interop;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class QQMusicFooterReaderTests
{
    [TestMethod]
    public async Task Bug526_HungProviderTimesOutWithoutASecondWalkOrLateResult()
    {
        var reader = new QQMusicFooterReader();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        int Read(Func<bool> current)
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            completed.SetResult(current());
            return 99;
        }

        try
        {
            var blocked = reader.ReadAsync(Read, () => true, TimeSpan.FromMilliseconds(300));
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(2)));
            await Assert.ThrowsExceptionAsync<TimeoutException>(() => blocked);
            await Assert.ThrowsExceptionAsync<TimeoutException>(() => reader.ReadAsync(Read, () => true, TimeSpan.FromSeconds(1)));
            Assert.AreEqual(1, calls);
        }
        finally { release.Set(); }
        Assert.IsFalse(await completed.Task.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [TestMethod]
    public async Task Bug526_ChangedSelectionCannotPublishAndNextLookupStillWorks()
    {
        var reader = new QQMusicFooterReader();
        var selected = true;
        var budget = TimeSpan.FromSeconds(2);
        Assert.IsNull(await reader.ReadAsync<int?>(_ => { selected = false; return 99; }, () => selected, budget));
        Assert.AreEqual(7, await reader.ReadAsync(_ => 7, () => true, budget));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle handle, uint milliseconds);

    [TestMethod]
    public void Bug526_RealWindowThatDoesNotPumpMessagesIsRejected()
    {
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        nint handle = 0;
        var thread = new Thread(() =>
        {
            using var window = new HwndSource(new HwndSourceParameters("QQ footer reader test") { WindowStyle = 0 });
            handle = window.Handle;
            ready.Set();
            // A managed STA wait pumps sent messages, so block the test HWND in a native wait.
            WaitForSingleObject(release.WaitHandle.SafeWaitHandle, 5000);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(3)));
            Assert.AreNotEqual(nint.Zero, handle);
            Assert.IsFalse(QQMusicFooterReader.Responsive(handle, -1));
            var watch = Stopwatch.StartNew();
            Assert.IsFalse(QQMusicFooterReader.Responsive(handle, Environment.ProcessId));
            Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(2));
        }
        finally
        {
            release.Set();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(3)));
        }
    }

    [TestMethod]
    public void Bug526_OnlyTheWideBottomDockAndItsRowRemainEligible()
    {
        static bool Eligible(double width, double height, double y) =>
            QQMusicProgress.CanContainFooter(new System.Windows.Rect(0, y, width, height), 2031, 1890, 1496);
        Assert.IsTrue(Eligible(1890, 1496, 2031));
        Assert.IsTrue(Eligible(1463, 135, 3371));
        Assert.IsTrue(Eligible(523, 63, 3443));
        Assert.IsFalse(Eligible(406, 1496, 2031));
        Assert.IsFalse(Eligible(1463, 1186, 2164));
        Assert.IsFalse(Eligible(1445, 5, 3371));
        Assert.IsFalse(Eligible(1484, 133, 2031));
        Assert.IsTrue(QQMusicProgress.CanContainFooter(new(-1080, -95, 400, 45), -850, 1200, 820));
    }

    [TestMethod]
    public void Bug526_QqLookupDoesNotEnumerateTheWholePlayerOrWalkOnPassiveTicks()
    {
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Classes/Services/Media"));
        var seek = File.ReadAllText(Path.Combine(dir, "QQMusicProgress.cs"));
        var service = File.ReadAllText(Path.Combine(dir, "MediaSessionService.cs"));
        Assert.IsFalse(seek.Contains("TreeScope.Descendants", StringComparison.Ordinal));
        Assert.IsFalse(service.Contains("PrewarmBarCache(toPublish", StringComparison.Ordinal));
        StringAssert.Contains(service, "if (!SameQQTrack()) return SeekDispatchResult.Failed");
    }
}
