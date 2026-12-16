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
    private const int MaxHelpers = 3;
    private sealed record Pending(long Offset, byte[] Buffer, Task<int> Transfer);
    private readonly long _size = declaredSize.GetValueOrDefault();
    private readonly EntityTagHeaderValue? _tag = original.Headers.ETag is { IsWeak: false } strong ? strong : null;
    private bool _disabled = declaredSize is not (>= 24 * MiB and <= UpdatePackageDownloader.MaximumDownloadBytes) ||
        original.StatusCode != HttpStatusCode.OK || original.Content.Headers.ContentLength != declaredSize ||
        original.Content.Headers.ContentEncoding.Count != 0;
    private readonly List<Pending> _active = [];
    private readonly Stack<byte[]> _free = new();
    private readonly HashSet<long> _saved = [];
    private string[]? _routes;
    private int _nextRoute;
    private CancellationTokenSource? _stop;

    internal long CompletedBytes { get; private set; }
    internal long PrefixEnd => CompletedBytes == 0 ? long.MaxValue : _size - CompletedBytes;

    // Count disjoint, finished ranges while an earlier request is outstanding.
    // Overlap with the primary stream must never count twice.
    internal long ReceivedBytes(long prefix)
    {
        var total = prefix + CompletedBytes;
        foreach (long offset in _saved)
            total += Math.Clamp(offset + Block - prefix, 0, Block);
        return total;
    }

    // Only the primary writer touches the file. An ignored, truncated or late range
    // contributes neither bytes nor progress. The original connection covers it.
    internal async ValueTask AdvanceAsync(FileStream file, long received, TimeSpan elapsed)
    {
        if (_disabled && _active.Count == 0) return;
        var end = _size - CompletedBytes;
        for (int i = _active.Count - 1; i >= 0; --i)
        {
            var part = _active[i];
            if (!part.Transfer.IsCompleted) continue;
            var count = await part.Transfer.ConfigureAwait(false);
            _active.RemoveAt(i);
            _free.Push(part.Buffer);
            if (count != Block)
            {
                _disabled = true;
                continue;
            }
            if (received > part.Offset) continue;
            file.Position = part.Offset;
            await file.WriteAsync(part.Buffer, token).ConfigureAwait(false);
            file.Position = received;
            _saved.Add(part.Offset);
        }
        // A completed block behind a hole cannot shorten the primary stream.
        // If the primary reaches it first it simply overwrites that block.
        while (end - Block >= received && _saved.Remove(end - Block))
        {
            end -= Block;
            CompletedBytes += Block;
        }

        // Add capacity gradually, and stop assigning work once the aggregate
        // rate allows 14 s for startup, verification and jitter.
        if (_disabled || elapsed.TotalSeconds < 1 || end - received < 2 * Block ||
            ReceivedBytes(received) * 46d >= _size * elapsed.TotalSeconds) return;
        int limit = Math.Min(MaxHelpers, (int)elapsed.TotalSeconds);
        for (long offset = end - Block; _active.Count < limit && offset >= received + Block; offset -= Block)
        {
            if (_saved.Contains(offset) || IsPending(offset)) continue;
            _stop ??= CancellationTokenSource.CreateLinkedTokenSource(token);
            if (!_free.TryPop(out var buffer)) buffer = GC.AllocateUninitializedArray<byte>(Block);
            // Cross-host retries require the same strong validator, exact range
            // and manifest length. No network address comes from local history.
            _routes ??= plan is null || _tag is null ? [url] :
                [url, .. plan.Where(s => s.IsAccelerated && s.Url != url).Take(2).Select(s => s.Url)];
            _active.Add(new Pending(offset, buffer, GetBlockAsync(offset, buffer, _nextRoute++, _stop.Token)));
        }
    }

    private bool IsPending(long offset)
    {
        foreach (var part in _active)
            if (part.Offset == offset) return true;
        return false;
    }

    private async Task<int> GetBlockAsync(long offset, byte[] buffer, int first, CancellationToken stop)
    {
        var routes = _routes!;
        int read = 0;
        for (var attempt = 0; attempt < 3 && !stop.IsCancellationRequested; attempt++)
        {
            try
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                using var request = new HttpRequestMessage(HttpMethod.Get, routes[(first + attempt) % routes.Length]);
                request.Headers.Range = new RangeHeaderValue(offset + read, offset + Block - 1);
                if (_tag is not null) request.Headers.IfRange = new RangeConditionHeaderValue(_tag);
                idle.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(4000, timeout.TotalMilliseconds)));
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token)
                    .ConfigureAwait(false);
                var headers = response.Content.Headers;
                if (response.StatusCode != HttpStatusCode.PartialContent || headers.ContentLength != Block - read ||
                    headers.ContentEncoding.Count != 0 || headers.ContentRange is not { } range ||
                    !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
                    range.From != offset + read || range.To != offset + Block - 1 || range.Length != _size ||
                    (_tag is not null && !_tag.Equals(response.Headers.ETag)))
                {
                    if (routes.Length == 1) return 0;
                    continue;
                }
                await using var body = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                while (read < Block)
                {
                    int batch = pace.ReadSize(Math.Min(Block - read, 64 * 1024));
                    idle.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(2200, timeout.TotalMilliseconds)));
                    int n = await body.ReadAsync(buffer.AsMemory(read, batch), idle.Token).ConfigureAwait(false);
                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                    if (n == 0) throw new EndOfStreamException();
                    read += n;
                    await pace.YieldAsync(n, stop).ConfigureAwait(false);
                }
                return read;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
            {
                if (_tag is null) read = 0;
            }
        }
        return 0;
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop is null) return;
        using var stop = _stop;
        stop.Cancel();
        foreach (var part in _active) await part.Transfer.ConfigureAwait(false);
    }
}
