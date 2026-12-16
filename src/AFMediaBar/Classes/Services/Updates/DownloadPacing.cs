using System.Diagnostics;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>仅全屏时限制更新包的读取速度。/ Paces installer reads only while another app is full screen.</summary>
internal sealed class DownloadPacing(Func<bool>? isFullscreen)
{
    // A 118 MiB package needs about 40 seconds at this rate, with room for
    // connection setup and retries in a one-minute download.
    internal const int BytesPerSecond = 3 * 1024 * 1024;
    private readonly Lock _gate = new();
    private long _checkedAt;
    private bool _limited;
    private long _started;
    private int _bytes;

    internal int ReadSize(int bufferSize)
    {
        if (isFullscreen is null) return bufferSize;
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            if (_checkedAt == 0 || Stopwatch.GetElapsedTime(_checkedAt, now).TotalSeconds >= 1)
            {
                _checkedAt = now;
                _limited = isFullscreen();
                _started = now;
                _bytes = 0;
            }
            return _limited ? Math.Min(bufferSize, 64 * 1024) : bufferSize;
        }
    }

    internal Task YieldAsync(int count, CancellationToken token)
    {
        lock (_gate)
        {
            if (!_limited) return Task.CompletedTask;
            _bytes += count;
            var delay = TimeSpan.FromSeconds((double)_bytes / BytesPerSecond) - Stopwatch.GetElapsedTime(_started);
            return delay.TotalMilliseconds >= 10 ? Task.Delay(delay, token) : Task.CompletedTask;
        }
    }
}
