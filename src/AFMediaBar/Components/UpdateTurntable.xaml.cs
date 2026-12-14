using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AFMediaBar.Components;

/// <summary>
/// 更新卡片里的唱机。唱针受固定臂长约束，唱标按独立的角速度转动。
/// A fixed-length pickup follows download progress independently of platter rotation.
/// </summary>
public partial class UpdateTurntable : UserControl
{
    private bool _onRecord;
    private bool _stopped;
    private double _speed;

    public UpdateTurntable()
    {
        InitializeComponent();
    }

    // Pivot (175,36), spindle (66,114). Groove spacing stays even as the needle moves inward.
    internal static double TrackingAngle(double fraction)
    {
        const double arm = 134;
        double distance = Math.Sqrt(109 * 109 + 78 * 78);
        double radius = 97 - 54 * Math.Clamp(fraction, 0, 1);
        double offset = Math.Acos((distance * distance + arm * arm - radius * radius) / (2 * distance * arm));
        return (Math.Atan2(109, 78) - offset) * 180 / Math.PI;
    }

    internal void SetProgress(double fraction, bool waiting, bool stopped, bool reducedMotion)
    {
        bool onRecord = !waiting && !stopped;
        if (reducedMotion || (_stopped && !stopped))
        {
            LabelRotation.BeginAnimation(RotateTransform.AngleProperty, null);
            LabelRotation.Angle = 0;
            _speed = 0;
        }

        // Update the base angle continuously. A relative offset lets the pickup lower
        // onto a moving groove even when the first block arrives during the approach.
        double angle = onRecord ? TrackingAngle(fraction) : 0;
        double previousAngle = ArmRotation.Angle;
        ArmRotation.Angle = angle;
        if (reducedMotion || !IsVisible)
        {
            ArmRotation.BeginAnimation(RotateTransform.AngleProperty, null);
        }
        else if (_onRecord != onRecord)
        {
            var travel = new DoubleAnimation(previousAngle - angle, 0,
                TimeSpan.FromSeconds(onRecord ? .42 : .64))
            {
                IsAdditive = true,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            ArmRotation.BeginAnimation(RotateTransform.AngleProperty, travel);
        }
        _onRecord = onRecord;

        if (stopped && !_stopped && !reducedMotion && IsVisible && _speed > 0)
        {
            // Preserve velocity at the handoff to a constant-deceleration coast.
            double from = LabelRotation.Angle;
            const double duration = .56;
            LabelRotation.Angle = from + _speed * duration / 2;
            LabelRotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation
            {
                From = from, To = LabelRotation.Angle, Duration = TimeSpan.FromSeconds(duration),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
            _speed = 0;
        }
        _stopped = stopped;
    }

    internal void Advance(double seconds, bool verifying)
    {
        if (_stopped)
            return;

        _speed += ((verifying ? 34 : 68) - _speed) * (1 - Math.Exp(-seconds * 5));
        LabelRotation.Angle = (LabelRotation.Angle + seconds * _speed) % 360;
    }
}
