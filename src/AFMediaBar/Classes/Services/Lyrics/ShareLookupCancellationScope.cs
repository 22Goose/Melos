namespace AFMediaBar.Classes.Services.Lyrics;

/// <summary>
/// 管理页面级单曲分享取词的取消令牌生命周期：重复触发时自动取消并释放前一次请求，页面卸载时确定性清理。
/// Manages the cancellation-token lifetime for page-scoped share-link lyric lookups: cancels and disposes any
/// in-flight request on re-trigger, and deterministically cleans up on page unload.
/// </summary>
internal sealed class ShareLookupCancellationScope : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _active;
    private long _sequence;

    internal (CancellationToken Token, long Sequence) BeginNext()
    {
        CancellationTokenSource? previous;
        CancellationToken token;
        long seq;
        lock (_gate)
        {
            previous = _active;
            var next = new CancellationTokenSource();
            token = next.Token;
            _active = next;
            seq = ++_sequence;
        }

        CancelAndDispose(previous);
        return (token, seq);
    }

    internal bool IsCurrent(long sequence)
    {
        lock (_gate)
            return sequence == _sequence;
    }

    internal void Complete(long sequence)
    {
        CancellationTokenSource? finished = null;
        lock (_gate)
        {
            if (sequence == _sequence && _active is not null)
            {
                finished = _active;
                _active = null;
            }
        }

        finished?.Dispose();
    }

    internal long CancelAll()
    {
        long invalidation;
        CancellationTokenSource? previous;
        lock (_gate)
        {
            previous = _active;
            _active = null;
            invalidation = ++_sequence;
        }

        CancelAndDispose(previous);
        return invalidation;
    }

    public void Dispose() => CancelAll();

    private static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts is null)
            return;
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (AggregateException)
        {
            // Cancellation callbacks must not interrupt replacement or page teardown.
        }
        finally
        {
            cts.Dispose();
        }
    }
}
