// TV20c-2 styled shape fragment shader (StyledShapeVert.hlsl draws the clipped quad). Signed-distance shapes in device
// pixels, anti-aliased over one pixel without derivatives (the distance is already in pixels, so no fwidth: the same
// arithmetic on every backend). Straight alpha, source-over blending.
//   kind 0  rounded rectangle: radius P.x (clamped to the half size), optional inner border ring of width P.y in Stroke
//   kind 1  soft shadow: the rounded rectangle's coverage blurred over +-P.z pixels (smoothstep), colour Fill
//   kind 2  cross icon: two diagonals of the box, stroke width P.y, colour Fill
//   kind 3  check mark (TV20d): a two-segment polyline through fixed points of the box, stroke width P.y, round caps
//   kind 4  chevron (TV20d): a two-segment polyline, direction P.x (0 up, 1 down, 2 left, 3 right), stroke width P.y
//   kind 5  pattern (TV20e-2): the rectangle filled with Fill, its pattern dots in Stroke; P.x pattern (0 checker,
//           1 horizontal lines), P.y dot size in device pixels (>= 1). Anchored to absolute device pixels, so adjacent
//           quads and clip pieces continue one pattern; no anti-aliasing (dots are whole pixels).
// Px is the interpolated device-pixel position: at a pixel centre it is that centre (the quad is affine, w = 1).

struct PsIn
{
    float2 Px : TEXCOORD0;
    nointerpolation float4 Rect   : TEXCOORD1;
    nointerpolation float4 P      : TEXCOORD2;
    nointerpolation float4 Fill   : TEXCOORD3;
    nointerpolation float4 Stroke : TEXCOORD4;
    float4 Position : SV_Position;
};

// Distance from p to a box of half size b with corner radius r, centred at the origin (negative inside).
float RoundBox(float2 p, float2 b, float r)
{
    float2 q = abs(p) - b + r;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

// Distance from p to the segment a-b.
float Segment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float t = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - ba * t);
}

float4 main(PsIn i) : SV_Target
{
    float2 c = (i.Rect.xy + i.Rect.zw) * 0.5;
    float2 h = max((i.Rect.zw - i.Rect.xy) * 0.5, 0.0);
    uint kind = (uint)(i.P.w + 0.5);
    float2 p = i.Px - c;

    if (kind == 5u)
    {
        if (any(abs(p) > h)) discard;
        float s = max(i.P.y, 1.0);
        uint2 q = (uint2)floor(max(i.Px, 0.0) / s);
        uint pattern = (uint)(i.P.x + 0.5);
        bool dot = pattern == 0u ? ((q.x + q.y) & 1u) == 1u : (q.y & 1u) == 1u;
        return dot ? i.Stroke : i.Fill;
    }

    if (kind == 3u || kind == 4u)
    {
        // Polyline a-b-c in box-normalised coordinates.
        float2 a, b, e;
        if (kind == 3u)
        {
            a = float2(0.16, 0.54); b = float2(0.40, 0.78); e = float2(0.84, 0.26);
        }
        else
        {
            uint dir = (uint)(i.P.x + 0.5);
            if (dir == 0u)      { a = float2(0.15, 0.68); b = float2(0.5, 0.32); e = float2(0.85, 0.68); }
            else if (dir == 1u) { a = float2(0.15, 0.32); b = float2(0.5, 0.68); e = float2(0.85, 0.32); }
            else if (dir == 2u) { a = float2(0.68, 0.15); b = float2(0.32, 0.5); e = float2(0.68, 0.85); }
            else                { a = float2(0.32, 0.15); b = float2(0.68, 0.5); e = float2(0.32, 0.85); }
        }
        float2 size = i.Rect.zw - i.Rect.xy;
        float2 q = i.Px - i.Rect.xy;
        float d = min(Segment(q, a * size, b * size), Segment(q, b * size, e * size)) - i.P.y * 0.5;
        float cover = saturate(0.5 - d);
        if (cover <= 0.0) discard;
        return float4(i.Fill.rgb, i.Fill.a * cover);
    }

    if (kind == 2u)
    {
        // Distance to the nearest diagonal of the (square-ish) box, both diagonals by symmetry.
        float2 a = abs(p);
        float t = clamp((a.x + a.y) * 0.5, 0.0, min(h.x, h.y));
        float d = length(a - float2(t, t)) - i.P.y * 0.5;
        float cover = saturate(0.5 - d);
        if (cover <= 0.0) discard;
        return float4(i.Fill.rgb, i.Fill.a * cover);
    }

    float r = min(i.P.x, min(h.x, h.y));
    float dist = RoundBox(p, h, r);

    if (kind == 1u)
    {
        float s = max(i.P.z, 1.0);
        float a = 1.0 - smoothstep(-s, s, dist);
        if (a <= 0.0) discard;
        return float4(i.Fill.rgb, i.Fill.a * a);
    }

    float coverage = saturate(0.5 - dist);
    if (coverage <= 0.0) discard;
    float4 colour = i.Fill;
    if (i.P.y > 0.0)
    {
        // Inside the ring's inner edge the fill shows; across the ring the border colour, both anti-aliased.
        float inner = saturate(0.5 - (dist + i.P.y));
        colour = lerp(i.Stroke, i.Fill, inner);
    }
    return float4(colour.rgb, colour.a * coverage);
}
