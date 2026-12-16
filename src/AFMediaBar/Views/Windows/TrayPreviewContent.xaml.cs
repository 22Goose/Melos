using System.Windows.Controls;
using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;

namespace AFMediaBar.Views.Windows;

internal partial class TrayPreviewContent : UserControl
{
    internal TrayPreviewContent() => InitializeComponent();
    private string? _title, _artist, _hint;
    private PreviewVolume? _volume;
    private LocalizationLanguage _language;
    private bool _hasHint, _painted, _contrast;

    private static void Label(TextBlock block, string? text)
    {
        var clean = text?.Replace('\r', ' ').Replace('\n', ' ').Replace('\0', ' ').Trim() ?? "";
        block.Text = clean;
        block.Visibility = clean.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void UpdateHint(string? hint, PreviewVolume? volume = null)
    {
        if (_hasHint && _hint == hint && volume == _volume && _language == Translations.ActiveLanguage) return;
        _language = Translations.ActiveLanguage;
        _hasHint = true;
        _hint = hint;
        _volume = volume;

        Label(Hint, volume.HasValue ? null : hint);
        VolumeRow.Visibility = volume.HasValue ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = volume.HasValue ? Visibility.Visible : Hint.Visibility;
        if (volume is not { } audio) return;

        Gesture.Text = Translations.Get(audio.Modifier switch
        {
            InteractionModifier.LeftMouseButton => "Wheel.Preview.Left",
            InteractionModifier.RightMouseButton => "Wheel.Preview.Right",
            InteractionModifier.Shift => "Wheel.Preview.Shift",
            _ => "Wheel.Preview.Volume"
        });
        bool silent = audio.Muted || audio.Percent == 0;
        Sound.Visibility = silent ? Visibility.Collapsed : Visibility.Visible;
        Silent.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
        Meter.Visibility = audio.Percent.HasValue ? Visibility.Visible : Visibility.Collapsed;
        int value = Math.Clamp(audio.Percent ?? 0, 0, 100);
        FillScale.ScaleX = silent ? 0 : value / 100d;
        Label(Level, audio.Muted ? Translations.Get("Panel.Feedback.Muted")
            : audio.Percent.HasValue ? $"{value}%" : null);
    }

    internal void Update(MediaSnapshot song, string? hint, PreviewVolume? volume = null)
    {
        if (_title != song.Title) Label(Track, _title = song.Title);
        if (_artist != song.Artist) Label(Artist, _artist = song.Artist);
        Playing.Visibility = song.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        Paused.Visibility = song.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
        UpdateHint(hint, volume);
        var contrast = SystemParameters.HighContrast;
        if (_painted && ReferenceEquals(Cover.ImageSource, song.Artwork) && _contrast == contrast) return;
        _painted = true;
        _contrast = contrast;
        Cover.ImageSource = song.Artwork;
        Fallback.Visibility = song.Artwork is null ? Visibility.Visible : Visibility.Collapsed;

        if (contrast)
        {
            Plate.Background = SystemColors.WindowBrush;
            Plate.BorderBrush = SystemColors.WindowTextBrush;
            Track.Foreground = Artist.Foreground = Gesture.Foreground = Hint.Foreground =
                Level.Foreground = Paused.Stroke = SystemColors.WindowTextBrush;
            Rail.Background = SystemColors.GrayTextBrush;
            return;
        }
        var accent = PanelArtworkPalettePolicy.Resolve(song.Artwork).Accent;
        var ambient = PanelArtworkPalettePolicy.ResolveAmbient(accent);
        var surface = PanelArtworkPalettePolicy.ResolveSurface(accent);
        var wash = new LinearGradientBrush(Mix(surface, ambient.Primary, .14),
            Color.FromRgb(26, 28, 34), 16);
        wash.GradientStops.Add(new GradientStop(Mix(surface, Color.FromRgb(32, 34, 39), .48), .56));
        wash.Freeze();
        Plate.Background = wash;
        Level.Foreground = Solid(ambient.Primary);
        Track.Foreground = Brushes.White;
        Artist.Foreground = Gesture.Foreground = Hint.Foreground = Solid(Color.FromArgb(202, 255, 255, 255));
        Plate.BorderBrush = Solid(Color.FromArgb(28, 255, 255, 255));
        Rail.Background = Solid(Color.FromArgb(49, 255, 255, 255));
        Paused.Stroke = Artist.Foreground;
    }

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount),
        (byte)(a.B + (b.B - a.B) * amount));

    private static Brush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
