using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using AFMediaBar.Classes.Services;

namespace AFMediaBar.Components;

/// <summary>在最终像素量化前合成黑白封面的光线。 / Composes monochrome card light before output quantization.</summary>
internal sealed class SilverLightEffect : ShaderEffect
{
    private static readonly DependencyProperty ShadowProperty = Tone("Shadow", 1);
    private static readonly DependencyProperty BodyProperty = Tone("Body", 2);
    private static readonly DependencyProperty HighlightProperty = Tone("Highlight", 3);
    private static readonly DependencyProperty DriftProperty = DependencyProperty.Register(
        "Drift", typeof(Point), typeof(SilverLightEffect), new UIPropertyMetadata(new Point(), PixelShaderConstantCallback(4)));

    private static DependencyProperty Tone(string name, int register) => DependencyProperty.Register(
        name, typeof(Color), typeof(SilverLightEffect), new UIPropertyMetadata(Colors.Black, PixelShaderConstantCallback(register)));

    private SilverLightEffect()
    {
        PixelShader = new PixelShader { UriSource = new Uri("pack://application:,,,/AFMediaBar;component/Resources/Shaders/SilverLight.ps") };
        DdxUvDdyUvRegisterIndex = 0;
        UpdateShaderValue(ShadowProperty);
        UpdateShaderValue(BodyProperty);
        UpdateShaderValue(HighlightProperty);
        UpdateShaderValue(DriftProperty);
    }

    // The final background rectangle is normally a translucent grain tile. It
    // becomes opaque here so none of the old, separately rounded stops show through.
    internal static bool Sync(Rectangle veil, UIElement orbs, in PanelColorFieldPolicy.ColorFieldPalette field,
        bool defaultTheme, bool allowShader)
    {
        bool silver = defaultTheme && field.UsesSilverLight;
        if (silver || orbs.Opacity == 0)
            orbs.Opacity = silver ? 0 : 1;
        if (!silver || !allowShader)
        {
            if (veil.Effect is SilverLightEffect)
            {
                veil.Effect = null;
                veil.Fill = null;
                veil.Opacity = 0;
            }
            // Power-saving tiers retain just the existing static base gradient.
            return false;
        }

        if (veil.Effect is not SilverLightEffect effect)
        {
            veil.BeginAnimation(UIElement.OpacityProperty, null);
            veil.Opacity = 1;
            veil.Fill = Brushes.Black;
            veil.Effect = effect = new SilverLightEffect();
        }
        effect.SetValue(ShadowProperty, field.FieldEnd);
        effect.SetValue(BodyProperty, field.FieldMid);
        effect.SetValue(HighlightProperty, field.Orb1Core);
        return true;
    }

    // Use the host's existing 24 s drift and pause clock. Bass nudges the
    // highlight by less than half a percent of the height, never its brightness.
    internal void Move(double x, double y, double lift = 0) =>
        SetValue(DriftProperty, new Point(.075 * x, .070 * y + .045 * lift));
}
