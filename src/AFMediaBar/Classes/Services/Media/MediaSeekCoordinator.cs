namespace AFMediaBar.Classes.Services;

/// <summary>
/// 同一媒体会话内，所有窗口共享一次跳转顺序。/ Serialize seeks per media service and retire older
/// previews, queued commands and readbacks when another surface replaces the current request.
/// </summary>
internal sealed class MediaSeekCoordinator
{
    private readonly PanelAudioCommandQueue _commands = new();
    private Request? _latest;

    internal sealed class Request(MediaSeekCoordinator owner)
    {
        internal bool IsCurrent => ReferenceEquals(Volatile.Read(ref owner._latest), this);
    }

    internal Request Begin()
    {
        var request = new Request(this);
        Volatile.Write(ref _latest, request);
        return request;
    }

    internal void Invalidate() => Volatile.Write(ref _latest, null);

    internal async Task<SeekDispatchResult> RunAsync(Request request, Func<bool>? ownerActive,
        Func<Func<bool>, Task<SeekDispatchResult>> dispatch, CancellationToken cancellation)
    {
        bool Current() => request.IsCurrent && !cancellation.IsCancellationRequested && (ownerActive?.Invoke() ?? true);
        var result = SeekDispatchResult.Failed;
        // Cancellation of the UI wait must not release a player that is still executing a native seek.
        var executed = await _commands.RunAsync(async () =>
        {
            result = await dispatch(Current);
            return true;
        }, Current, cancellation);
        return executed && Current() ? result : SeekDispatchResult.Failed;
    }
}
