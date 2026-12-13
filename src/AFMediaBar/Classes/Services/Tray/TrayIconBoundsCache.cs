using System.Diagnostics;
using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 托盘位置缓存。查询时释放锁，防止慢速 Shell 访问拖住界面或鼠标钩子。
/// Cache tray positions without holding the lock across a Shell call.
/// </summary>
internal sealed class TrayIconBoundsCache(Func<TrayIconBounds?> read)
{
    private const long PositiveTtlMs = 2_500;
    private const long NegativeTtlMs = 1_000;
    private readonly object _gate = new();
    private long _version;
    private long _expires;
    private TrayIconBounds? _cached;
    private int _readPending;

    // A busy cache is a miss. Never make WH_MOUSE_LL wait for another thread, even to check TTL.
    internal bool TryGetCached(out TrayIconBounds? bounds, out long version)
    {
        version = 0;
        bounds = null;
        if (!Monitor.TryEnter(_gate)) return true;
        try
        {
            version = _version;
            if (Environment.TickCount64 >= _expires) return false;
            bounds = _cached;
            return true;
        }
        finally { Monitor.Exit(_gate); }
    }

    internal bool IsCurrent(long version) => Volatile.Read(ref _version) == version;
    internal bool ReadPending => Volatile.Read(ref _readPending) != 0;

    internal long Invalidate()
    {
        lock (_gate)
        {
            _expires = 0;
            _cached = null;
            return ++_version;
        }
    }

    // 菜单等待有时限。原生查询无法取消，返回前不再堆积新的后台查询。
    // Only bound the menu wait. A stuck native call must not spawn more background reads.
    internal Task<TrayIconBounds?> ReadForMenuAsync() =>
        ReadAsync(Invalidate(), Environment.TickCount64 + 120, menu: true);

    internal async Task<TrayIconBounds?> ReadAsync(long version, long deadline, bool menu = false)
    {
        if (Interlocked.Exchange(ref _readPending, 1) != 0) return null;
        var work = Task.Run(() =>
        {
            try { return Environment.TickCount64 < deadline && IsCurrent(version) ? read() : null; }
            catch (Exception e)
            {
                Debug.WriteLine($"[Tray] Bounds unavailable: {e.Message}");
                return null;
            }
            finally { Volatile.Write(ref _readPending, 0); }
        });
        TrayIconBounds? result;
        var budget = TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64));
        try { result = await work.WaitAsync(budget).ConfigureAwait(ConfigureAwaitOptions.ForceYielding); }
        catch (TimeoutException) { return null; }

        lock (_gate)
        {
            if (version != _version || Environment.TickCount64 >= deadline || (menu && !result.HasValue)) return null;
            // Discard overlapping reads started before this fresh placement.
            // 新菜单已定位，忽略仍在途的旧位置。
            if (menu) ++_version;
            _expires = Environment.TickCount64 + (result.HasValue ? PositiveTtlMs : NegativeTtlMs);
            return _cached = result;
        }
    }
}
