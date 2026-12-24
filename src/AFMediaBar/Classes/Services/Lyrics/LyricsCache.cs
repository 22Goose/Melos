using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Utils;

namespace AFMediaBar.Classes.Services.Lyrics;

/// <summary>Stores recordings within the lyric memory budget and briefly suppresses repeated misses.</summary>
internal sealed class LyricsCache(TimeProvider? clock = null)
{
    internal const int MaxEntryCapacity = 12;
    internal static readonly TimeSpan MissRetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxMissRetryDelay = TimeSpan.FromMinutes(2);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private LruCache<string, Entry>? _entries;
    private Entry? _activeMiss;
    private TimeSpan _retryDelay = MissRetryDelay;

    private sealed record Entry(LyricsResult? Result, long StoredAt);

    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries?.Count ?? 0;
            }
        }
    }

    public bool TryGetValue(string key, out LyricsResult? result)
    {
        lock (_gate)
        {
            Entry? entry = null;
            _entries?.TryGetValue(key, out entry);
            // Only uninterrupted playback of the same recording earns a longer pause.
            // Once another key is selected, even a return to this song uses the normal delay.
            if (!ReferenceEquals(entry, _activeMiss))
                _activeMiss = null;
            result = entry?.Result;
            return result is not null || (entry is not null &&
                _clock.GetElapsedTime(entry.StoredAt) < (_activeMiss is null ? MissRetryDelay : _retryDelay));
        }
    }

    public void Set(string key, LyricsResult? result)
    {
        lock (_gate)
        {
            _entries ??= new LruCache<string, Entry>(
                MaxEntryCapacity,
                static item => LyricsCacheBudgetPolicy.EstimateBytes(item.Result?.Document),
                LyricsCacheBudgetPolicy.DefaultBudgetBytes);
            var entry = new Entry(result, _clock.GetTimestamp());
            // Keep the first retry at 30s. Back off to 60s and 120s only for consecutive
            // failed lookups, never for a stale entry left over from a previous session.
            var nextDelay = MissRetryDelay;
            if (result is null && _activeMiss is not null &&
                _entries.TryGetValue(key, out var previous) && ReferenceEquals(previous, _activeMiss))
            {
                var elapsed = _clock.GetElapsedTime(_activeMiss.StoredAt, entry.StoredAt);
                if (elapsed < _retryDelay) return; // A duplicate completion is not a retry.
                if (elapsed <= _retryDelay + MissRetryDelay)
                    nextDelay = TimeSpan.FromTicks(Math.Min(_retryDelay.Ticks * 2, MaxMissRetryDelay.Ticks));
            }
            _retryDelay = nextDelay;
            _activeMiss = result is null ? entry : null;
            _entries.Set(key, entry);
        }
    }

    internal void Remove(string key)
    {
        lock (_gate) _entries?.Remove(key);
    }

    public void TrimToCount(int maxEntries)
    {
        lock (_gate)
        {
            if (_entries is null)
            {
                return;
            }

            if (maxEntries <= 0)
            {
                _entries.Clear();
                _entries = null;
                _activeMiss = null;
                return;
            }

            _entries.TrimToCount(maxEntries);
            if (_entries.Count == 0)
            {
                _entries = null;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries?.Clear();
            _entries = null;
            _activeMiss = null;
        }
    }
}
