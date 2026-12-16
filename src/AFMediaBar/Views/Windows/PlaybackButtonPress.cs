using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;

namespace AFMediaBar.Views.Windows;

/// <summary>Keep a release-triggered button command bound to the player where its press began.</summary>
internal sealed class PlaybackButtonPress
{
    private readonly MediaSessionService _media;
    private readonly AudioMonitorService? _audio;
    internal readonly record struct LyricTargets(double? Previous, double? Next, double? Next2 = null);
    private readonly Func<MediaSnapshot, LyricTargets>? _lyrics;
    private readonly Func<QQMusicFavoriteState?>? _favorite;
    private readonly record struct Target(int SourceVersion, PlaybackIdentity Recording, int OutputVersion,
        LyricTargets Lyrics, QQMusicFavoriteState? Favorite);
    private Target? _space;
    private Target? _pointer;
    private Target? _releasing;

    private MediaSnapshot Current => _media.CurrentSnapshot ?? MediaSnapshot.Disconnected;

    private Target Capture()
    {
        var selected = Current;
        return new(_media.TransportSourceVersion, PlaybackIdentity.From(selected),
            _audio?.DefaultOutputVersion ?? 0, _lyrics?.Invoke(selected) ?? default, _favorite?.Invoke());
    }

    // 保留按下时的时间，包括第 0 秒。松开时只能取消，不能把目标换成滚动后的另一句。
    // Hold the original timestamp, including zero. A disappearing row can cancel but never retarget the gesture.
    internal LyricTargets LyricsForClick
    {
        get
        {
            var live = _lyrics?.Invoke(Current) ?? default;
            if (_releasing is not { } pressed) return live;
            if (!SameRecording) return default;
            return new(live.Previous.HasValue ? pressed.Lyrics.Previous : null,
                live.Next.HasValue ? pressed.Lyrics.Next : null,
                live.Next2.HasValue ? pressed.Lyrics.Next2 : null);
        }
    }

    internal bool SamePlayer => _releasing is not { } pressed || pressed.SourceVersion == _media.TransportSourceVersion;
    internal bool SameRecording => _releasing is not { } pressed || SamePlayer && pressed.Recording == PlaybackIdentity.From(Current);
    // An automatic retry can finish between press and release on the very same track.
    internal bool SameFavorite => SameRecording &&
        (_releasing is not { } pressed || ReferenceEquals(pressed.Favorite, _favorite?.Invoke()));
    internal bool SameVolume => _releasing is not { } pressed || SamePlayer && pressed.OutputVersion == (_audio?.DefaultOutputVersion ?? 0);

    internal PlaybackButtonPress(UIElement surface, MediaSessionService media, AudioMonitorService? audio = null,
        Func<MediaSnapshot, LyricTargets>? lyrics = null, Func<QQMusicFavoriteState?>? favorite = null)
    {
        _media = media;
        _audio = audio;
        _lyrics = lyrics;
        _favorite = favorite;
        // WPF raises Click inside the button's bubbling Up handler. Limit the check to
        // that route so Enter, automation Invoke and a new press never inherit a stale target.
        surface.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space && !e.IsRepeat)
                _space = e.OriginalSource is ButtonBase ? Capture() : null;
        };
        surface.PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Space)
                _releasing = e.OriginalSource is ButtonBase ? _space : null;
        };
        surface.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Key.Space) _releasing = _space = null;
        }), handledEventsToo: true);

        surface.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) _pointer = Capture();
        };
        surface.PreviewMouseUp += (_, e) =>
        {
            // Sliders handle PreviewMouseUp themselves and may never bubble MouseUp.
            if (e.ChangedButton == MouseButton.Left)
                _releasing = e.MouseDevice.Captured is ButtonBase || e.Source is ButtonBase ? _pointer : null;
        };
        surface.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) _releasing = _pointer = null;
        }), handledEventsToo: true);
    }
}
