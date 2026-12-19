// TV20c-2 styled shape vertex shader (Gpu/Styled, TerminalGpuPipeline.Styled.cs): one instance per styled primitive
// (underlay before the cell background pass, overlay after the cluster pass). No vertex buffer for the corners: each
// instance is a quad generated from SV_VertexID (two triangles, 6 vertices):
//   id 0..5 -> corner (0,0) (1,0) (0,1) (1,0) (1,1) (0,1)
// The quad is the shape's box grown by its soft extent plus one pixel, intersected with the instance's clip rectangle.
// Clip edges are integer device pixels, so the rasteriser covers exactly the clip's pixels and nothing outside: the
// clip is a per-region scissor (one visible rectangle of the owning node), with no fragment discard needed for it.
// An empty intersection collapses to a zero-area quad.
//
// Instance input (StyledShapeInstance, 64 bytes, instance-rate vertex buffer slot 0):
//   TEXCOORD0 Rect   float4  shape box x0, y0, x1, y1 in grid device pixels
//   TEXCOORD1 Clip   float4  clip x0, y0, x1, y1 (integers, half-open)
//   TEXCOORD2 P      float4  radius, border width, soft extent, kind
//   TEXCOORD3 Fill   ubyte4n straight-alpha fill colour
//   TEXCOORD4 Stroke ubyte4n straight-alpha border colour
// Vertex uniform buffer slot 0 = register(b0, space1) (SDL_PushGPUVertexUniformData slot 0).
cbuffer Grid : register(b0, space1)
{
    float4 G;   // 2 / grid width, 2 / grid height (device pixels), 0, 0
};

struct VsIn
{
    float4 Rect   : TEXCOORD0;
    float4 Clip   : TEXCOORD1;
    float4 P      : TEXCOORD2;
    float4 Fill   : TEXCOORD3;
    float4 Stroke : TEXCOORD4;
};

struct VsOut
{
    float2 Px : TEXCOORD0;
    nointerpolation float4 Rect   : TEXCOORD1;
    nointerpolation float4 P      : TEXCOORD2;
    nointerpolation float4 Fill   : TEXCOORD3;
    nointerpolation float4 Stroke : TEXCOORD4;
    float4 Position : SV_Position;
};

VsOut main(VsIn i, uint id : SV_VertexID)
{
    float grow = i.P.z + 1.0;
    float4 box = float4(i.Rect.xy - grow, i.Rect.zw + grow);
    box = float4(max(box.xy, i.Clip.xy), min(box.zw, i.Clip.zw));
    box.zw = max(box.zw, box.xy);
    // Corner bits: x = 1 for ids 1, 3, 4; y = 1 for ids 2, 4, 5.
    uint cx = (0x1Au >> id) & 1u;
    uint cy = (0x34u >> id) & 1u;
    float2 px = float2(cx != 0u ? box.z : box.x, cy != 0u ? box.w : box.y);
    VsOut o;
    o.Px       = px;
    o.Rect     = i.Rect;
    o.P        = i.P;
    o.Fill     = i.Fill;
    o.Stroke   = i.Stroke;
    o.Position = float4(px.x * G.x - 1.0, 1.0 - px.y * G.y, 0.0, 1.0);
    return o;
}
