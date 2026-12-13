using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 让所有来源按到达顺序在同一线程完成选源和通知，包括重入的切曲与断开。
/// Orders provider updates on the UI thread before selection and notification, including reentrant track changes.
/// </summary>
internal sealed class ProviderSnapshotDispatcher(
    Dispatcher dispatcher, Action<IMediaSourceProvider, MediaSnapshot?> apply) : IDisposable
{
    private readonly Queue<(IMediaSourceProvider Provider, MediaSnapshot? Snapshot)> _pending = new();
    private bool _draining;
    private bool _disposed;

    internal void Publish(IMediaSourceProvider provider, MediaSnapshot? snapshot)
    {
        if (dispatcher.HasShutdownStarted) return;
        bool onUi = dispatcher.CheckAccess();
        lock (_pending)
        {
            if (_disposed) return;
            _pending.Enqueue((provider, snapshot));
            if (!onUi && _pending.Count > 1) return;
        }

        // Keep synchronous providers synchronous. If a worker sent A before the UI sent B,
        // deliver both now. The queued callback must not bring A back after B.
        if (onUi) Drain();
        else dispatcher.BeginInvoke(Drain, DispatcherPriority.Background);
    }

    private void Drain()
    {
        // Only the dispatcher touches this flag. A subscriber may publish another source
        // while other subscribers are still painting the previous snapshot.
        if (_draining || dispatcher.HasShutdownStarted) return;
        _draining = true;
        try
        {
            while (true)
            {
                (IMediaSourceProvider Provider, MediaSnapshot? Snapshot) change;
                lock (_pending)
                {
                    if (!_pending.TryDequeue(out change)) break;
                }
                apply(change.Provider, change.Snapshot);
            }
        }
        finally { _draining = false; }
    }

    public void Dispose()
    {
        lock (_pending)
        {
            _disposed = true;
            _pending.Clear();
        }
    }
}
