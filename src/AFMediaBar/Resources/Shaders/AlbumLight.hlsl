// fxc /T ps_2_0 /E main /Fo AlbumLight.ps AlbumLight.hlsl
sampler2D source : register(s0);
float4 pixelStep : register(c0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    // The card's washes are already quantized separately by WPF. Average the
    // composite, not the palette stops. Contract the footprint at the edges
    // so a transparent texel outside the card never produces a dark fringe.
    float2 texel = abs(pixelStep.xw);
    float2 stride = min(2.5 * texel, max(0, min(uv, 1 - uv) - 0.5 * texel) / 3);
    float4 color = 0;
    [unroll] for (int y = -3; y <= 3; y += 2)
        [unroll] for (int x = -3; x <= 3; x += 2)
            color += tex2D(source, uv + stride * float2(x, y));
    color *= 1.0 / 16.0;

    // One stationary threshold shared by R, G and B, also on translucent cards.
    float2 pixel = floor(uv / texel);
    float noise = frac(52.982 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    color.rgb = min(color.a, max(0, color.rgb + (noise - 0.5) / 255.0));
    return color;
}
