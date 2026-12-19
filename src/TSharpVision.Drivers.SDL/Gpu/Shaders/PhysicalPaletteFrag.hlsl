// Physical palette (TV20e-2c): the selected non-Default physical palette applied once to the composed frame.
//   p = c * 3 per channel (gamma-encoded, as the 1.2 tables), i = min(floor(p), 2), f = p - i
//   out.rgb = saturate(trilinear(Nodes, i, f)), out.a = src.a
// Nodes are the 4x4x4 lattice of GpuPhysicalPalette.LatticeNodes (index r*16 + g*4 + b, levels 0x00/0x55/0xAA/0xFF),
// so the 16 VGA colours map exactly to their 1.2 table entries. The CPU reference is GpuPhysicalPalette.TransformRgb.
// Reads texel centres through a nearest sampler (no filtering). Default never runs this shader.
//
// Fragment resources per SDL_GPU conventions: sampler slot 0 = register(t0/s0, space2),
// uniform buffer slot 0 = register(b0, space3) (SDL_PushGPUFragmentUniformData slot 0).
Texture2D<float4> Source    : register(t0, space2);
SamplerState      SourceSmp : register(s0, space2);

cbuffer Params : register(b0, space3)
{
    float4 V0;          // viewport width, height, 1/width, 1/height (device pixels)
    float4 Nodes[64];   // lattice node colours, rgb in 0..1
};

struct PsIn { float4 Position : SV_Position; float2 UV : TEXCOORD0; };

float4 main(PsIn i) : SV_Target
{
    // TEXCOORD0 must be read (D3D12 input signature, see GlowFrag.hlsl).
    float2 pix = floor(i.UV * V0.xy);
    float4 src = Source.Sample(SourceSmp, (pix + 0.5) * V0.zw);
    float3 p   = saturate(src.rgb) * 3.0;
    float3 fi  = min(floor(p), float3(2.0, 2.0, 2.0));
    float3 f   = p - fi;
    int r0 = (int)fi.r, g0 = (int)fi.g, b0 = (int)fi.b;

    float3 c = float3(0.0, 0.0, 0.0);
    [unroll]
    for (int dr = 0; dr < 2; dr++)
    {
        float wr = dr == 0 ? 1.0 - f.r : f.r;
        [unroll]
        for (int dg = 0; dg < 2; dg++)
        {
            float wg = wr * (dg == 0 ? 1.0 - f.g : f.g);
            [unroll]
            for (int db = 0; db < 2; db++)
            {
                float w = wg * (db == 0 ? 1.0 - f.b : f.b);
                c += w * Nodes[(r0 + dr) * 16 + (g0 + dg) * 4 + (b0 + db)].rgb;
            }
        }
    }
    return float4(saturate(c), src.a);
}
