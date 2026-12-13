namespace AFMediaBar.Classes.Services;

/// Coordinates native reads. Periodic fallback polls must not invalidate the very
/// read they are waiting for. Explicit refreshes (including commands/track
/// changes) still supersede old results and may start immediately.
internal sealed class NativeSnapshotReads
{
    private readonly object _sync = new();
    private long _next;
    private (long Ticket, object? Owner)? _active;

    // A timeline callback on a cold cache is also a passive read. Coalesce it with
    // this session's watchdog. A replacement session may reuse the exact same AUMId.
    internal long? TryBeginSnapshot(object owner, bool refreshMetadata, bool appleTimerPoll) =>
        refreshMetadata && !appleTimerPoll ? Begin(owner) : TryBeginPoll(owner);

    internal long Begin(object? owner = null)
    {
        lock (_sync) return Start(owner);
    }

    internal long? TryBeginPoll(object? owner = null)
    {
        lock (_sync)
            return _active is { } active && ReferenceEquals(active.Owner, owner) ? null : Start(owner);
    }

    private long Start(object? owner)
    {
        _active = (++_next, owner);
        return _next;
    }

    internal bool IsCurrent(long read)
    {
        lock (_sync) { return _active?.Ticket == read; }
    }

    internal void End(long read)
    {
        lock (_sync) { if (_active?.Ticket == read) _active = null; }
    }

    internal void Invalidate()
    {
        lock (_sync) { _active = null; }
    }
}
