using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;

namespace AFMediaBar.Views.Windows;

public partial class TaskbarFullPanelWindow
{
    // Normalized to the lyric area. The soft edge extends past the card so the
    // visible shadow never forms a closed, moving spot behind the words.
    internal static Point AlbumReflection(double seconds, double strength)
    {
        double phase = seconds * (Math.Tau / 20);
        return new Point(.88 + .05 * strength * Math.Sin(phase),
            .90 - .025 * strength * Math.Cos(phase));
    }

    private readonly float[] _colorFieldSpectrumBuffer = new float[SpectrumComponentSettings.MaximumBandCount];
    private bool _musicLightSubscribed;
    private long _musicLightLastFrame;
    private long _musicLightNextFrame;
    private double _colorFieldPhase;
    private double _sampledAudioEnergy;
    private double _smoothedAudioEnergy;
    private double _smoothedSpeed;
    private double _trackSwellImpulse;
    private double _smoothedTrackSwell;
    private double _cardContourCurrentOpacity = 0.55;
    private ScaleTransform? _colorOrbSilkScale;
    private FrameworkElement? _cardTopSheenHost;

    private void EnsureOrbDynamicHelpers()
    {
        if (_colorOrbSilkScale is null && ColorOrbSilk?.RenderTransform is TransformGroup silkGroup)
        {
            _colorOrbSilkScale = new ScaleTransform(1, 1);
            silkGroup.Children.Insert(0, _colorOrbSilkScale);
        }

        if (_cardTopSheenHost is null && PanelBackgroundLayer is not null)
        {
            foreach (var child in PanelBackgroundLayer.Children)
            {
                if (child is System.Windows.Controls.Border border &&
                    border.Background is RadialGradientBrush sheenBrush &&
                    sheenBrush.GradientStops.Contains(CardTopSheenStop))
                {
                    _cardTopSheenHost = border;
                    break;
                }
            }
        }
    }

    private void CaptureOpacityControlForMusicLight()
    {
        static double ReleaseOpacity(UIElement? element, double fallback)
        {
            if (element is null) return fallback;
            double live = element.Opacity;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = live;
            return live;
        }

        _colorOrb1BaseOpacity = ReleaseOpacity(ColorOrb1, _colorOrb1BaseOpacity);
        _colorOrb2BaseOpacity = ReleaseOpacity(ColorOrb2, _colorOrb2BaseOpacity);
        _colorOrb3BaseOpacity = ReleaseOpacity(ColorOrb3, _colorOrb3BaseOpacity);
        _colorOrbSilkBaseOpacity = ReleaseOpacity(ColorOrbSilk, _colorOrbSilkBaseOpacity);
        _cardContourCurrentOpacity = ReleaseOpacity(CardContourGlow, _cardContourCurrentOpacity);
    }

    private void TriggerColorFieldTrackSwell()
    {
        var perfBudget = HardwarePerformanceTierPolicy.CurrentBudget;
        if (_surfaceDisposed || _isClosing || _clickForeground.HasValue || !IsVisible ||
            PanelPreferences.VisualTheme != PlayerVisualTheme.Default ||
            !perfBudget.AllowAmbientOrbDrift || perfBudget.AmbientOrbTargetFps <= 0 ||
            !ResolvePanelMotion().UseContinuousMotion || PanelMotionStrength <= 0 ||
            SystemParameters.HighContrast)
        {
            return;
        }

        _trackSwellImpulse = 1.0;
        if (_musicLightSubscribed) return;

        EnsureOrbDynamicHelpers();
        CaptureOpacityControlForMusicLight();
        _musicLightSubscribed = true;
        _musicLightLastFrame = _musicLightNextFrame = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += MusicLight_Frame;
    }

    private void ArrangeAlbumLights(double sleeve, double width, double height)
    {
        EnsureOrbDynamicHelpers();
        static void Place(FrameworkElement light, double x, double y, double w, double h)
        {
            System.Windows.Controls.Canvas.SetLeft(light, x);
            System.Windows.Controls.Canvas.SetTop(light, y);
            light.Width = w;
            light.Height = h;
        }

        bool album = PanelPreferences.VisualTheme == PlayerVisualTheme.Default;
        ColorOrb2Shear.AngleX = album ? -15 : 0;
        ColorOrb3Shear.AngleX = album ? -12 : 0;
        if (ColorOrbSilkRotate is not null)
            ColorOrbSilkRotate.Angle = album ? -20 : -14;
        PositionAlbumAccents(width, height, animate: false);
        if (!album)
        {
            // The material previews and shaders use the full card as their reference surface.
            Place(ColorOrb1, 284, -191, 566, 374);
            Place(ColorOrb2, 68, 52, 492, 337);
            Place(ColorOrb3, 423, 58, 428, 318);
            Place(ColorOrbSilk, 237, -62, 510, 160);
            return;
        }

        void PlaceInLyricArea(FrameworkElement light, double cx, double cy, double w, double h) =>
            Place(light, sleeve + (cx - w / 2) * width, (cy - h / 2) * height, w * width, h * height);

        // Account for the fixed overscan scales on the four XAML ellipses.
        var rest = AlbumReflection(0, 0);
        PlaceInLyricArea(ColorOrb1, .80, .06, 1.18 / 1.20, 1.36 / 1.18);
        PlaceInLyricArea(ColorOrb2, .24, .58, 1.52 / 1.18, 1.46 / 1.18);
        PlaceInLyricArea(ColorOrb3, rest.X, rest.Y, 1.22 / 1.16, 1 / 1.16);
        PlaceInLyricArea(ColorOrbSilk, .51, .25, 1.53 / 1.16, .81 / 1.24);
    }

    private void PositionAlbumAccents(double width, double height, bool animate)
    {
        bool album = PanelPreferences.VisualTheme == PlayerVisualTheme.Default;
        var center = album && _activeColorField.AccentCenter is { } sampled ? sampled : new Point(.5, .5);
        var duration = TimeSpan.FromMilliseconds(780);
        GlassControlMotion.Animate(ColorOrb2Anchor, TranslateTransform.XProperty, (center.X - .5) * width * .08, duration, animate);
        GlassControlMotion.Animate(ColorOrb2Anchor, TranslateTransform.YProperty, (center.Y - .5) * height * .06, duration, animate);
        // Let the cover bias the resting position by at most 1% on either axis.
        var shade = album && _activeColorField.ReflectionCenter is { } reflected ? reflected : new Point(.5, .5);
        GlassControlMotion.Animate(ColorOrb3Anchor, TranslateTransform.XProperty, (shade.X - .5) * width * .02, duration, animate);
        GlassControlMotion.Animate(ColorOrb3Anchor, TranslateTransform.YProperty, (shade.Y - .5) * height * .02, duration, animate);
    }

    private void UpdateMusicLightSubscription()
    {
        var motion = ResolvePanelMotion();
        var perfBudget = HardwarePerformanceTierPolicy.CurrentBudget;
        bool activeSurface = !_surfaceDisposed && !_isClosing && !_clickForeground.HasValue && IsVisible &&
                             PanelPreferences.VisualTheme == PlayerVisualTheme.Default;
        bool playing = _snapshot.IsConnected && (_toggleLatched ? _latchedPlaying : _snapshot.IsPlaying);
        bool wanted = activeSurface && motion.UseContinuousMotion && PanelMotionStrength > 0 &&
                      perfBudget.AllowAmbientOrbDrift && perfBudget.AmbientOrbTargetFps > 0 &&
                      !SystemParameters.HighContrast &&
                      (playing || _musicLightSubscribed || _trackSwellImpulse > 0 || _smoothedTrackSwell > 0);

        if (wanted == _musicLightSubscribed) return;
        if (!wanted)
        {
            StopMusicLight();
            return;
        }

        EnsureOrbDynamicHelpers();
        CaptureOpacityControlForMusicLight();
        _musicLightSubscribed = true;
        _musicLightLastFrame = _musicLightNextFrame = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += MusicLight_Frame;
    }

    private void MusicLight_Frame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        if (now < _musicLightNextFrame) return;

        var preferences = PanelPreferences;
        var perfBudget = HardwarePerformanceTierPolicy.CurrentBudget;
        if (_surfaceDisposed || !IsVisible || preferences.VisualTheme != PlayerVisualTheme.Default ||
            !perfBudget.AllowAmbientOrbDrift || perfBudget.AmbientOrbTargetFps <= 0 ||
            !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast || (RenderCapability.Tier >> 16) <= 0)
        {
            StopMusicLight();
            return;
        }

        long frameInterval = Stopwatch.Frequency / Math.Max(1, perfBudget.AmbientOrbTargetFps);
        _musicLightNextFrame = Math.Max(_musicLightNextFrame + frameInterval, now + frameInterval / 4);
        double dt = Math.Clamp((now - _musicLightLastFrame) / (double)Stopwatch.Frequency, 0, 0.08);
        _musicLightLastFrame = now;

        bool playing = _snapshot.IsConnected && (_toggleLatched ? _latchedPlaying : _snapshot.IsPlaying);
        double previousSpeed = _smoothedSpeed;
        _smoothedSpeed = Math.Clamp(_smoothedSpeed + (playing ? 2.5 : -2.8) * dt, 0, 1);

        if (_trackSwellImpulse > 0)
        {
            _trackSwellImpulse *= Math.Exp(-dt * 4.2);
            if (_trackSwellImpulse < 0.006) _trackSwellImpulse = 0;
        }
        double swellRate = _trackSwellImpulse > _smoothedTrackSwell ? 10.0 : 3.6;
        _smoothedTrackSwell += (_trackSwellImpulse - _smoothedTrackSwell) * Math.Min(1.0, dt * swellRate);
        if (_trackSwellImpulse == 0 && _smoothedTrackSwell < 0.006)
            _smoothedTrackSwell = 0;

        static double TrackOpacity(double current, double target, double alpha)
        {
            double next = current + (target - current) * alpha;
            return Math.Abs(target - next) < 0.002 ? target : next;
        }
        double opLerp = 1.0 - Math.Exp(-dt * 4.6);
        _colorOrb1BaseOpacity = TrackOpacity(_colorOrb1BaseOpacity, _targetOrb1BaseOpacity, opLerp);
        _colorOrb2BaseOpacity = TrackOpacity(_colorOrb2BaseOpacity, _targetOrb2BaseOpacity, opLerp);
        _colorOrb3BaseOpacity = TrackOpacity(_colorOrb3BaseOpacity, _targetOrb3BaseOpacity, opLerp);
        _colorOrbSilkBaseOpacity = TrackOpacity(_colorOrbSilkBaseOpacity, _targetOrbSilkBaseOpacity, opLerp);
        _cardContourCurrentOpacity = TrackOpacity(_cardContourCurrentOpacity, _cardContourBaseOpacity, opLerp);

        _sampledAudioEnergy = 0;
        if (playing && _audioMonitor.GetSpectrum(_colorFieldSpectrumBuffer, _colorFieldSpectrumBuffer.Length))
        {
            // Let the low bands gently change the shape of the broad washes.
            int bands = Math.Min(10, _colorFieldSpectrumBuffer.Length);
            double sum = 0;
            for (int i = 0; i < bands; i++)
                sum += _colorFieldSpectrumBuffer[i] * (1.0 - i * 0.06);
            _sampledAudioEnergy = Math.Clamp(sum / Math.Max(1, bands * 0.65), 0, 1);
        }

        double rate = _sampledAudioEnergy > _smoothedAudioEnergy ? 4.2 : 2.1;
        _smoothedAudioEnergy += (_sampledAudioEnergy - _smoothedAudioEnergy) * Math.Min(1.0, dt * rate);
        double shapedEnergy = Math.Pow(Math.Clamp(_smoothedAudioEnergy, 0, 1), 0.85);

        double strength = preferences.MotionIntensityPercent / 100.0;
        if (preferences.UseFocusPalette) strength *= 0.55;
        double motionCarry = Math.Max((previousSpeed + _smoothedSpeed) / 2.0, _smoothedTrackSwell * 0.55);
        _colorFieldPhase += dt * motionCarry;

        ApplyColorFieldOrbTransforms(_colorFieldPhase, shapedEnergy, strength, _smoothedSpeed);

        bool opacitiesSettled =
            _colorOrb1BaseOpacity == _targetOrb1BaseOpacity &&
            _colorOrb2BaseOpacity == _targetOrb2BaseOpacity &&
            _colorOrb3BaseOpacity == _targetOrb3BaseOpacity &&
            _colorOrbSilkBaseOpacity == _targetOrbSilkBaseOpacity &&
            _cardContourCurrentOpacity == _cardContourBaseOpacity;
        if (!playing && _smoothedSpeed == 0 && _trackSwellImpulse == 0 && _smoothedTrackSwell == 0 && opacitiesSettled)
        {
            CompositionTarget.Rendering -= MusicLight_Frame;
            _musicLightSubscribed = false;
            _smoothedAudioEnergy = 0;
        }
    }

    private void ApplyColorFieldOrbTransforms(double t, double energy, double strength, double activity)
    {
        if (ColorOrb1Shift is null || ColorOrb2Shift is null || ColorOrb3Shift is null) return;
        EnsureOrbDynamicHelpers();

        double width = MediaControlsSection.Width;
        double height = HeroDeck.Height;
        // Phase advances with the transport. Bass only widens the light, so a kick
        // cannot shift the shadow, reverse the drift or flash the reading surface.
        // Ease away from the static composition only on first subscription.
        // Pausing freezes the phase, so resuming does not restart this ramp.
        double start = Math.Clamp(t / 1.2, 0, 1);
        strength *= start * start * (3 - 2 * start);
        double phase = t * (Math.Tau / 24);
        double x = Math.Sin(phase) * strength;
        double y = Math.Cos(phase) * strength;
        double breath = Math.Sin(phase * 2) * strength;
        double lift = (.035 * energy * activity + .04 * _smoothedTrackSwell) * strength;

        if (ColorFieldDitherGrain.Effect is Components.SilverLightEffect silver)
            silver.Move(x, y, lift);
        else
        {
            ColorOrb1Shift.X = width * .06 * y;
            ColorOrb1Shift.Y = height * .045 * x;
            ColorOrb1Scale.ScaleX = 1 + .035 * x + lift;
            ColorOrb1Scale.ScaleY = 1 - .035 * x + lift;
            ColorOrb1.Opacity = Math.Min(1, _colorOrb1BaseOpacity * (1 + .035 * y + lift));

            ColorOrb2Shift.X = width * .075 * x;
            ColorOrb2Shift.Y = -height * .06 * y;
            ColorOrb2Scale.ScaleX = 1 + .04 * y + lift;
            ColorOrb2Scale.ScaleY = 1 - .04 * y + lift;
            ColorOrb2.Opacity = Math.Min(1, _colorOrb2BaseOpacity * (1 + .035 * x + lift));

            var reflection = AlbumReflection(t, strength);
            var rest = AlbumReflection(0, 0);
            ColorOrb3Shift.X = width * (reflection.X - rest.X);
            ColorOrb3Shift.Y = height * (reflection.Y - rest.Y);
            ColorOrb3.Opacity = _colorOrb3BaseOpacity;

            ColorOrbSilkShift.X = -width * .08 * x;
            ColorOrbSilkShift.Y = height * .05 * breath;
            if (_colorOrbSilkScale is not null)
            {
                _colorOrbSilkScale.ScaleX = 1 + .03 * breath + lift;
                _colorOrbSilkScale.ScaleY = 1 - .03 * breath + lift;
            }
            ColorOrbSilk.Opacity = Math.Min(1, _colorOrbSilkBaseOpacity * (1 + .04 * breath + lift));

            if (_cardTopSheenHost is not null)
                _cardTopSheenHost.Opacity = Math.Min(1, 1 - .025 * (strength - y) + lift);
        }
        if (CardContourGlow is not null)
            CardContourGlow.Opacity = Math.Min(1, _cardContourCurrentOpacity * (1 + .04 * x * activity + lift));

        if (StandbySleeveVisual is not null && ArtworkPlaceholder?.Visibility == Visibility.Visible)
            StandbySleeveVisual.SheenAngle = (t * 28.0 * strength) % 360.0;
    }

    private void StopMusicLight()
    {
        if (_musicLightSubscribed) CompositionTarget.Rendering -= MusicLight_Frame;
        _musicLightSubscribed = false;
        Array.Clear(_colorFieldSpectrumBuffer);
        _musicLightLastFrame = _musicLightNextFrame = 0;
        _colorFieldPhase = _sampledAudioEnergy = _smoothedAudioEnergy = _smoothedSpeed = 0;
        _trackSwellImpulse = _smoothedTrackSwell = 0;
        _colorOrb1BaseOpacity = _targetOrb1BaseOpacity;
        _colorOrb2BaseOpacity = _targetOrb2BaseOpacity;
        _colorOrb3BaseOpacity = _targetOrb3BaseOpacity;
        _colorOrbSilkBaseOpacity = _targetOrbSilkBaseOpacity;
        _cardContourCurrentOpacity = _cardContourBaseOpacity;
        ColorOrb1?.BeginAnimation(UIElement.OpacityProperty, null);
        ColorOrb2?.BeginAnimation(UIElement.OpacityProperty, null);
        ColorOrb3?.BeginAnimation(UIElement.OpacityProperty, null);
        ColorOrbSilk?.BeginAnimation(UIElement.OpacityProperty, null);
        CardContourGlow?.BeginAnimation(UIElement.OpacityProperty, null);
        ApplyColorFieldOrbTransforms(0, 0, 0, 0);
        if (StandbySleeveVisual is not null)
            StandbySleeveVisual.SheenAngle = 0;
    }
}
