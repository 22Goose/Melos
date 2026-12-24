using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace AFMediaBar.Components;

/// <summary>平滑封面色渐变叠加产生的色带。 / Smooths quantization contours in the composited album background.</summary>
internal sealed class AlbumLightEffect : ShaderEffect
{
    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(AlbumLightEffect), 0, SamplingMode.Bilinear);

    private AlbumLightEffect()
    {
        PixelShader = new PixelShader { UriSource = new Uri("pack://application:,,,/AFMediaBar;component/Resources/Shaders/AlbumLight.ps") };
        DdxUvDdyUvRegisterIndex = 0;
        UpdateShaderValue(InputProperty);
        Freeze();
    }

    // Keep the animated brush and its opacity intact. Paint it only once, inside
    // the effect with the moving washes. The border stays a drag target and the
    // cover, text, controls and progress rail are siblings outside this layer.
    internal static void Sync(Border surface, Grid layer, bool enabled)
    {
        if (enabled && layer.Effect is null)
        {
            layer.Background = surface.Background;
            surface.Background = Brushes.Transparent;
            layer.Effect = new AlbumLightEffect();
        }
        else if (!enabled && layer.Effect is AlbumLightEffect)
        {
            layer.Effect = null;
            surface.Background = layer.Background;
            layer.Background = null;
        }
    }
}
