using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AFMediaBar.Classes.Services;

// Windows UI Automation can block inside a single provider call. Only the
// read-only walk runs on the worker. Never let it publish, click or retry.
internal sealed class QQMusicFooterReader
{
    private int _reading;
    internal bool IsBusy => Volatile.Read(ref _reading) != 0;

    internal async Task<T> ReadAsync<T>(Func<Func<bool>, T> read, Func<bool> current, TimeSpan budget)
    {
        if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0)
            throw new TimeoutException("footer reader busy");

        var started = Stopwatch.GetTimestamp();
        var expired = 0;
        bool InTime() => Volatile.Read(ref expired) == 0 && Stopwatch.GetElapsedTime(started) < budget;
        bool Continue() => InTime() && current();

        // A caller timing out must not free the slot while TXGui is still
        // servicing that call. The worker always releases its own slot.
        var work = Task.Run(() =>
        {
            try
            {
                if (!Continue()) return default;
                return read(Continue);
            }
            finally { Volatile.Write(ref _reading, 0); }
        });

        try
        {
            var value = await work.WaitAsync(budget).ConfigureAwait(false);
            if (!InTime()) throw new TimeoutException("footer lookup expired");
            return current() ? value! : default!;
        }
        catch (TimeoutException)
        {
            Volatile.Write(ref expired, 1);
            _ = work.ContinueWith(t => _ = t.Exception,
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    // WM_NULL is harmless. Abort on timeout or if the receiving window exits.
    internal static bool Responsive(nint window, int pid) =>
        BackgroundPlayerWindow.Owns(window, pid) &&
        SendMessageTimeoutW(window, 0, 0, 0, 0x2 | 0x20, 120, out _) != 0 &&
        BackgroundPlayerWindow.Owns(window, pid);

    [DllImport("user32.dll")]
    private static extern nint SendMessageTimeoutW(nint window, uint message, nint word, nint point,
        uint flags, uint timeout, out nint result);
}
