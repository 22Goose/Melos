using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Resources;

namespace AFMediaBar.Components;

/// <summary>
/// 仅在用户点击时允许网易云打开窗口并跳到本次目标。切歌或新的跳转会使目标失效。
/// Offers a one-use foreground seek for the same NetEase recording and request.
/// </summary>
public partial class NetEaseSeekButton : Button
{
    private MediaSnapshot? _track;
    private MediaSeekCoordinator.Request? _intent;
    private double _seconds;

    public NetEaseSeekButton() => InitializeComponent();

    internal void Offer(MediaSnapshot track, MediaSeekCoordinator.Request intent, double seconds)
    {
        _track = track;
        _intent = intent;
        _seconds = Math.Clamp(seconds, 0, track.Duration);
        long total = (long)_seconds;
        var time = total >= 3600
            ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}"
            : $"{total / 60}:{total % 60:00}";
        Content = Translations.Format("Panel.Feedback.SeekNetEase", time);
        Visibility = Visibility.Visible;
    }

    internal void Dismiss()
    {
        _intent = null;
        _track = null;
        Visibility = Visibility.Collapsed;
    }

    internal double? TakeTarget(MediaSnapshot displayed, MediaSnapshot? selected)
    {
        bool valid = _intent?.IsCurrent == true && _track is { CanSeek: true } track &&
            !string.IsNullOrEmpty(track.NetEaseRecordingId) && NetEaseTransport.IsSource(track.SourceId) &&
            displayed.CanSeek && selected is { CanSeek: true } &&
            PanelSeekConfirmation.SameTrack(track, displayed) && PanelSeekConfirmation.SameTrack(track, selected);
        Dismiss();
        return valid ? _seconds : null;
    }
}
