using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// One composed surface: its texture of <paramref name="PixelWidth"/> x <paramref name="PixelHeight"/> pixels
/// (the surface's own geometry, not a whole number of host cells) placed at host cell (X, Y), and the host cells that show
/// it. <paramref name="HostCellWidth"/> x <paramref name="HostCellHeight"/> is the host cell the geometry was computed
/// for: a pipeline with another cell skips the layer (one frame of a cell change, until the surface is laid out again).
/// </summary>
internal readonly record struct GpuEmbeddedLayer(IntPtr Texture, int X, int Y, int PixelWidth, int PixelHeight,
    int HostCellWidth, int HostCellHeight, CellRect[] Visible);

// Composition of embedded surfaces: textured quads, 1:1 (nearest), over exactly the visible cells, after the
// cell passes and before the styled text and overlay (so shadows of windows above lie on the surface). A frame without
// surfaces costs one count test.
internal sealed unsafe partial class TerminalGpuPipeline
{
    private readonly List<GpuEmbeddedLayer> _embedded = [];
    private readonly List<(IntPtr Texture, int First, int Count)> _embeddedDraws = [];
    private StyledTextQuad[] _embeddedQuads = [];
    private GlyphVertex[] _embeddedLayerVertices = new GlyphVertex[64];
    private GlyphVertex[] _embeddedVertices = new GlyphVertex[64];
    private int _embeddedVertexCount;
    private IntPtr _embeddedPipeline, _embeddedSampler, _embeddedVertexBuf, _embeddedTransferBuf;
    private int _embeddedCapacity;
    private string? _embeddedUnavailableReason;

    internal SDL3.SDL.GPUTextureFormat ColorTargetFormat => _colorTargetFormat;

    /// <summary>Layers not composed because their geometry was laid out for another host cell. Tests.</summary>
    internal long EmbeddedLayersSkipped { get; private set; }

    /// <summary>The surfaces the next <see cref="RenderFrame"/> composes. Copied.</summary>
    internal void SetEmbedded(List<GpuEmbeddedLayer> layers)
    {
        _embedded.Clear();
        foreach (GpuEmbeddedLayer layer in layers) _embedded.Add(layer);
    }

    // Outside any pass.
    private bool PrepareEmbedded(in GpuGridLayout layout)
    {
        _embeddedVertexCount = 0;
        _embeddedDraws.Clear();
        if (_embedded.Count == 0 || _embeddedUnavailableReason != null || !layout.IsRenderable) return false;
        try
        {
            foreach (GpuEmbeddedLayer layer in _embedded)
            {
                int count = layer.Visible.Length;
                if (count == 0) continue;
                if (layer.HostCellWidth != _cellWidth || layer.HostCellHeight != _cellHeight)
                {
                    EmbeddedLayersSkipped++;
                    continue;
                }
                if (_embeddedQuads.Length < count) _embeddedQuads = new StyledTextQuad[count];
                float x0 = layer.X * _cellWidth, y0 = layer.Y * _cellHeight;
                for (int i = 0; i < count; i++)
                {
                    CellRect cells = layer.Visible[i];
                    _embeddedQuads[i] = new StyledTextQuad
                    {
                        X0 = x0, Y0 = y0, X1 = x0 + layer.PixelWidth, Y1 = y0 + layer.PixelHeight,
                        U0 = 0f, V0 = 0f, U1 = 1f, V1 = 1f,
                        ClipX0 = cells.X * _cellWidth, ClipY0 = cells.Y * _cellHeight,
                        ClipX1 = cells.Right * _cellWidth, ClipY1 = cells.Bottom * _cellHeight,
                        Color = 0xFFFFFFFF,
                    };
                }
                int vertices = BuildStyledTextVertices(_embeddedQuads.AsSpan(0, count), layout.GridWidth, layout.GridHeight,
                    ref _embeddedLayerVertices);
                if (vertices == 0) continue;
                if (_embeddedVertexCount + vertices > _embeddedVertices.Length)
                    Array.Resize(ref _embeddedVertices, Math.Max(_embeddedVertices.Length * 2, _embeddedVertexCount + vertices));
                _embeddedLayerVertices.AsSpan(0, vertices).CopyTo(_embeddedVertices.AsSpan(_embeddedVertexCount));
                _embeddedDraws.Add((layer.Texture, _embeddedVertexCount, vertices));
                _embeddedVertexCount += vertices;
            }
            if (_embeddedVertexCount == 0) return false;
            if (_embeddedPipeline == IntPtr.Zero) CreateEmbeddedPipeline();
            EnsureEmbeddedBuffers(_embeddedVertexCount);
            var target = (GlyphVertex*)SDL3.SDL.MapGPUTransferBuffer(_device, _embeddedTransferBuf, true);
            if (target == null) throw new InvalidOperationException($"preview vertices: {SDL3.SDL.GetError()}");
            _embeddedVertices.AsSpan(0, _embeddedVertexCount).CopyTo(new Span<GlyphVertex>(target, _embeddedVertexCount));
            SDL3.SDL.UnmapGPUTransferBuffer(_device, _embeddedTransferBuf);
            return true;
        }
        catch (Exception ex) when (!GpuDeviceLoss.In(ex))
        {
            _embeddedUnavailableReason = ex.Message;
            Console.Error.WriteLine($"[SDLGpu] Embedded surfaces cannot be composed ({ex.Message}).");
            ReleaseEmbeddedComposition();
            return false;
        }
    }

    private void CreateEmbeddedPipeline()
    {
        IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero;
        try
        {
            vs = LoadShaderFromSpirv("TSharpVision.Drivers.SDL.Gpu.Shaders.GlyphVert.spv", SDL3.ShaderCross.ShaderStage.Vertex);
            ps = LoadShaderFromSpirv("TSharpVision.Drivers.SDL.Gpu.Shaders.ClusterFrag.spv", SDL3.ShaderCross.ShaderStage.Fragment, numSamplers: 1);
            _embeddedPipeline = CreateGlyphPipeline(vs, ps, _colorTargetFormat);
            var info = new SDL3.SDL.GPUSamplerCreateInfo
            {
                MinFilter = SDL3.SDL.GPUFilter.Nearest,
                MagFilter = SDL3.SDL.GPUFilter.Nearest,
                MipmapMode = SDL3.SDL.GPUSamplerMipmapMode.Nearest,
                AddressModeU = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
                AddressModeV = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
                AddressModeW = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
            };
            _embeddedSampler = SDL3.SDL.CreateGPUSampler(_device, in info);
            if (_embeddedSampler == IntPtr.Zero) throw new InvalidOperationException($"preview sampler: {SDL3.SDL.GetError()}");
        }
        finally
        {
            if (vs != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, vs);
            if (ps != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, ps);
        }
    }

    private void EnsureEmbeddedBuffers(int vertices)
    {
        if (vertices <= _embeddedCapacity) return;
        ReleaseEmbeddedBuffers();
        int capacity = Math.Max(vertices, 6 * 64);
        uint bytes = (uint)(capacity * sizeof(GlyphVertex));
        _embeddedVertexBuf = SDL3.SDL.CreateGPUBuffer(_device,
            new SDL3.SDL.GPUBufferCreateInfo { Usage = SDL3.SDL.GPUBufferUsageFlags.Vertex, Size = bytes });
        _embeddedTransferBuf = SDL3.SDL.CreateGPUTransferBuffer(_device,
            new SDL3.SDL.GPUTransferBufferCreateInfo { Usage = SDL3.SDL.GPUTransferBufferUsage.Upload, Size = bytes });
        if (_embeddedVertexBuf == IntPtr.Zero || _embeddedTransferBuf == IntPtr.Zero)
            throw new InvalidOperationException($"preview vertex buffers: {SDL3.SDL.GetError()}");
        _embeddedCapacity = capacity;
    }

    // Copy pass.
    private void UploadEmbedded(IntPtr copyPass) =>
        SDL3.SDL.UploadToGPUBuffer(copyPass,
            new SDL3.SDL.GPUTransferBufferLocation { TransferBuffer = _embeddedTransferBuf, Offset = 0 },
            new SDL3.SDL.GPUBufferRegion
            {
                Buffer = _embeddedVertexBuf, Offset = 0, Size = (uint)(_embeddedVertexCount * sizeof(GlyphVertex)),
            },
            true);

    // Render pass.
    private void DrawEmbedded(IntPtr renderPass)
    {
        SDL3.SDL.BindGPUGraphicsPipeline(renderPass, _embeddedPipeline);
        var vertices = new SDL3.SDL.GPUBufferBinding { Buffer = _embeddedVertexBuf, Offset = 0 };
        SDL3.SDL.BindGPUVertexBuffers(renderPass, 0u, (IntPtr)(&vertices), 1u);
        foreach ((IntPtr texture, int first, int count) in _embeddedDraws)
        {
            var sampled = new SDL3.SDL.GPUTextureSamplerBinding { Texture = texture, Sampler = _embeddedSampler };
            SDL3.SDL.BindGPUFragmentSamplers(renderPass, 0u, (IntPtr)(&sampled), 1u);
            SDL3.SDL.DrawGPUPrimitives(renderPass, (uint)count, 1u, (uint)first, 0u);
        }
    }

    private void ReleaseEmbeddedBuffers()
    {
        if (_embeddedTransferBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTransferBuffer(_device, _embeddedTransferBuf); _embeddedTransferBuf = IntPtr.Zero; }
        if (_embeddedVertexBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUBuffer(_device, _embeddedVertexBuf); _embeddedVertexBuf = IntPtr.Zero; }
        _embeddedCapacity = 0;
    }

    private void ReleaseEmbeddedComposition()
    {
        ReleaseEmbeddedBuffers();
        if (_embeddedSampler != IntPtr.Zero) { SDL3.SDL.ReleaseGPUSampler(_device, _embeddedSampler); _embeddedSampler = IntPtr.Zero; }
        if (_embeddedPipeline != IntPtr.Zero) { SDL3.SDL.ReleaseGPUGraphicsPipeline(_device, _embeddedPipeline); _embeddedPipeline = IntPtr.Zero; }
        _embedded.Clear();
        _embeddedDraws.Clear();
    }
}
