using System.Windows.Threading;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class PlayerPresenceProbeTests
{
    [STATestMethod]
    public void Bug606_StalledAudioDoesNotDelayInputOrQueueRepeatedScans()
    {
        var ui = Dispatcher.CurrentDispatcher;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var ready = new TaskCompletionSource<bool>();
        int calls = 0, notifications = 0;
        using var probe = new PlayerPresenceProbe<string[]>(ui, () =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(4));
            return ["cloudmusic"];
        });
        void Refresh()
        {
            notifications++;
            ready.TrySetResult(ui.CheckAccess());
        }
        try
        {
            for (int i = 0; i < 30; i++) Assert.IsNull(probe.Read(Refresh));
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(1)));
            var input = ui.InvokeAsync(() => !ready.Task.IsCompleted, DispatcherPriority.Input);
            Assert.IsTrue(TestTrayDocking.Pump(input.Task));
            Assert.AreEqual(1, calls);
        }
        finally { release.Set(); }
        Assert.IsTrue(TestTrayDocking.Pump(ready.Task));
        Assert.AreEqual(1, notifications);
        Assert.AreEqual("cloudmusic", probe.Read(Refresh)?.Single());
        Assert.AreEqual(1, calls);
    }

    [STATestMethod]
    public void Bug606_ExpiredOrRetiredScanCannotPublishLate()
    {
        var ui = Dispatcher.CurrentDispatcher;
        using var release = new ManualResetEventSlim();
        var complete = new TaskCompletionSource<bool>();
        int calls = 0, notifications = 0;
        using var probe = new PlayerPresenceProbe<string[]>(ui, () =>
        {
            Interlocked.Increment(ref calls);
            release.Wait(TimeSpan.FromSeconds(4));
            complete.TrySetResult(true);
            return ["cloudmusic"];
        }, TimeSpan.FromMilliseconds(15));
        Assert.IsNull(probe.Read(() => notifications++));
        Thread.Sleep(40);
        release.Set();
        Assert.IsTrue(TestTrayDocking.Pump(complete.Task));
        Assert.IsTrue(TestTrayDocking.Pump(ui.InvokeAsync(() => true, DispatcherPriority.ApplicationIdle).Task));
        Assert.IsNull(probe.Read(() => notifications++));
        probe.Dispose();
        Assert.IsNull(probe.Read(null));
        Assert.AreEqual(0, notifications);
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public void Bug606_DispatcherCallersUseOnlyTheNonBlockingProbes()
    {
        var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Classes/Services/Media");
        var sessions = System.IO.File.ReadAllText(System.IO.Path.Combine(folder, "MediaSessionService.cs"));
        var selection = System.IO.File.ReadAllText(System.IO.Path.Combine(folder, "MediaSessionSelectionService.cs"));
        StringAssert.Contains(sessions, "_diagnosticProbe.Read(titlesReady)?.Evaluate(");
        StringAssert.Contains(sessions, "OnAudioPresenceReady() => ScheduleSessionsRefresh(refreshArtwork: false)");
        StringAssert.Contains(selection, "_audioProbe.Read(OnAudioPresenceReady)");
        Assert.IsFalse(sessions.Contains(".Diagnose(", StringComparison.Ordinal));
        Assert.IsFalse(selection.Contains(".GetActiveAudioProcessNames()", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Bug606_DiagnosticUsesCurrentSessionAfterSwitch()
    {
        var presence = new RunningPlayerDiagnosticService.Presence(["AIMP"], ["AIMP"], false);
        Assert.AreEqual(1, presence.Evaluate([], [], SmtcSourceFilterSettings.Default, []).Count);
        Assert.AreEqual(0, presence.Evaluate(["AIMP"], [], SmtcSourceFilterSettings.Default, []).Count);
    }
}
