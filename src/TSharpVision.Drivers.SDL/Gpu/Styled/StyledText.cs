namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>Weights of the UI text runs.</summary>
internal enum StyledFontWeight : byte
{
    Regular = 0,
    Semibold = 1,
    /// <summary>
    /// A window title in the theme's title face (<see cref="StyledTypography.HasTitleStyle"/>): its own size and
    /// weight, on the UI line's baseline. Without a title face it is the semibold UI face.
    /// </summary>
    Title = 2,
}

/// <summary>Vertical metrics of UI and title rasters (rows from the raster top).</summary>
internal readonly record struct StyledTextMetrics(int LineHeight, int Baseline, int CapTop, int TitleCapTop);

/// <summary>A pixel range of a text raster that holds colour glyphs (emoji): drawn untinted.</summary>
internal readonly record struct StyledColorSpan(int X0, int X1);

/// <summary>
/// One rasterised UI text run: straight-alpha RGBA, <see cref="Width"/> x <see cref="Height"/>, baseline at row
/// <see cref="Baseline"/>. Monochrome pixels are white coverage (tinted by the theme colour when drawn); the ranges in
/// <see cref="ColorSpans"/> hold colour glyphs and are drawn untinted. <see cref="HotkeyX0"/>..<see cref="HotkeyX1"/>
/// is the pixel range of the hotkey run (-1 when none or cut by the ellipsis).
/// </summary>
internal sealed record StyledTextRaster(
    byte[] Rgba, int Width, int Height, int Baseline, StyledColorSpan[] ColorSpans, int HotkeyX0, int HotkeyX1,
    bool Ellipsized);

/// <summary>
/// Shapes and rasterises whole UI text runs from model strings. Implemented over SDL_ttf by the renderer (render
/// thread only, like every SDL_ttf call); device-free tests use a fake.
/// </summary>
internal interface IStyledTextRasterizer
{
    /// <summary>Height of every raster in pixels (fits the drawable cell).</summary>
    int TextLineHeight { get; }

    /// <summary>Baseline row of every raster.</summary>
    int TextBaseline { get; }

    /// <summary>The cap-height top rows of UI and title rasters (default: the top of the line).</summary>
    StyledTextMetrics TextMetrics => new(TextLineHeight, TextBaseline, 0, 0);

    /// <summary>
    /// The raster of <paramref name="text"/> (no hotkey markup), at most <paramref name="maxWidth"/> pixels wide
    /// (wider text ends in an ellipsis; 0 = unbounded), with the pixel range of the UTF-16 run
    /// [<paramref name="hotkeyOffset"/>, +<paramref name="hotkeyLength"/>). Null when the text cannot be rasterised.
    /// </summary>
    StyledTextRaster? RasterizeText(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength);
}

/// <summary>Where a text run lives in <see cref="StyledTextAtlas"/>, and its metrics.</summary>
internal readonly record struct StyledTextSlot(
    float U0, float V0, float U1, float V1, int Width, int Height, int Baseline, int HotkeyX0, int HotkeyX1,
    StyledColorSpan[] ColorSpans, bool Ellipsized, bool Empty);

/// <summary>What the projection needs from the text path: layout metrics and cached atlas slots.</summary>
internal interface IStyledTextLayout
{
    int TextLineHeight { get; }
    int TextBaseline { get; }

    /// <summary>Line, baseline and cap-height rows of UI and title rasters (optical title centring).</summary>
    StyledTextMetrics TextMetrics => new(TextLineHeight, TextBaseline, 0, 0);

    /// <summary>Bumped whenever cached slots become invalid (the atlas was reset): a projection using them is stale.</summary>
    int Generation { get; }

    /// <summary>The slot of a run, rasterised on first use. False when the atlas is full (the caller resets and retries).</summary>
    bool TryGet(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength, out StyledTextSlot slot);

    /// <summary>Evicts every run.</summary>
    void Reset();
}

/// <summary>
/// RGBA8 atlas of UI text runs: shelf rows one text line high, each run takes its own width. Bounded: at most
/// <see cref="MaxEntries"/> keys; when a run does not fit, <see cref="TryGet"/> fails and the caller resets the atlas
/// (every slot evicted, <see cref="Generation"/> advances) and projects again. Theme changes never touch it (rasters are
/// white coverage, tinted when drawn); a font or density change builds a new atlas with its new pipeline. Keys contain
/// only the model text of non-secret roles (titles, labels, captions, items) — never an input value.
/// </summary>
internal sealed class StyledTextAtlas : IStyledTextLayout, IDisposable
{
    internal const int DefaultWidth = 2048;
    internal const int DefaultHeight = 1024;
    internal const int MaxEntries = 2048;

    private readonly IStyledTextRasterizer _rasterizer;
    private readonly IntPtr _device;
    private readonly byte[] _cpu;
    private readonly Dictionary<Key, StyledTextSlot> _slots = new();
    private int _shelfY, _shelfX, _shelfH;
    private int _dirtyY0 = int.MaxValue, _dirtyY1 = -1;
    private IntPtr _texture, _sampler, _transferBuf;
    private bool _disposed;

    private readonly record struct Key(string Text, StyledFontWeight Weight, int MaxWidth, int HotkeyOffset, int HotkeyLength);

    /// <summary>A CPU-only atlas (tests): slots and pixels work; <see cref="UploadIfDirty"/> must not be called.</summary>
    internal StyledTextAtlas(IStyledTextRasterizer rasterizer, int width = DefaultWidth, int height = DefaultHeight)
    {
        _rasterizer = rasterizer;
        Width = width;
        Height = height;
        _cpu = new byte[width * height * 4];
    }

    /// <summary>A GPU atlas: RGBA8 texture, nearest sampler (runs are drawn 1:1 at integer pixels), upload buffer.</summary>
    internal StyledTextAtlas(IntPtr device, IStyledTextRasterizer rasterizer) : this(rasterizer)
    {
        _device = device;
        try { CreateGpuResources(); }
        catch { Dispose(); throw; }
    }

    internal int Width { get; }
    internal int Height { get; }
    internal IntPtr Texture => _texture;
    internal IntPtr Sampler => _sampler;
    public int Generation { get; private set; }
    public int TextLineHeight => _rasterizer.TextLineHeight;
    public int TextBaseline => _rasterizer.TextBaseline;
    public StyledTextMetrics TextMetrics => _rasterizer.TextMetrics;

    /// <summary>Runs currently resident.</summary>
    internal int Count => _slots.Count;

    /// <summary>Runs rasterised so far (cache misses). Diagnostics.</summary>
    internal long Rasterized { get; private set; }

    /// <summary>Alpha of an atlas pixel (tests).</summary>
    internal byte AlphaAt(int x, int y) => _cpu[(y * Width + x) * 4 + 3];

    public bool TryGet(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength, out StyledTextSlot slot)
    {
        var key = new Key(text, weight, Math.Max(0, maxWidth), hotkeyOffset, hotkeyLength);
        if (_slots.TryGetValue(key, out slot)) return true;
        if (_slots.Count >= MaxEntries) { slot = default; return false; }

        Rasterized++;
        StyledTextRaster? raster = _rasterizer.RasterizeText(text, weight, key.MaxWidth, hotkeyOffset, hotkeyLength);
        if (raster == null || raster.Width <= 0 || raster.Height <= 0)
        {
            slot = new StyledTextSlot(0, 0, 0, 0, 0, _rasterizer.TextLineHeight, _rasterizer.TextBaseline, -1, -1, [], false, Empty: true);
            _slots[key] = slot;
            return true;
        }
        int w = Math.Min(raster.Width, Width), h = Math.Min(raster.Height, Height);
        // A shelf is as tall as its tallest run (an earlier version advanced by the new run's height, which only works
        // while every run has the same height; identical placement when they do).
        if (_shelfX + w > Width) { _shelfY += Math.Max(_shelfH, h); _shelfX = 0; _shelfH = 0; }
        if (_shelfY + h > Height) { slot = default; return false; }

        int x0 = _shelfX, y0 = _shelfY;
        for (int y = 0; y < h; y++)
            raster.Rgba.AsSpan(y * raster.Width * 4, w * 4).CopyTo(_cpu.AsSpan(((y0 + y) * Width + x0) * 4));
        _shelfX += w + 1;   // one transparent column between runs: nearest sampling never bleeds
        _shelfH = Math.Max(_shelfH, h);
        _dirtyY0 = Math.Min(_dirtyY0, y0);
        _dirtyY1 = Math.Max(_dirtyY1, y0 + h);
        float iw = 1f / Width, ih = 1f / Height;
        slot = new StyledTextSlot(x0 * iw, y0 * ih, (x0 + w) * iw, (y0 + h) * ih, w, h, raster.Baseline,
            raster.HotkeyX0, raster.HotkeyX1, raster.ColorSpans, raster.Ellipsized, Empty: false);
        _slots[key] = slot;
        return true;
    }

    public void Reset()
    {
        _slots.Clear();
        Array.Clear(_cpu);
        _shelfX = _shelfY = _shelfH = 0;
        _dirtyY0 = 0;
        _dirtyY1 = Height;
        Generation++;
    }

    private void CreateGpuResources()
    {
        var texInfo = new SDL3.SDL.GPUTextureCreateInfo
        {
            Type = SDL3.SDL.GPUTextureType.TextureType2D,
            Format = SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm,
            Usage = SDL3.SDL.GPUTextureUsageFlags.Sampler,
            Width = (uint)Width,
            Height = (uint)Height,
            LayerCountOrDepth = 1,
            NumLevels = 1,
            SampleCount = SDL3.SDL.GPUSampleCount.SampleCount1,
        };
        _texture = SDL3.SDL.CreateGPUTexture(_device, in texInfo);
        var samplerInfo = new SDL3.SDL.GPUSamplerCreateInfo
        {
            MinFilter = SDL3.SDL.GPUFilter.Nearest,
            MagFilter = SDL3.SDL.GPUFilter.Nearest,
            MipmapMode = SDL3.SDL.GPUSamplerMipmapMode.Nearest,
            AddressModeU = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
            AddressModeV = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
            AddressModeW = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
        };
        _sampler = SDL3.SDL.CreateGPUSampler(_device, in samplerInfo);
        var xferInfo = new SDL3.SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUTransferBufferUsage.Upload,
            Size = (uint)_cpu.Length,
        };
        _transferBuf = SDL3.SDL.CreateGPUTransferBuffer(_device, in xferInfo);
        if (_texture == IntPtr.Zero || _sampler == IntPtr.Zero || _transferBuf == IntPtr.Zero)
            throw new InvalidOperationException($"styled text atlas: {SDL3.SDL.GetError()}");
        _dirtyY0 = 0;
        _dirtyY1 = Height;
    }

    /// <summary>Uploads the rows changed since the last upload. Must be called while a copy pass is open.</summary>
    internal unsafe void UploadIfDirty(IntPtr copyPass)
    {
        if (_dirtyY1 < 0 || copyPass == IntPtr.Zero || _transferBuf == IntPtr.Zero) return;
        int y0 = Math.Clamp(_dirtyY0, 0, Height), y1 = Math.Clamp(_dirtyY1, y0, Height);
        if (y1 <= y0) { _dirtyY0 = int.MaxValue; _dirtyY1 = -1; return; }
        int bytes = (y1 - y0) * Width * 4;
        IntPtr mapped = SDL3.SDL.MapGPUTransferBuffer(_device, _transferBuf, true);
        if (mapped == IntPtr.Zero) throw new InvalidOperationException($"styled text atlas upload: {SDL3.SDL.GetError()}");
        _cpu.AsSpan(y0 * Width * 4, bytes).CopyTo(new Span<byte>((void*)mapped, bytes));
        SDL3.SDL.UnmapGPUTransferBuffer(_device, _transferBuf);
        var src = new SDL3.SDL.GPUTextureTransferInfo
        {
            TransferBuffer = _transferBuf, Offset = 0, PixelsPerRow = (uint)Width, RowsPerLayer = (uint)(y1 - y0),
        };
        var dst = new SDL3.SDL.GPUTextureRegion
        {
            Texture = _texture, MipLevel = 0, Layer = 0, X = 0, Y = (uint)y0, Z = 0, W = (uint)Width, H = (uint)(y1 - y0), D = 1,
        };
        // No cycling: a partial upload must keep the rest of the atlas (as ClusterAtlas).
        SDL3.SDL.UploadToGPUTexture(copyPass, in src, in dst, false);
        _dirtyY0 = int.MaxValue;
        _dirtyY1 = -1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _slots.Clear();
        if (_device == IntPtr.Zero) return;
        if (_transferBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTransferBuffer(_device, _transferBuf); _transferBuf = IntPtr.Zero; }
        if (_sampler != IntPtr.Zero) { SDL3.SDL.ReleaseGPUSampler(_device, _sampler); _sampler = IntPtr.Zero; }
        if (_texture != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTexture(_device, _texture); _texture = IntPtr.Zero; }
    }
}
