using System.Diagnostics;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 在 Windows 未提供歌曲时连接经典 iTunes，读写共享一个有超时的后台通道。
/// Connects to classic iTunes when Windows has no song. Reads and controls share a bounded worker.
/// </summary>
internal sealed class ITunesMediaProvider : IControllableMediaSourceProvider, IMemoryPrunable
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly ITunesAutomation.Connect _connect;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _access = new(1, 1);
    private readonly LyricsService? _lyrics;
    private readonly OnlineArtworkService? _artwork;
    private MediaSnapshotBuilder? _enrichment;
    private volatile MediaSnapshot? _current;
    private volatile bool _disposed;
    private volatile bool _native;
    private volatile MemoryPruneLevel _level;
    private volatile int _generation;
    private bool _polling;
    private int _misses;
    private long? _coverRetryAt;

    public ITunesMediaProvider(LyricsService lyrics, OnlineArtworkService artwork)
        : this(ITunesAutomation.WithRunningPlayer, TimeSpan.FromSeconds(2))
    {
        _lyrics = lyrics;
        _artwork = artwork;
    }

    internal ITunesMediaProvider(ITunesAutomation.Connect connect, TimeSpan timeout)
    {
        _connect = connect;
        _timeout = timeout;
        _timer.Tick += OnTick;
    }

    public string ProviderKey => "provider:itunes";
    public string PrimarySourceId => ITunesAutomation.Source;
    public string PruneParticipantName => "itunes-source";
    public event Action<IMediaSourceProvider, MediaSnapshot?>? SnapshotChanged;
    public bool CanHandle(string sourceId) => MediaSourceKindPolicy.MatchesSourceId(sourceId, MediaSourceKindPolicy.ITunesIds);
    private bool Active => !_disposed && !_native && _level < MemoryPruneLevel.DisplayOff;
    private bool Allowed => MediaSourceFilterPolicy.IsAllowed(PrimarySourceId, SettingsManager.Current.SmtcSourceFilter);

    public void Start() => ForceRefreshNow();

    public void UpdateSessionSnapshot(MediaSnapshot snapshot)
    {
        var native = snapshot.IsConnected && CanHandle(snapshot.SourceId) && !string.IsNullOrWhiteSpace(snapshot.Title);
        if (_native == native || _disposed) return;
        _native = native;
        Reset();
    }

    public void Prune(MemoryPruneLevel level)
    {
        if (_disposed || _level == level) return;
        _level = level;
        if (!Active) Reset();
        else ForceRefreshNow();
    }

    private void Reset()
    {
        _generation++;
        _timer.Stop();
        Clear();
        if (Active) ForceRefreshNow();
    }

    public void ForceRefreshNow()
    {
        if (!Active || _timer.Dispatcher.HasShutdownStarted) return;
        if (!_timer.Dispatcher.CheckAccess())
        {
            _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ForceRefreshNow));
            return;
        }
        _timer.Interval = TimeSpan.FromMilliseconds(75);
        _timer.Start();
    }

    private async void OnTick(object? sender, EventArgs args) => await PollAsync();

    internal async Task PollAsync()
    {
        if (!Active || _polling) return;
        var generation = _generation;
        _polling = true;
        try
        {
            if (!Allowed) { Clear(); return; }
            var previous = _current;
            bool retryCover = _coverRetryAt is { } due && Environment.TickCount64 >= due;
            MediaSnapshot? result = null;
            var ok = await RunAsync((app, instance, valid) =>
                (result = ITunesAutomation.Read(app, instance, previous, valid, retryCover)) is not null, false, default);
            if (!Active || generation != _generation) return;
            if (!Allowed) { Clear(); return; }
            if (!ok || result is null)
            {
                if (++_misses >= 2) Clear();
                return;
            }
            _misses = 0;
            // Cloud artwork may arrive after the title. Allow one delayed retry per recording.
            if (result.Artwork is not null) _coverRetryAt = null;
            else if (previous is null || !PanelSeekConfirmation.SameTrack(previous, result) ||
                previous.LyricsAlbum != result.LyricsAlbum) _coverRetryAt = Environment.TickCount64 + 3000;
            else if (retryCover) _coverRetryAt = null;
            if (!result.IsPlaying && previous is not null && previous == result with { TimelineUpdatedAt = previous.TimelineUpdatedAt })
                return;
            _current = result;
            SnapshotChanged?.Invoke(this, result);
        }
        catch (Exception ex)
        {
            AppLogService.Current?.Info("iTunes", $"Refresh failed: {ex.GetType().Name}");
        }
        finally
        {
            _polling = false;
            if (Active && generation == _generation)
                _timer.Interval = TimeSpan.FromMilliseconds(_current is null ? 5000 :
                    _level == MemoryPruneLevel.Idle ? 2500 : _current.IsPlaying ? 750 : 1500);
        }
    }

    // A hung out-of-process COM call cannot be cancelled. Only its waiter times out.
    // Keep the slot until the call actually exits, so another poll cannot start another blocked worker.
    private async Task<bool> RunAsync(Func<object, string, Func<bool>, bool> operation, bool command, CancellationToken token)
    {
        var generation = _generation;
        long start = Stopwatch.GetTimestamp();
        bool Valid() => generation == _generation && Active && !token.IsCancellationRequested &&
            Stopwatch.GetElapsedTime(start) < _timeout;
        if (!Valid()) return false;
        try
        {
            if (!await _access.WaitAsync(command ? 400 : 0, token).ConfigureAwait(false)) return false;
            var worker = Task.Run(() =>
            {
                try
                {
                    return Valid() && _connect((app, instance) => Valid() && operation(app, instance, Valid)) && Valid();
                }
                catch (Exception ex)
                {
                    if (Valid()) AppLogService.Current?.Info("iTunes", $"Automation unavailable: {ex.GetType().Name}");
                    return false;
                }
                finally { _access.Release(); }
            });
            var remaining = _timeout - Stopwatch.GetElapsedTime(start);
            return remaining > TimeSpan.Zero && await worker.WaitAsync(remaining, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return false; }
        catch (TimeoutException) { return false; }
    }

    public Task<bool> TryExecuteCommandAsync(MediaTransportCommand command, CancellationToken cancellationToken = default) =>
        TryExecuteCommandAsync(command, () => true, cancellationToken);

    internal Task<bool> TryExecuteCommandAsync(MediaTransportCommand command, Func<bool> canSend, CancellationToken token = default) =>
        ControlAsync(_current, (app, _, valid) => ITunesAutomation.Transport(app, command, valid), canSend, token);

    public Task<bool> TrySeekAsync(MediaSnapshot snapshot, double positionSeconds, Func<bool>? stillSelected = null,
        CancellationToken cancellationToken = default) =>
        ControlAsync(snapshot, (app, instance, valid) => ITunesAutomation.Seek(app, instance, snapshot, positionSeconds, valid),
            stillSelected, cancellationToken);

    public Task<bool> TryCycleRepeatModeAsync(CancellationToken cancellationToken = default) =>
        TryCycleRepeatModeAsync(() => true, cancellationToken);

    internal Task<bool> TryCycleRepeatModeAsync(Func<bool> canSend, CancellationToken token = default)
    {
        var snapshot = _current;
        if (snapshot is not { CanChangeRepeat: true }) return Task.FromResult(false);
        return ControlAsync(snapshot, (app, instance, valid) => ITunesAutomation.CycleMode(app, instance, snapshot, valid),
            canSend, token);
    }

    private async Task<bool> ControlAsync(MediaSnapshot? snapshot, Func<object, string, Func<bool>, bool> send,
        Func<bool>? selected, CancellationToken token)
    {
        if (snapshot?.ITunesRecordingId is not { } id || !Allowed || selected?.Invoke() == false) return false;
        var ok = await RunAsync((app, instance, valid) =>
        {
            bool CanSend() => valid() && id == _current?.ITunesRecordingId && selected?.Invoke() != false;
            return id.StartsWith(instance + "/", StringComparison.Ordinal) && CanSend() && send(app, instance, CanSend);
        }, true, token).ConfigureAwait(false);
        if (ok) ForceRefreshNow();
        return ok;
    }

    internal MediaSnapshot EnrichSelected(MediaSnapshot selected)
    {
        if (_lyrics is null || !Active || selected.ITunesRecordingId is null ||
            selected.ITunesRecordingId != _current?.ITunesRecordingId)
        {
            StopEnrichment();
            return selected;
        }
        if (_enrichment is null)
        {
            _enrichment = new MediaSnapshotBuilder(_lyrics, _artwork);
            _enrichment.EnrichmentCompleted += OnEnriched;
        }
        return _enrichment.EnrichStandaloneTrack(selected);
    }

    private void OnEnriched()
    {
        if (_timer.Dispatcher.HasShutdownStarted) return;
        _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (Active && _enrichment is not null && _current is { } track)
                SnapshotChanged?.Invoke(this, track);
        }));
    }

    private void StopEnrichment()
    {
        if (_enrichment is null) return;
        _enrichment.EnrichmentCompleted -= OnEnriched;
        _enrichment.DisposeStandaloneLyrics();
        _enrichment = null;
    }

    private void Clear()
    {
        _misses = 0;
        _coverRetryAt = null;
        StopEnrichment();
        if (_current is null) return;
        _current = null;
        if (!_disposed) SnapshotChanged?.Invoke(this, null);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Tick -= OnTick;
        Reset();
        SnapshotChanged = null;
    }
}
