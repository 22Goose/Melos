using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;

namespace AFMediaBar.Views.Windows;

internal sealed partial class GameCapsuleWindow
{
    private readonly Canvas? _carryLayer;
    private Border? _tile, _surface;
    private Ellipse? _record;
    private double _grip, _opened, _lastCarryMs;
    private bool _hadAlbum;

    private double _arrivalScale;

    private void BeginCarry(double anchor, double sourceWidth)
    {
        if (_carryLayer == null || _back.ActualHeight < 4 || _back.ActualWidth < _back.ActualHeight) return;
        _arrivalScale = Math.Clamp(sourceWidth / _back.ActualWidth, .35, 1);
        _grip = anchor * _back.ActualWidth;
        _lastCarryMs = _opened = 0;
        // Cross-fade the contents without losing the user's opacity on release or cancellation.
        _carryLayer.Opacity = _back.Opacity;
        _hadAlbum = _bar.SongImageBorder is { IsVisible: true, ActualWidth: > 0 };
        var artwork = _snapshot?.Artwork;
        var tone = PanelArtworkPalettePolicy.Resolve(artwork);
        // Match the resting face on a light desktop too. Carry just a little of the album tint.
        var ink = _back.Background == Pale ? Pale.Color
            : PanelArtworkPalettePolicy.ResolveSurface(tone.Accent);
        var lit = Color.FromArgb(ink.A,
            (byte)((tone.Accent.R + ink.R * 5) / 6), (byte)((tone.Accent.G + ink.G * 5) / 6),
            (byte)((tone.Accent.B + ink.B * 5) / 6));
        var shell = new LinearGradientBrush(lit, ink, 44);
        shell.Freeze();
        var edge = new SolidColorBrush(tone.Highlight) { Opacity = .37 };
        edge.Freeze();
        _record = new Ellipse
        {
            Fill = artwork == null ? edge : new ImageBrush(artwork) { Stretch = Stretch.UniformToFill },
            Stroke = edge, StrokeThickness = .75, RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new RotateTransform()
        };
        if (artwork == null)
        {
            var vinyl = new RadialGradientBrush
            {
                GradientStops = { new(ink, .06), new(tone.Accent, .08), new(tone.Accent, .38),
                    new(ink, .4), new(Colors.Black, .92), new(ink, 1) }
            };
            vinyl.Freeze();
            _record.Fill = vinyl;
        }
        _surface = new Border { Background = shell };
        _tile = new Border
        {
            Child = new Grid
            {
                Children =
                {
                    _surface,
                    new Canvas { Children = { _record } }
                }
            },
            IsHitTestVisible = false,
            RenderTransform = new TranslateTransform()
        };
        // A layered HWND hits the last composed pixels. A folded frame can arrive
        // after the bar has reopened and punch holes through its buttons (BUG-636).
        // Keep at least one alpha step inside the capsule, even at 40% opacity.
        // The HWND itself remains click-through until Land. Leave the margins clear.
        var hitFill = new SolidColorBrush(Color.FromArgb(3, 0, 0, 0));
        hitFill.Freeze();
        var footprint = new Border
        {
            Width = _back.ActualWidth, Height = _back.ActualHeight,
            CornerRadius = new CornerRadius(_back.ActualHeight / 2),
            Background = hitFill, IsHitTestVisible = false
        };
        Canvas.SetTop(footprint, _back.Margin.Top);
        _carryLayer.Children.Add(footprint);
        _carryLayer.Children.Add(_tile);
        _bar.SongImageBorder.Opacity = 0;
        PaintCarry(0);
    }

    // The first beat is timed. After the record arrives at the grip the
    // opening follows distance, with a speed limit when the pointer jumps.
    private bool AdvanceCarry(double elapsed)
    {
        if (_tile == null) return true;
        if (elapsed < CapsuleLift.HoldUntilMs)
        {
            PaintCarry(CapsuleLift.Gather(elapsed));
            return false;
        }
        // A quick flick hands the folded tile straight to the flight curtain.
        // Don't flash a full-width copy of the player in between.
        if (_pendingFlight != null && _opened == 0)
        {
            PaintCarry(1);
            return true;
        }
        double distance = double.Hypot((double)_goal.X - _from.X, (double)_goal.Y - _from.Y) / _dpi;
        double dt = elapsed - Math.Max(CapsuleLift.HoldUntilMs, _lastCarryMs);
        _lastCarryMs = elapsed;
        _opened = CapsuleLift.AdvanceOpen(_opened, distance, _landing || _lastCue != null, dt);
        if (_opened < 1)
        {
            PaintCarry(1 - CapsuleCardGesture.Ease(_opened, 0, 1));
            return false;
        }
        EndCarry();
        return true;
    }

    private void PaintCarry(double fold)
    {
        if (_tile == null || _record == null || _surface == null || _carryLayer == null) return;
        // Start at the pressed width. Only reveal the independent desktop size
        // once the compact record opens, without stretching its artwork.
        _arrival.ScaleX = _arrival.ScaleY = _arrivalScale +
            (1 - _arrivalScale) * CapsuleCardGesture.Ease(_opened, 0, 1);
        var source = _back.TransformToVisual(_carryLayer).TransformBounds(new Rect(_back.RenderSize));
        var image = _bar.SongImageBorder;
        var album = _hadAlbum ? image.TranslatePoint(new(image.ActualWidth / 2, image.ActualHeight / 2), _carryLayer)
            : new Point(_grip, source.Y + source.Height / 2);
        var shape = CapsuleLift.Frame(source, album,
            _hadAlbum ? image.TransformToVisual(_carryLayer).TransformBounds(new Rect(image.RenderSize)).Width / 2 : 0, _grip, fold);
        _back.Opacity = _carryLayer.Opacity * shape.Content;
        _surface.Opacity = shape.Surface;
        _surface.CornerRadius = new(shape.Corner);
        var offset = (TranslateTransform)_tile.RenderTransform;
        offset.X = shape.Shell.X;
        offset.Y = shape.Shell.Y;
        _tile.Width = shape.Shell.Width;
        _tile.Height = shape.Shell.Height;
        _tile.CornerRadius = new(shape.Corner);
        _record.Width = _record.Height = shape.Radius * 2;
        Canvas.SetLeft(_record, shape.Album.X - shape.Shell.Left - shape.Radius);
        Canvas.SetTop(_record, shape.Album.Y - shape.Shell.Top - shape.Radius);
        ((RotateTransform)_record.RenderTransform).Angle = _bar.AlbumAngle;
    }

    private void EndCarry()
    {
        if (_tile == null) return;
        _carryLayer!.Children.Clear();
        _tile = _surface = null;
        _record = null;
        _bar.SongImageBorder.ClearValue(OpacityProperty);
        _arrival.ScaleX = _arrival.ScaleY = 1;
        _back.Opacity = _carryLayer.Opacity;
    }
}
