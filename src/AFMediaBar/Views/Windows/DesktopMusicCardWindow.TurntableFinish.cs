using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Services.Layout;

namespace AFMediaBar.Views.Windows;

public partial class DesktopMusicCardWindow
{
    private sealed partial class DeckFace
    {
        private Brush _reflection = Brushes.Transparent, _tone = Brushes.Transparent;
        private Brush _recess = Brushes.Black, _rim = Brushes.Gray, _wash = Brushes.Transparent;
        private Pen _rimCut = new(Brushes.Gray, .6);
        private static readonly Brush Brushing = CreateBrushing();
        private static readonly Geometry ArmPlate = Icon(
            "M -22,13 A 26,26 0 1 1 26,0 L 19,131 A 13,13 0 0 1 -7,131 L -9,36 Q -10,26 -22,13 Z");
        private static readonly Pen GrooveShadow = Stroke(Ink(Color.FromArgb(95, 0, 0, 0)), 1.7);
        private static readonly Brush ArmLining = Ink(Color.FromArgb(115, 10, 10, 12));
        private static readonly Brush SeatShadow = Cold(new RadialGradientBrush
        {
            GradientStops = { new(Color.FromArgb(160,0,0,0),.80), new(Color.FromArgb(88,0,0,0),.89),
                new(Color.FromArgb(23,0,0,0),.95), new(Color.FromArgb(0,0,0,0),1) }
        });

        // One small tile shared by the face and detail view. Directional
        // machining marks stay fixed to the bed as the record rotates.
        private static Brush CreateBrushing()
        {
            const int side = 256;
            var pixels = new byte[side * side * 4];
            var random = new Random(823);
            for (int y = 0; y < side; y++)
            {
                int line = random.Next(-2, 3);
                double strand = 0;
                for (int x = 0; x < side; x++)
                {
                    strand = strand * .89 + random.NextDouble() * 2 - 1;
                    int v = (int)Math.Round(line + strand + random.Next(-4, 5));
                    int i = (y * side + x) * 4;
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)Math.Max(0, v);
                    pixels[i + 3] = (byte)Math.Abs(v);
                }
            }
            var tile = Cold(BitmapSource.Create(side, side, 192, 192, PixelFormats.Pbgra32, null, pixels, side * 4));
            return Cold(new ImageBrush(tile)
            {
                TileMode = TileMode.FlipXY, ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 156, 128), Opacity = .62
            });
        }

        private void FinishPalette(Color tint, Color metal, Color glint, bool pale)
        {
            Color baseColor = pale ? Color.FromRgb(238,235,228) : Color.FromRgb(14,15,16);
            Color body = Mix(baseColor, tint, pale ? .12 : .20);
            Color key = Mix(pale ? Color.FromRgb(255,252,243) : Color.FromRgb(38,37,36), tint, pale ? .14 : .35);
            Color shade = Mix(pale ? Color.FromRgb(211,208,203) : Color.FromRgb(8,9,11), tint, .18);
            _bed = Cold(new LinearGradientBrush
            {
                StartPoint = new Point(.12,-.12), EndPoint = new Point(.60,1.04),
                GradientStops = { new(key,0), new(Mix(body,key,.32),.44), new(body,.72), new(shade,1) }
            });
            _wash = Cold(new RadialGradientBrush(Alpha(tint,60), Alpha(tint,0))
                { Center = new Point(.20,.18), GradientOrigin = new Point(.18,.14), RadiusX = .59, RadiusY = .88 });
            var spill = Mix(metal, tint, .54);
            _reflection = Cold(new RadialGradientBrush
            {
                Center = new Point(.41,.50), GradientOrigin = new Point(.36,.51), RadiusX = .66, RadiusY = .41,
                GradientStops = { new(Alpha(spill, pale ? (byte)15 : (byte)51),0),
                    new(Alpha(spill,pale ? (byte)7 : (byte)18),.49), new(Alpha(spill,0),1) }
            });
            _tone = Cold(new LinearGradientBrush(Alpha(tint,28), Alpha(tint,5), 25));
            _recess = Cold(new LinearGradientBrush(Colors.Black, Mix(body,metal,.4), 72));
            _rim = Cold(new LinearGradientBrush
            {
                StartPoint = new Point(.13,.07), EndPoint = new Point(.84,.93),
                GradientStops = { new(Mix(metal,glint,.18),0), new(Mix(metal,body,.48),.16), new(shade,.34),
                    new(Mix(metal,body,.28),.64), new(Mix(metal,body,.06),.80), new(Mix(metal,body,.70),1) }
            });
            _rimCut = Stroke(Ink(Alpha(glint,pale ? (byte)185 : (byte)108)),.6);
        }

        private void Seat(DrawingContext g, double radius)
        {
            // The dark return at the inner wall and the offset shadow below
            // the turntable set it into the same piece of metal as the bearing.
            double lip = radius / DesktopCardLayoutPolicy.PlatterRadius;
            double r = radius + DesktopCardLayoutPolicy.PlatterLip * lip;
            g.DrawEllipse(SeatShadow, null, new Point(1.4,5.5), r * 1.11, r * 1.11);
            g.DrawEllipse(_recess, _rimCut, new Point(), r, r);
            g.DrawEllipse(_rim, null, new Point(), r - 1.5 * lip, r - 1.5 * lip);
            g.DrawEllipse(_recess, _fine, new Point(), r - 4.2 * lip, r - 4.2 * lip);
            g.DrawEllipse(Brushes.Black, null, new Point(0,-.4), r - 5.5 * lip, r - 5.5 * lip);
        }

        private void BearingSeat(DrawingContext g)
        {
            // The upright and the rest share a milled channel. It is fixed
            // to the surface and never turns with the counterweight.
            g.DrawGeometry(ArmLining, GrooveShadow, ArmPlate);
            g.DrawGeometry(null, _rimCut, ArmPlate);
            g.DrawLine(_rimCut, new Point(8,43), new Point(9,112));
            g.DrawLine(GrooveShadow, new Point(5,43), new Point(6,112));
            g.DrawEllipse(SeatShadow, null, new Point(3,6), 42, 42);
            g.DrawEllipse(_recess, _rimCut, new Point(), 34, 34);
            g.DrawEllipse(_rim, null, new Point(), 32.5, 32.5);
            // The arm cradle sits just outside the groove, directly under the
            // parked tube. Its shadow stays attached to the chassis.
            var support = new Point(6,131);
            g.DrawEllipse(SeatShadow,null,support + new Vector(2,4),14,14);
            g.DrawEllipse(_recess, _fine,support,10,10);
            g.DrawRoundedRectangle(_bevel,_fine,new Rect(-7,126,26,10),3,3);
            g.DrawRoundedRectangle(_recess,null,new Rect(.5,126,11,10),2,2);
            for (int x = -3; x <= 15; x += 18)
                g.DrawEllipse(_bevel,_fine, new Point(x,130), 3.4,3.4);
        }
    }
}
