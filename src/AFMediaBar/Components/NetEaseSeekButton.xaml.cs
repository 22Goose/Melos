using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Resources;

namespace AFMediaBar.Components;

/// <summary>
/// 仅在点击时允许打开网易云或关闭挡住进度条的推广，两项操作互斥且仅限本次跳转。
/// Offers one explicit action for this seek, either opening NetEase or dismissing its blocking promotion.
/// </summary>
public partial class NetEaseSeekButton : Button
{
    private MediaSnapshot? _track;
    private MediaSeekCoordinator.Request? _intent;
    internal const int OfferMilliseconds = 10000;
    internal readonly record struct Target(double Seconds, SeekDispatchResult Reason)
    {
        internal bool AllowNetEaseWindow => Reason == SeekDispatchResult.NetEaseWindowRequired;
        internal bool DismissNetEasePromotion => Reason == SeekDispatchResult.NetEasePromotionBlocked;
    }

    private Target _target;
    private long _expiresAt;

    public NetEaseSeekButton() => InitializeComponent();

    internal void Offer(MediaSnapshot track, MediaSeekCoordinator.Request intent, double seconds,
        SeekDispatchResult reason = SeekDispatchResult.NetEaseWindowRequired)
    {
        // A held button must not change meaning before release.
        if (IsPressed || IsMouseCaptured || !intent.IsCurrent ||
            reason is not (SeekDispatchResult.NetEaseWindowRequired or SeekDispatchResult.NetEasePromotionBlocked) ||
            !track.IsConnected || !track.CanSeek || !NetEaseTransport.IsSource(track.SourceId) ||
            string.IsNullOrWhiteSpace(track.NetEaseRecordingId) || !double.IsFinite(seconds) ||
            !double.IsFinite(track.Duration) || track.Duration <= 0)
        {
            Dismiss();
            return;
        }
        _track = track;
        _intent = intent;
        _expiresAt = Environment.TickCount64 + OfferMilliseconds;
        _target = new(Math.Clamp(seconds, 0, track.Duration), reason);
        long total = (long)_target.Seconds;
        var time = total >= 3600
            ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}"
            : $"{total / 60}:{total % 60:00}";
        Content = Translations.Format(_target.DismissNetEasePromotion
            ? "Panel.Feedback.DismissNetEasePromotion" : "Panel.Feedback.SeekNetEase", time);
        Visibility = Visibility.Visible;
    }

    internal void Dismiss()
    {
        _intent = null;
        _track = null;
        Visibility = Visibility.Collapsed;
    }

    internal Target? TakeTarget(MediaSnapshot displayed, MediaSnapshot? selected)
    {
        bool valid = Visibility == Visibility.Visible && Environment.TickCount64 < _expiresAt &&
            _intent?.IsCurrent == true && _track is { } track &&
            displayed.CanSeek && selected is { CanSeek: true } &&
            PanelSeekConfirmation.SameTrack(track, displayed) && PanelSeekConfirmation.SameTrack(track, selected);
        Dismiss();
        return valid ? _target : null;
    }
}
