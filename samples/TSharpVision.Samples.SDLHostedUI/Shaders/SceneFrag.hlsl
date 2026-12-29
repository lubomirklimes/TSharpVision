cbuffer Values : register(b0, space3) { float time; float aspect; float state; float unused; };
float4 main(float2 uv : TEXCOORD0) : SV_Target0
{
    float2 p = (uv - 0.5) * float2(aspect, 1) * 8;
    float v = sin(p.x + time) + sin(p.y * 1.3 - time * 0.7) + sin((p.x + p.y) * 0.7 + time * 1.3) + sin(length(p) * 2 - time * 2);
    float3 c = 0.5 + 0.5 * cos(float3(0, 2, 4) + v * 1.5 + state);
    float2 q = abs(frac(uv * float2(aspect, 1) * 10) - 0.5);
    return float4(c * (max(q.x, q.y) > 0.47 ? 0.6 : 1), 1);
}
