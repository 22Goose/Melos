using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 为单个播放器宿主串行化背景采样，并淘汰移动、重建或关闭后的旧结果。
/// Serializes background sampling for one player host and rejects results made stale by movement, recreation, or closure.
/// </summary>
internal sealed class AdaptiveForegroundSamplingSession : IDisposable
{
    internal readonly record struct Region(
        Int32Rect Bounds, bool Exposed = false, ScreenBackgroundSampler.TaskbarSurface? Taskbar = null);

    private readonly ScreenBackgroundSampler _sampler;
    private readonly Dispatcher _dispatcher;
    private readonly Func<Region?> _boundsProvider;
    private readonly Action<PlayerForegroundDecision?> _apply;
    private CancellationTokenSource _cancellation = new();
    private PlayerForegroundDecision? _lastDecision;
    private Region? _lastRegion;
    private int _generation;
    private bool _sampling;
    private bool _refreshPending;
    private bool _disposed;

    internal AdaptiveForegroundSamplingSession(
        ScreenBackgroundSampler sampler,
        Dispatcher dispatcher,
        Func<Region?> boundsProvider,
        Action<PlayerForegroundDecision?> apply)
    {
        _sampler = sampler;
        _dispatcher = dispatcher;
        _boundsProvider = boundsProvider;
        _apply = apply;
    }

    internal void RequestRefresh()
    {
        if (_disposed)
            return;
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(RequestRefresh, DispatcherPriority.Background);
            return;
        }

        if (_boundsProvider() is not { } region || region.Bounds.Width <= 0 || region.Bounds.Height <= 0)
            return;

        if (_lastRegion is not { } previousRegion || !previousRegion.Equals(region))
        {
            _lastRegion = region;
            AdvanceGeneration();
        }

        if (_sampling)
        {
            _refreshPending = true;
            return;
        }

        _sampling = true;
        _ = SampleAndApplyAsync(region, _generation, _lastDecision, _cancellation.Token);
    }

    // Drop the old generation even if no measurement has completed yet. A null-to-null
    // decision does not repaint the control, so explicitly refresh its fallback in that case.
    internal void ResetForThemeChange(Action reapplyFallback)
    {
        if (_disposed) return;
        bool hadSample = _lastDecision.HasValue;
        Invalidate(clearDecision: true);
        if (!hadSample) reapplyFallback();
        RequestRefresh();
    }

    internal void Invalidate(bool clearDecision)
    {
        if (_disposed)
            return;
        AdvanceGeneration();
        _lastRegion = null;
        _refreshPending = false;
        if (!clearDecision)
            return;

        _lastDecision = null;
        _apply(null);
    }

    private async Task SampleAndApplyAsync(
        Region region,
        int generation,
        PlayerForegroundDecision? previousDecision,
        CancellationToken cancellationToken)
    {
        try
        {
            var samples = await _sampler.SampleAsync(region.Bounds, region.Taskbar, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested ||
                !PlayerForegroundPolicy.IsCurrent(_disposed, generation, _generation) ||
                _dispatcher.HasShutdownStarted ||
                _dispatcher.HasShutdownFinished)
            {
                return;
            }

            var decision = PlayerForegroundPolicy.Resolve(samples, previousDecision, region.Exposed);
            // AdvanceGeneration 在调整胶囊尺寸时会同步释放旧 CancellationTokenSource；此处切勿将已可能释放的 token 传给 InvokeAsync。
            // AdvanceGeneration disposes the previous CancellationTokenSource synchronously on resize; do not pass its token into InvokeAsync.
            await _dispatcher.InvokeAsync(() => ApplyIfCurrent(generation, decision), DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"[AdaptiveForeground] Screen sampling failed: {exception}");
        }
        finally
        {
            if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
            {
                try
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        _sampling = false;
                        if (_disposed || !_refreshPending)
                            return;
                        _refreshPending = false;
                        RequestRefresh();
                    }, DispatcherPriority.Background);
                }
                catch (TaskCanceledException)
                {
                }
            }
        }
    }

    internal void ApplyIfCurrent(int generation, PlayerForegroundDecision? decision)
    {
        if (!PlayerForegroundPolicy.IsCurrent(_disposed, generation, _generation) ||
            decision is null || _lastDecision == decision) return;
        _lastDecision = decision;
        _apply(decision);
    }

    private void AdvanceGeneration()
    {
        _generation++;
        _cancellation.Cancel();
        _cancellation.Dispose();
        _cancellation = new CancellationTokenSource();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _generation++;
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}
