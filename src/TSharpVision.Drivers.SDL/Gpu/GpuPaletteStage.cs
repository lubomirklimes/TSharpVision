using System.Numerics;
using System.Runtime.InteropServices;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>Which stage applied the physical palette to the last frame (diagnostics and tests).</summary>
internal enum GpuPaletteStageKind
{
    /// <summary>Default palette: nothing applied (identity, no pass).</summary>
    None,
    /// <summary>The final-frame pass: the whole composed picture, once.</summary>
    FinalFrame,
    /// <summary>Explicit fallback when the final-frame pass is unavailable: the 1.2 per-cell table (classic and Keep cells only).</summary>
    CellTable,
}

/// <summary>
/// Fragment uniforms of <c>PhysicalPaletteFrag.hlsl</c>: <c>V0</c> (viewport w, h, 1/w, 1/h) and the 64 lattice
/// nodes of <see cref="GpuPhysicalPalette.LatticeNodes"/>. 1040 bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct GpuPaletteUniforms
{
    public const int SizeInBytes = 16 + GpuPhysicalPalette.LatticeNodeCount * 16;

    public Vector4 V0;
    public fixed float Nodes[GpuPhysicalPalette.LatticeNodeCount * 4];

    public static GpuPaletteUniforms Build(GpuPhysicalPalette palette, int viewportWidth, int viewportHeight)
    {
        float w = Math.Max(1, viewportWidth), h = Math.Max(1, viewportHeight);
        var u = new GpuPaletteUniforms { V0 = new Vector4(w, h, 1f / w, 1f / h) };
        Span<Vector4> nodes = MemoryMarshal.Cast<float, Vector4>(new Span<float>(u.Nodes, GpuPhysicalPalette.LatticeNodeCount * 4));
        palette.WriteShaderNodes(nodes);
        return u;
    }
}

/// <summary>
/// GPU resources of the final-frame physical palette pass, owned by <see cref="TerminalGpuPipeline"/> and
/// created lazily on the first non-Default frame, outside any render pass: one pipeline (<c>PostVert</c> +
/// <c>PhysicalPaletteFrag</c>, opaque), one nearest clamp sampler and one viewport-sized texture in the swapchain format
/// (ColorTarget | Sampler; recreated on resize). <c>Default</c> never creates or touches any of it. A creation failure is
/// logged once, recorded in <see cref="UnavailableReason"/>, and the caller falls back to the 1.2 cell table.
/// </summary>
internal sealed unsafe class GpuPaletteStage : IDisposable
{
    internal const string FragmentShaderResource = GpuPostEffectCatalog.ShaderResourcePrefix + "PhysicalPaletteFrag.spv";

    private static int s_liveResources;

    /// <summary>Palette-stage GPU objects alive in the process (all instances). Tests.</summary>
    internal static int TotalLiveResources => Volatile.Read(ref s_liveResources);

    private readonly IntPtr _device;
    private readonly SDL3.SDL.GPUTextureFormat _format;
    private readonly GpuShaderLoader _loadShader;
    private IntPtr _pipeline;
    private IntPtr _sampler;
    private IntPtr _texture;
    private int _textureWidth, _textureHeight;
    private bool _failed;
    private bool _disposed;
    private int _liveResources;

    internal GpuPaletteStage(IntPtr device, SDL3.SDL.GPUTextureFormat format, GpuShaderLoader loadShader)
    {
        _device     = device;
        _format     = format;
        _loadShader = loadShader;
    }

    internal IntPtr Pipeline => _pipeline;
    internal IntPtr Sampler  => _sampler;
    internal IntPtr Texture  => _texture;
    internal (int Width, int Height) TextureSize => (_textureWidth, _textureHeight);
    internal int TextureCreations { get; private set; }
    internal int LiveResources => _liveResources;
    internal string? UnavailableReason { get; private set; }

    /// <summary>Makes the next preparation fail. Tests only.</summary>
    internal bool SimulateFailureForTesting { get; set; }

    /// <summary>
    /// Outside any pass: makes sure the pipeline, the sampler and a <paramref name="width"/> x
    /// <paramref name="height"/> texture exist. False when the stage cannot be used (the caller falls back).
    /// </summary>
    internal bool Prepare(int width, int height)
    {
        if (_disposed || _failed || width <= 0 || height <= 0) return false;
        try
        {
            if (SimulateFailureForTesting)
                throw new InvalidOperationException("physical palette stage disabled for testing");
            if (_pipeline == IntPtr.Zero) { _pipeline = CreatePipeline(); Track(+1); }
            if (_sampler == IntPtr.Zero) CreateSampler();
            if (_texture == IntPtr.Zero || width != _textureWidth || height != _textureHeight)
                CreateTexture(width, height);
            return true;
        }
        catch (Exception ex) when (!GpuDeviceLoss.In(ex))
        {
            _failed = true;
            UnavailableReason = ex.Message;
            Console.Error.WriteLine(
                $"[SDLGpu] Final-frame physical palette unavailable ({ex.Message}); using the 1.2 per-cell table (classic cells only).");
            ReleaseAll();
            return false;
        }
    }

    private void Track(int delta)
    {
        _liveResources += delta;
        Interlocked.Add(ref s_liveResources, delta);
    }

    private IntPtr CreatePipeline()
    {
        IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero;
        try
        {
            vs = _loadShader(GpuPostProcess.VertexShaderResource, SDL3.ShaderCross.ShaderStage.Vertex, 0, 0);
            ps = _loadShader(FragmentShaderResource, SDL3.ShaderCross.ShaderStage.Fragment, 1, 1);
            var colorTarget = new SDL3.SDL.GPUColorTargetDescription { Format = _format, BlendState = default };
            var info = new SDL3.SDL.GPUGraphicsPipelineCreateInfo
            {
                VertexShader     = vs,
                FragmentShader   = ps,
                PrimitiveType    = SDL3.SDL.GPUPrimitiveType.TriangleList,
                VertexInputState = default,
                TargetInfo = new SDL3.SDL.GPUGraphicsPipelineTargetInfo
                {
                    ColorTargetDescriptions = (IntPtr)(&colorTarget),
                    NumColorTargets         = 1,
                },
            };
            IntPtr p = SDL3.SDL.CreateGPUGraphicsPipeline(_device, in info);
            if (p == IntPtr.Zero)
                throw new InvalidOperationException($"CreateGPUGraphicsPipeline (physical palette) failed: {SDL3.SDL.GetError()}");
            return p;
        }
        finally
        {
            if (vs != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, vs);
            if (ps != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, ps);
        }
    }

    private void CreateSampler()
    {
        var info = new SDL3.SDL.GPUSamplerCreateInfo
        {
            MinFilter    = SDL3.SDL.GPUFilter.Nearest,
            MagFilter    = SDL3.SDL.GPUFilter.Nearest,
            MipmapMode   = SDL3.SDL.GPUSamplerMipmapMode.Nearest,
            AddressModeU = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
            AddressModeV = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
            AddressModeW = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
        };
        _sampler = SDL3.SDL.CreateGPUSampler(_device, in info);
        if (_sampler == IntPtr.Zero)
            throw new InvalidOperationException($"CreateGPUSampler (physical palette) failed: {SDL3.SDL.GetError()}");
        Track(+1);
    }

    private void CreateTexture(int width, int height)
    {
        ReleaseTexture();
        var info = new SDL3.SDL.GPUTextureCreateInfo
        {
            Type              = SDL3.SDL.GPUTextureType.TextureType2D,
            Format            = _format,
            Usage             = SDL3.SDL.GPUTextureUsageFlags.ColorTarget | SDL3.SDL.GPUTextureUsageFlags.Sampler,
            Width             = (uint)width,
            Height            = (uint)height,
            LayerCountOrDepth = 1,
            NumLevels         = 1,
            SampleCount       = SDL3.SDL.GPUSampleCount.SampleCount1,
        };
        _texture = SDL3.SDL.CreateGPUTexture(_device, in info);
        if (_texture == IntPtr.Zero)
            throw new InvalidOperationException($"CreateGPUTexture (physical palette {width}x{height}) failed: {SDL3.SDL.GetError()}");
        _textureWidth  = width;
        _textureHeight = height;
        TextureCreations++;
        Track(+1);
    }

    private void ReleaseTexture()
    {
        if (_texture == IntPtr.Zero) return;
        SDL3.SDL.ReleaseGPUTexture(_device, _texture);
        _texture = IntPtr.Zero;
        _textureWidth = _textureHeight = 0;
        Track(-1);
    }

    private void ReleaseAll()
    {
        ReleaseTexture();
        if (_sampler != IntPtr.Zero) { SDL3.SDL.ReleaseGPUSampler(_device, _sampler); _sampler = IntPtr.Zero; Track(-1); }
        if (_pipeline != IntPtr.Zero) { SDL3.SDL.ReleaseGPUGraphicsPipeline(_device, _pipeline); _pipeline = IntPtr.Zero; Track(-1); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseAll();
    }
}
