using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services.Lyrics;

// Accessed under MediaSessionService's publish lock. The effective timeline can differ
// from the provider's SMTC timeline, e.g. KuGou can supply 231 s for a 0 s session.
internal sealed class SharedLyricsPlayback
{
    private MediaSnapshot _current = MediaSnapshot.Disconnected;
    private long _generation;
    private double _requestedDuration;
    private (double Duration, LyricsResult Lyrics)? _shared;

    internal LyricsResult? CurrentLyrics => _current.Lyrics;
    internal bool HasActiveShare => _shared.HasValue;

    // Only a user-initiated import starts a request. Passive display updates use CurrentLyrics.
    internal (MediaSnapshot Snapshot, long Generation) Capture()
    {
        _requestedDuration = _current.Duration;
        return (_current, ++_generation);
    }

    internal bool IsCurrent(long generation) => generation == _generation;

    internal bool TryApply(MediaSnapshot requestedFor, long generation, LyricsResult lyrics)
    {
        if (!IsCurrent(generation) || !SamePlayback(requestedFor, _current)) return false;
        _shared = (requestedFor.Duration, lyrics);
        return true;
    }

    internal MediaSnapshot Observe(MediaSnapshot effective)
    {
        // A pending replacement and an active share may have started at different
        // clock readings. Compare each to its own original duration, even after small steps.
        var changed = _current is { IsConnected: true, Duration: > 0 } && !SamePlayback(_current, effective);
        if (changed || _requestedDuration > 0 && Math.Abs(effective.Duration - _requestedDuration) > 2)
        {
            _generation++;
            _requestedDuration = 0;
        }

        if (_shared is { } shared)
        {
            if (!changed && Math.Abs(effective.Duration - shared.Duration) <= 2)
                effective = effective with { Lyrics = shared.Lyrics };
            else
                _shared = null;
        }
        return _current = effective;
    }

    // Fast path for every playback tick. Artist separators are normalized only when
    // matching an external share, never to conflate two different live recordings.
    internal static bool SamePlayback(MediaSnapshot a, MediaSnapshot b) =>
        a.IsConnected && b.IsConnected && a.Duration > 0 && b.Duration > 0 &&
        Math.Abs(a.Duration - b.Duration) <= 2 &&
        string.Equals(a.SourceId, b.SourceId, StringComparison.OrdinalIgnoreCase) &&
        (string.IsNullOrWhiteSpace(a.NetEaseRecordingId) || string.IsNullOrWhiteSpace(b.NetEaseRecordingId) ||
         a.NetEaseRecordingId == b.NetEaseRecordingId) &&
        a.Title == b.Title && a.Artist == b.Artist &&
        (ReferenceEquals(a.ArtistCredits, b.ArtistCredits) ||
         a.ArtistCredits is { } left && b.ArtistCredits is { } right && left.SequenceEqual(right));
}
