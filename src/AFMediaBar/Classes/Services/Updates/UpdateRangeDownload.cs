using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using AFMediaBar.Classes.Models.Updates;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>
/// 大包传输偏慢时，从当前下载计划倒序补齐尾部。主连接始终可以继续读完整包。
/// Fetches the suffix of a slow transfer in reverse block order without replacing the primary stream.
/// </summary>
internal sealed class UpdateRangeDownload(HttpClient client, string url, long? declaredSize,
    HttpResponseMessage original, DownloadPacing pace, TimeSpan timeout, CancellationToken token,
    IReadOnlyList<UpdateDownloadSource>? plan = null) : IAsyncDisposable
{
    private const int MiB = 1024 * 1024;
    private const int Block = 4 * MiB;
    private const int MaxHelpers = 10;
    private const int MaxRoutes = 3;
    private sealed class Pending(long end, long offset, byte[] buffer)
    {
        internal readonly long End = end;
        internal readonly long Offset = offset;
        internal readonly byte[] Buffer = buffer;
        internal volatile int Read;
        internal Task<bool> Transfer = null!;
        internal Pending? Backup;
    }

    private readonly long _size = declaredSize.GetValueOrDefault();
    private readonly EntityTagHeaderValue? _tag = original.Headers.ETag is { IsWeak: false } strong ? strong : null;
    private bool _disabled = declaredSize is not (>= 24 * MiB and <= UpdatePackageDownloader.MaximumDownloadBytes) ||
        original.StatusCode != HttpStatusCode.OK || original.Content.Headers.ContentLength != declaredSize ||
        original.Content.Headers.ContentEncoding.Count != 0;
    private readonly List<Pending> _active = [];
    private readonly Stack<byte[]> _free = new();
    private readonly HashSet<long> _saved = [];
    private readonly Dictionary<long, int> _failures = [];
    private string[]? _routes;
    private int _nextRoute;
    private readonly double[] _rates = new double[MaxRoutes];
    private CancellationTokenSource? _stop;
    private Task? _tick;
    private Pending? _extra;
    private TimeSpan? _aloneSince;

    // More parallelism is useful only for large, resumable packages. Keep the
    // single-source, conservative path when no strong validator is available.
    private bool Resumable => _tag is not null && _size >= (MaxHelpers + 2) * Block;
    internal long CompletedBytes { get; private set; }
    internal long PrefixEnd => CompletedBytes == 0 ? long.MaxValue : _size - CompletedBytes;

    // Blocks are keyed by their exclusive end, always aligned to the end of
    // the package. Count only the part the primary stream hasn't covered.
    internal long ReceivedBytes(long prefix)
    {
        var total = prefix + CompletedBytes;
        foreach (long end in _saved)
            total += Math.Clamp(end - prefix, 0, Block);
        if (Resumable)
            foreach (var part in _active)
                total += Math.Max(0, part.Offset + part.Read - Math.Max(prefix, part.Offset));
        return total;
    }

    // A slow primary must not prevent finished ranges being saved or new work
    // being assigned. Use one outstanding read and a shared, low-frequency tick.
    internal async ValueTask<int> ReadAsync(Stream source, Memory<byte> buffer, CancellationTokenSource idle,
        FileStream file, long received, long began, Action report)
    {
        var read = source.ReadAsync(buffer, idle.Token);
        if (_disabled || !Resumable) return await read.ConfigureAwait(false);
        var pending = read.IsCompletedSuccessfully ? null : read.AsTask();
        while (pending is { IsCompleted: false } && !_disabled)
        {
            _tick ??= Task.Delay(150, token);
            if (await Task.WhenAny(pending, _tick).ConfigureAwait(false) == pending) break;
            _tick = null;
            token.ThrowIfCancellationRequested();
            await AdvanceAsync(file, received, Stopwatch.GetElapsedTime(began)).ConfigureAwait(false);
            report();
            if (received == PrefixEnd)
            {
                idle.Cancel();
                break;
            }
        }

        int count;
        try { count = pending is null ? read.Result : await pending.ConfigureAwait(false); }
        catch (Exception ex) when (_stop is not null && !token.IsCancellationRequested &&
            ex is OperationCanceledException or IOException or HttpRequestException)
        {
            count = 0;
        }

        // The original GET may time out or close after other connections have
        // already fetched most of the package. Finish only the outstanding gaps.
        while (count == 0 && received < PrefixEnd && _active.Count > 0)
        {
            await Task.Delay(150, token).ConfigureAwait(false);
            await AdvanceAsync(file, received, Stopwatch.GetElapsedTime(began)).ConfigureAwait(false);
            report();
        }
        token.ThrowIfCancellationRequested();
        if (count == 0 && _stop is not null && received != PrefixEnd) throw new EndOfStreamException();
        return (int)Math.Min(count, PrefixEnd - received);
    }

    // Only the primary writer touches the file. A completed block behind a
    // hole cannot shorten the primary stream until every later byte is present.
    internal async ValueTask AdvanceAsync(FileStream file, long received, TimeSpan elapsed)
    {
        if (_disabled && _active.Count == 0) return;
        var end = _size - CompletedBytes;
        for (int i = _active.Count - 1; i >= 0; --i)
        {
            var part = _active[i];
            // Only the winner can write or count this range. The other buffer
            // stays private until its reader has been canceled and joined.
            if (part.Backup is { } backup && (backup.Transfer.IsCompletedSuccessfully && backup.Transfer.Result ||
                part.Transfer.IsCompletedSuccessfully && !part.Transfer.Result))
            {
                _extra = part;
                part = _active[i] = backup;
            }
            if (!part.Transfer.IsCompleted) continue;
            var complete = await part.Transfer.ConfigureAwait(false);
            _active.RemoveAt(i);
            _free.Push(part.Buffer);
            if (received >= part.End) continue;
            if (!complete)
            {
                // Don't stop healthy workers because one range exhausted its retries.
                // Allow one more scheduling turn per hole, never spin on an unsupported server.
                if (!Resumable) _disabled = true;
                _failures[part.End] = _failures.GetValueOrDefault(part.End) + 1;
                continue;
            }
            var from = Math.Max(received, part.Offset);
            file.Position = from;
            await file.WriteAsync(part.Buffer.AsMemory((int)(from - part.Offset), (int)(part.End - from)), token)
                .ConfigureAwait(false);
            file.Position = received;
            _saved.Add(part.End);
        }
        while (end > received && _saved.Remove(end))
            end = Math.Max(received, end - Block);
        CompletedBytes = _size - end;

        if (_failures.Count >= 3 && CompletedBytes == 0 && _saved.Count == 0 &&
            !_active.Any(p => p.Read > 0)) _disabled = true;
        if (_disabled || end <= received) return;
        var seconds = elapsed.TotalSeconds;
        var large = Resumable;
        if (seconds < (large ? 0.5 : 1)) return;
        // On a fast connection the original GET stays alone. Once the split
        // transfer starts, keep workers busy through the last partial block.
        if ((!large || _stop is null) && ReceivedBytes(received) * 46d >= _size * seconds) return;
        int limit = large ? Math.Min(MaxHelpers, 4 + (int)(seconds * 2)) : Math.Min(3, (int)seconds);
        for (; _active.Count < limit && end - received >= (large ? 1 : 2 * Block); end -= Block)
        {
            if (_saved.Contains(end) || _failures.GetValueOrDefault(end) >= 2 || IsPending(end)) continue;
            _stop ??= CancellationTokenSource.CreateLinkedTokenSource(token);
            if (!_free.TryPop(out var buffer)) buffer = GC.AllocateUninitializedArray<byte>(Block);
            _routes ??= plan is null || _tag is null ? [url] :
                [url, .. plan.Where(s => s.IsAccelerated && s.Url != url).Take(MaxRoutes - 1).Select(s => s.Url)];
            var part = new Pending(end, Math.Max(end - Block, received), buffer);
            int first = _nextRoute++;
            if (large && first >= _routes.Length) first = FastestRoute();
            part.Transfer = GetBlockAsync(part, first, _stop.Token);
            _active.Add(part);
        }
        if (large) HelpLastBlock(received, elapsed);
    }

    private void HelpLastBlock(long received, TimeSpan elapsed)
    {
        // At most one extra request per package. Borrow an idle buffer only
        // when a single straggler holds up the final 2 MiB or less.
        if (_extra is not null) return;
        if (_active.Count != 1 || _active[0].End != _size - CompletedBytes ||
            _size - ReceivedBytes(received) > 2 * MiB)
        {
            _aloneSince = null;
            return;
        }
        _aloneSince ??= elapsed;
        var last = _active[0];
        int read = last.Read;
        if (elapsed - _aloneSince < TimeSpan.FromSeconds(1.5) || last.Transfer.IsCompleted ||
            received >= last.End || last.Offset + read >= last.End || !_free.TryPop(out var buffer)) return;

        // Read publishes an immutable prefix. The matching strong ETag lets
        // the second connection start precisely where those bytes end.
        long offset = Math.Max(last.Offset, received);
        int copied = (int)Math.Max(0, last.Offset + read - offset);
        last.Buffer.AsSpan((int)(offset - last.Offset), copied).CopyTo(buffer);
        _extra = last.Backup = new Pending(last.End, offset, buffer) { Read = copied };
        _extra.Transfer = GetBlockAsync(_extra, FastestRoute(), _stop!.Token, attempts: 1);
    }

    private bool IsPending(long end)
    {
        foreach (var part in _active)
            if (part.End == end) return true;
        return false;
    }

    // Measurements live for one download only. Include connection setup so
    // that a quick response header followed by a long wait can't win.
    private int FastestRoute()
    {
        int best = 0;
        for (int i = 1; i < _routes!.Length; i++)
            if (Volatile.Read(ref _rates[i]) > Volatile.Read(ref _rates[best])) best = i;
        return best;
    }

    private async Task<bool> GetBlockAsync(Pending part, int first, CancellationToken stop, int attempts = 3)
    {
        var routes = _routes!;
        int length = (int)(part.End - part.Offset);
        int read = part.Read;
        // With three sources, try the measured winner next, then the remaining URL.
        int step = 1;
        for (var attempt = 0; attempt < attempts && !stop.IsCancellationRequested; attempt++)
        {
            if (Resumable && attempt == 1 && routes.Length == 3 && (first + 2) % 3 == FastestRoute())
                step = 2;
            var route = (first + attempt * step) % routes.Length;
            var started = Stopwatch.GetTimestamp();
            try
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                using var request = new HttpRequestMessage(HttpMethod.Get, routes[route]);
                request.Headers.Range = new RangeHeaderValue(part.Offset + read, part.End - 1);
                if (_tag is not null) request.Headers.IfRange = new RangeConditionHeaderValue(_tag);
                idle.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(6500, timeout.TotalMilliseconds)));
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token)
                    .ConfigureAwait(false);
                var headers = response.Content.Headers;
                if (response.StatusCode != HttpStatusCode.PartialContent || headers.ContentLength != length - read ||
                    headers.ContentEncoding.Count != 0 || headers.ContentRange is not { } range ||
                    !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
                    range.From != part.Offset + read || range.To != part.End - 1 || range.Length != _size ||
                    (_tag is not null && !_tag.Equals(response.Headers.ETag)))
                {
                    Volatile.Write(ref _rates[route], 0d);
                    if (routes.Length == 1) return false;
                    continue;
                }
                await using var body = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                var start = Stopwatch.GetTimestamp();
                var initial = read;
                while (read < length)
                {
                    int batch = pace.ReadSize(Math.Min(length - read, 64 * 1024));
                    idle.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(4500, timeout.TotalMilliseconds)));
                    int n = await body.ReadAsync(part.Buffer.AsMemory(read, batch), idle.Token).ConfigureAwait(false);
                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                    if (n == 0) throw new EndOfStreamException();
                    read += n;
                    part.Read = read;
                    int transferred = read - initial;
                    if (Resumable && ((transferred >= MiB && transferred - n < MiB) || read == length))
                        Volatile.Write(ref _rates[route], transferred / Math.Max(0.01, Stopwatch.GetElapsedTime(started).TotalSeconds));
                    await pace.YieldAsync(n, stop).ConfigureAwait(false);
                    var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
                    if (Resumable && seconds > 5 && transferred < seconds * 128 * 1024)
                        break;
                }
                if (read == length) return true;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
            {
                if (_tag is null) read = 0;
            }
            Volatile.Write(ref _rates[route], 0d);
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop is null) return;
        using var stop = _stop;
        stop.Cancel();
        foreach (var part in _active) await part.Transfer.ConfigureAwait(false);
        if (_extra is not null) await _extra.Transfer.ConfigureAwait(false);
    }
}
