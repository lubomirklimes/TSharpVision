Texture2D<float4> picture : register(t0, space2);
SamplerState smp : register(s0, space2);
cbuffer Values : register(b0, space3) { float opacity; float3 unused; };
float4 main(float2 uv : TEXCOORD0) : SV_Target0 { return float4(picture.Sample(smp, uv).rgb, opacity); }
