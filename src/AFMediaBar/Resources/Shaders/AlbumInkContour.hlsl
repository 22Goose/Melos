// fxc /T ps_2_0 /E main /Fo AlbumInkContour.ps AlbumInkContour.hlsl
sampler2D glyphs : register(s0);
float4 derivatives : register(c0);
float4 ink : register(c1);
// Derivatives keep the rim close to one device pixel at any panel scale.
static const float radius = 1.22;

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 face = tex2D(glyphs, uv);
    float2 x = derivatives.xy * radius;
    float2 y = derivatives.zw * radius;
    float2 a = (x + y) * 0.7071;
    float2 b = (x - y) * 0.7071;
    // The tight edge follows the glyph. A softer shoulder keeps it from
    // looking like a separate stroke, even on small CJK counters.
    float2 origin = uv - y * 0.34;
    float rim = max(tex2D(glyphs, origin + x).a, tex2D(glyphs, origin - x).a);
    rim = max(rim, max(tex2D(glyphs, origin + y).a, tex2D(glyphs, origin - y).a));
    rim = max(rim, max(tex2D(glyphs, origin + a).a, tex2D(glyphs, origin - a).a));
    rim = max(rim, max(tex2D(glyphs, origin + b).a, tex2D(glyphs, origin - b).a));
    float soft = tex2D(glyphs, origin + x * 2.1).a + tex2D(glyphs, origin - x * 2.1).a
               + tex2D(glyphs, origin + y * 2.1).a + tex2D(glyphs, origin - y * 2.1).a
               + tex2D(glyphs, origin + a * 2.1).a + tex2D(glyphs, origin - a * 2.1).a
               + tex2D(glyphs, origin + b * 2.1).a + tex2D(glyphs, origin - b * 2.1).a;
    float alpha = saturate(0.53 * rim + 0.079 * soft);
    return face + ink * (alpha * (1 - face.a));
}
