// fxc /T ps_2_0 /E main /Fo SilverLight.ps SilverLight.hlsl
// One opaque pass. Keep the field in floating point up to the final 8-bit output.
float4 pixelStep : register(c0);
float4 darkTone  : register(c1);
float4 midTone   : register(c2);
float4 lightTone : register(c3);
float2 drift     : register(c4);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    // The light source lies outside the card. No closed radial contours behind text.
    float2 p = uv - drift;
    float h = p.y + (0.82 - 0.25 * p.x) * p.x;
    float depth = saturate(1.07 - 0.67 * h - 0.10 * p.x);
    float3 base = lerp(darkTone.rgb, midTone.rgb, depth * (2.0 - depth));
    float d = (h - 0.61) * 1.60;
    float falloff = saturate(1.0 - d*d);
    float sheen = falloff * falloff * (0.10 + 0.83 * p.x * p.x);
    float3 color = lerp(base, lightTone.rgb, sheen);

    // Interleaved gradient noise (Jimenez). A stationary, sub-code-value
    // threshold avoids contour steps without a visible tiled grain overlay.
    float2 pixel = floor(uv / abs(float2(pixelStep.x, pixelStep.w)));
    float noise = frac(52.982 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    return float4(color + (noise - 0.5) / 255.0, 1.0);
}
