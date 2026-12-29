using System.Diagnostics;
using TSharpVision.Config;
using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Graphics;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Rendering.PixelAnalysis;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// SDL_GPU renderer for TSharpVision.
///
/// Everything runs on the thread that created the window (see SDLGpuRenderer.Presentation.cs, which owns the frame
/// lifecycle). A frame is drawn by the shader pipeline (<see cref="TerminalGpuPipeline"/>); without one the cells are
/// composed into a CPU-side RGBA8 buffer, uploaded to a screen texture and copied 1:1 into the swapchain image.
/// </summary>
internal sealed partial class SDLGpuRenderer : IRenderer, IDisposable, IGpuGlyphSource, IGpuClusterSource
{
    private const int DefaultFontPtSize   = 20;

    private readonly IntPtr  _window;
    private readonly SDLGpuOptions _options;
    private readonly SDLGpuPerformanceDiagnostics _diag;

    // Font params (passed in from SDLGpuDriver / ScreenDriverFactory)
    private readonly SdlBaseFontOptions _baseOptions;
    private readonly int?    _fontSize;
    private readonly FontFitMode _fontFit;

    // The base font, resolved once by the first LoadFont: a bitmap (.tvf) font and the cell it owns, or TrueType.
    // With a bitmap base the TrueType face (_font, _fontPath) is the outline fallback, opened at a size that fits the
    // bitmap cell, and may be absent (_fontPath empty). _baseCells draws the bitmap font's characters into the cell.
    private SdlBaseFont _baseFont = SdlBaseFont.TrueType;
    private bool _baseResolved;
    private SdlTvfCellMasks? _baseCells;
    private int _outlineCellWidth, _outlineCellHeight;   // the outline face's own cell at the configured size (1x)

    // Font / cell metrics (populated in Initialize)
    private IntPtr _font       = IntPtr.Zero;
    private IntPtr _symbolFont = IntPtr.Zero;
    private string? _symbolFontPath;

    // Font glyph → cell mask, shared placement with SDLRenderer.
    private SdlCellGlyphRasterizer? _cellGlyphs;

    // Grapheme clusters (lead cells): one primary font per cluster, shared with SDLRenderer.
    private SdlClusterRasterizer? _clusters;
    private bool _colorGlyphs;

    /// <summary>The cluster rasteriser (font chain, fitted sizes, counters) for qualification.</summary>
    internal SdlClusterRasterizer? ClustersForTesting => _clusters;

    /// <summary>
    /// True when the last font load found a colour emoji font whose reference glyph rasterised in colour. Written when
    /// the font loads (initialisation or a cell change).
    /// </summary>
    internal bool ColorGlyphsAvailable => _colorGlyphs;
    private string _fontPath = string.Empty;
    private int    _cellWidth  = 8;
    private int    _cellHeight = 16;
    private int    _underlineHeight = SdlCellMetrics.LogicalUnderlineHeight;
    private int    _ascent;

    // Cell size at 1× (measured once from the configured font size) and at the active pixel
    // density. _cellWidth/_cellHeight are the drawable-pixel cell that is drawn with.
    private int            _logicalCellWidth;
    private int            _logicalCellHeight;
    private SdlCellMetrics _metrics;

    // Pixel density: requested by the driver, pinned with each submitted frame and applied before the first frame pinned
    // with it is drawn (ApplyFrameCell re-rasterises the font and rebuilds the atlas at the new size).
    private float _requestedDensity = 1f;
    private float          _activeDensity    = 1f;

    // Physical palette and display effect: set by the driver, pinned with each submitted frame.
    private GpuPhysicalPalette _physicalPalette = GpuPhysicalPalette.Default;
    private GpuDisplayEffect   _displayEffect   = GpuDisplayEffect.Default;

    /// <summary>
    /// Physical palette. A non-Default palette is applied once to the whole composed frame (shader: the
    /// final-frame pass of <see cref="TerminalGpuPipeline"/>; CPU fallback: <see cref="GpuPhysicalPalette.TransformRgba"/>
    /// after graphics, before Scanlines); the source layers always use the VGA table. Default is the identity and is
    /// never run. Takes effect on the next submitted frame, which pins it.
    /// </summary>
    internal GpuPhysicalPalette PhysicalPalette
    {
        get => _physicalPalette;
        set => _physicalPalette = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Display effect applied after the grid is drawn. Scanlines (see <see cref="GpuScanlineGeometry"/>):
    /// by the shader pipeline as a third, lazily created blended pass, and by the CPU fallback on the
    /// composited pixels. Post-process effects (<see cref="GpuPostEffectCatalog"/>): by the shader
    /// pipeline through an offscreen texture; the CPU fallback renders them as Default (see
    /// <see cref="PresentedEffect"/>). Takes effect on the next submitted frame, which pins it.
    /// Changing it rebuilds no font or atlas.
    /// </summary>
    internal GpuDisplayEffect DisplayEffect
    {
        get => _displayEffect;
        set => _displayEffect = value;
    }

    /// <summary>Which stage applied the physical palette to the last presented frame. Diagnostics and tests.</summary>
    internal GpuPaletteStageKind PresentedPaletteStage => _presentedPaletteStage;
    private GpuPaletteStageKind _presentedPaletteStage = GpuPaletteStageKind.None;

    // Pixel graphics layers (IPixelGraphicsDriver). The driver publishes an immutable frame; SubmitFrame pins it
    // with the cells, so text and graphics of one presented frame always belong together.
    private PixelGraphicsFrame _graphicsFrame = PixelGraphicsFrame.Empty;
    private readonly List<DeviceRect> _graphicsRects = new();

    /// <summary>The layers the next submitted frame shows. Set by the driver.</summary>
    internal PixelGraphicsFrame GraphicsFrame
    {
        get => _graphicsFrame;
        set => _graphicsFrame = value ?? PixelGraphicsFrame.Empty;
    }

    // Logical layer coordinates to drawable pixels at the density that is drawn with.
    private PixelScale GraphicsScale =>
        new(_metrics.LogicalWidth > 0 ? _metrics.LogicalWidth : _cellWidth,
            _metrics.LogicalHeight > 0 ? _metrics.LogicalHeight : _cellHeight,
            _cellWidth, _cellHeight);

    /// <summary>Graphics pass instances (one per drawn primitive) of the last shader frame. Tests.</summary>
    internal int LastGraphicsInstanceCount => _termPipeline?.LastGraphicsInstanceCount ?? 0;

    /// <summary>Non-null when the shader graphics pass could not be created. Diagnostics and tests.</summary>
    internal string? GraphicsUnavailableReason => _termPipeline?.GraphicsUnavailableReason;

    /// <summary>
    /// Non-null when Scanlines was requested but the shader pipeline could not create its pass;
    /// frames then render without the effect (logged once to stderr). Diagnostics and tests.
    /// </summary>
    internal string? ScanlinesUnavailableReason => _termPipeline?.ScanlinesUnavailableReason;

    /// <summary>
    /// Non-null when a post-process effect (Glow, ...) was requested but its offscreen texture,
    /// sampler or pipeline could not be created; frames then render Default (logged once to
    /// stderr). Diagnostics and tests.
    /// </summary>
    internal string? PostProcessUnavailableReason => _termPipeline?.PostProcessUnavailableReason;

    // What the last presented frame drew.
    private GpuDisplayEffect _presentedEffect = GpuDisplayEffect.Default;

    /// <summary>
    /// The display effect the last presented frame actually drew: <see cref="DisplayEffect"/>, or
    /// <see cref="GpuDisplayEffect.Default"/> when that effect is unavailable, not implemented yet,
    /// or not supported by the CPU-compositing fallback (post-process effects).
    /// </summary>
    internal GpuDisplayEffect PresentedEffect => _presentedEffect;

    // One stderr line the first time the CPU fallback is asked for a post-process effect.
    private bool _cpuPostFallbackLogged;

    /// <summary>What the CPU-compositing fallback draws for <paramref name="effect"/>: post effects become Default.</summary>
    internal static GpuDisplayEffect CpuFallbackEffect(GpuDisplayEffect effect) =>
        GpuDisplayEffects.IsPostProcess(effect) ? GpuDisplayEffect.Default : effect;

    /// <summary>The shader pipeline, when active. Native qualification only.</summary>
    internal TerminalGpuPipeline? PipelineForTesting => _termPipeline;

    /// <summary>Cell width in drawable pixels at the density the renderer was initialised with.</summary>
    public int CellWidth  => _cellWidth;
    /// <summary>Cell height in drawable pixels at the density the renderer was initialised with.</summary>
    public int CellHeight => _cellHeight;

    /// <summary>Logical (1×) and drawable cell size after <see cref="Initialize"/>.</summary>
    internal SdlCellMetrics Metrics => _metrics;

    // GPU device
    private IntPtr _device      = IntPtr.Zero;
    private bool   _windowClaimed;
    private SDL3.SDL.GPUTextureFormat _targetFormat; // of everything a frame is drawn into: the window's images and captures
    private bool   _disposed;
    private bool   _shaderCrossReady; // this renderer counts among s_shaderCrossUsers

    // SDL_shadercross is process-wide and does not count its users: the last renderer that closes ends it.
    private static readonly Lock s_shaderCrossGate = new();
    private static int s_shaderCrossUsers;

    private void StartShaderCross()
    {
        if (_shaderCrossReady || Host is { ProvidesShaderCross: true }) return;
        lock (s_shaderCrossGate)
        {
            if (s_shaderCrossUsers == 0 && !SDL3.ShaderCross.Init())
                throw new InvalidOperationException($"[SDLGpu] SDL_ShaderCross_Init failed: {SDL3.SDL.GetError()}");
            s_shaderCrossUsers++;
            _shaderCrossReady = true;
        }
    }

    private void EndShaderCross()
    {
        if (!_shaderCrossReady) return;
        lock (s_shaderCrossGate)
        {
            if (--s_shaderCrossUsers == 0) SDL3.ShaderCross.Quit();
            _shaderCrossReady = false;
        }
    }

    private string _backend     = "(unknown)";

    public string Backend => _backend;

    // Persistent GPU "screen texture" + upload transfer buffer; re-created on resize.
    private IntPtr _screenTex   = IntPtr.Zero;
    private IntPtr _transferBuf = IntPtr.Zero;
    private uint   _screenTexW;
    private uint   _screenTexH;

    // CPU pixel buffer for screen compositing (RGBA8: R=byte 0, G=1, B=2, A=3).
    private byte[] _cpuPixels = Array.Empty<byte>();

    // Cursor state
    private int    _cursorX;
    private int    _cursorY;
    private ushort _cursorType;

    // Glyph alpha cache: GpuGlyphKey → alpha-only byte[cellW×cellH] (or null).
    // Colour is excluded from the key — it is applied by the shader — so one cached shape serves
    // all 16 VGA colours.
    private readonly Dictionary<GpuGlyphKey, byte[]?> _glyphCache = new();

    // GPU shader pipeline (shader-based, replaces CPU compositing when available).
    private TerminalGpuPipeline? _termPipeline;
    private bool _ttfInitialized;

    // Cell-sized CP437 B0-DF bitmaps, built in LoadFont. Same generator and shading mode as
    // SDLRenderer, so both back-ends draw identical bitmaps.
    private CellGlyphBitmapCache _generatedGlyphs = null!;

    // ─────────────────────────────────────────────────────────────────────────
    // Construction
    // ─────────────────────────────────────────────────────────────────────────

    internal SDLGpuRenderer(IntPtr window, SDLGpuOptions options)
        : this(window, options, null, null, FontFitMode.Condense, new SDLGpuPerformanceDiagnostics(options)) { }

    internal SDLGpuRenderer(IntPtr window, SDLGpuOptions options, string? fontName, int? fontSize)
        : this(window, options, fontName, fontSize, FontFitMode.Condense, new SDLGpuPerformanceDiagnostics(options)) { }

    internal SDLGpuRenderer(IntPtr window, SDLGpuOptions options, string? fontName, int? fontSize, FontFitMode fontFit)
        : this(window, options, fontName, fontSize, fontFit, new SDLGpuPerformanceDiagnostics(options)) { }

    // Used by unit tests with injectable diagnostics.
    internal SDLGpuRenderer(IntPtr window, SDLGpuOptions options, SDLGpuPerformanceDiagnostics diag)
        : this(window, options, null, null, FontFitMode.Condense, diag) { }

    private SDLGpuRenderer(
        IntPtr window, SDLGpuOptions options,
        string? fontName, int? fontSize, FontFitMode fontFit,
        SDLGpuPerformanceDiagnostics diag)
    {
        _window   = window;
        _options  = options;
        _baseOptions = new SdlBaseFontOptions(fontName, fontSize);
        _fontSize = fontSize;
        _fontFit  = fontFit;
        _diag     = diag;
    }

    /// <summary>
    /// The driver's constructor: the base font settings (<c>[graphics] fontName/fontSize</c>, <c>[sdl] fontScale</c>,
    /// <c>[sdl] graphicGlyphs</c> and their environment overrides) and the fit mode.
    /// </summary>
    internal SDLGpuRenderer(IntPtr window, SDLGpuOptions options, SdlBaseFontOptions baseFont, FontFitMode fontFit)
        : this(window, options, baseFont.FontName, baseFont.FontSize, fontFit, new SDLGpuPerformanceDiagnostics(options))
    {
        _baseOptions = baseFont;
    }

    /// <summary>The resolved base font (TrueType, or a bitmap font and its grid). Valid after the first font load.</summary>
    internal SdlBaseFont BaseFont => _baseFont;

    /// <summary>The bitmap base font's cell masks at the current cell, or null for a TrueType base. Tests.</summary>
    internal SdlTvfCellMasks? BaseCellsForTesting => _baseCells;

    /// <summary>
    /// Test seam: the outline (TrueType) face used beside a bitmap base font. Null: the default system monospace
    /// probe. An empty string: no outline face at all (as on a system without a monospace TrueType font).
    /// </summary>
    internal string? OutlineFontPathForTesting { get; init; }

    /// <summary>How text is fitted into the cell (<c>[graphics] fontFit</c>).</summary>
    internal FontFitMode FontFit => _fontFit;

    /// <summary>The shared glyph rasteriser (fit mode, common text size, baseline) for qualification.</summary>
    internal SdlCellGlyphRasterizer? GlyphsForTesting => _cellGlyphs;

    // ─────────────────────────────────────────────────────────────────────────
    // Font probing / metrics
    // ─────────────────────────────────────────────────────────────────────────
    // Font path lookup lives in SdlFontLocator and cell metrics in SdlFontMetrics, shared with
    // SDLRenderer and the glyph-diagnostic tool.

    private void TryAddSymbolFallback(SdlGpuFontSet set, float ptSize, string prefix)
    {
        string? symbolPath = SdlFontLocator.ProbeSymbolFontPath();
        if (symbolPath == null) return;

        SdlNativeCalls.Record("TTF_OpenFont");
        set.SymbolFont = SDL3.TTF.OpenFont(symbolPath, ptSize);
        if (set.SymbolFont == IntPtr.Zero) return;

        SDL3.TTF.AddFallbackFont(set.Font, set.SymbolFont);
        set.SymbolFontPath = symbolPath;
        if (_options.DiagnosticsEnabled)
            Console.Error.WriteLine($"{prefix}symbolFallback='{symbolPath}'");
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Initialize / diagnostics
    // ─────────────────────────────────────────────────────────────────────────

    private const SDL3.SDL.GPUShaderFormat AllShaderFormats =
        SDL3.SDL.GPUShaderFormat.Private  |
        SDL3.SDL.GPUShaderFormat.SPIRV    |
        SDL3.SDL.GPUShaderFormat.DXBC     |
        SDL3.SDL.GPUShaderFormat.DXIL     |
        SDL3.SDL.GPUShaderFormat.MSL      |
        SDL3.SDL.GPUShaderFormat.MetalLib;

    public void Initialize()
    {
        try { InitializeDevice(); }
        catch (Exception ex) when (GpuDeviceLoss.In(ex))
        {
            _deviceLost ??= ex.Message; // Dispose leaves the device alone
            throw;
        }
    }

    private void InitializeDevice()
    {
        _ownerThread = Environment.CurrentManagedThreadId; // the driver creates the window on this thread just before
        if (Host != null) { BorrowDevice(Host); return; }

        // GPU device
        string? backendName = _options.Backend switch
        {
            "metal"      => "metal",
            "vulkan"     => "vulkan",
            "direct3d12" => "direct3d12",
            "d3d12"      => "direct3d12",
            { } other    => other,
            null         => null,
        };

        if (StartupFaultForTesting == SdlGpuStartupFault.Device)
            throw GpuUnavailable(backendName, "[SDLGpu] SDL_CreateGPUDevice failed: simulated for testing");
        _device = SDL3.SDL.CreateGPUDevice(AllShaderFormats, debugMode: false, backendName);
        if (_device == IntPtr.Zero)
            throw GpuUnavailable(backendName, $"[SDLGpu] SDL_CreateGPUDevice failed: {SDL3.SDL.GetError()}");

        _backend = SDL3.SDL.GetGPUDeviceDriver(_device) ?? "(unknown)";

        if (_options.AllowedFramesInFlight is uint frames)
        {
            if (!SDL3.SDL.SetGPUAllowedFramesInFlight(_device, frames))
                Console.Error.WriteLine(
                    $"[SDLGpu] SetGPUAllowedFramesInFlight({frames}) failed: {SDL3.SDL.GetError()}");
        }

        if (StartupFaultForTesting == SdlGpuStartupFault.ClaimWindow)
            throw GpuUnavailable(backendName, "[SDLGpu] SDL_ClaimWindowForGPUDevice failed: simulated for testing");
        SdlNativeCalls.Record("SDL_ClaimWindowForGPUDevice");
        if (!SDL3.SDL.ClaimWindowForGPUDevice(_device, _window))
            throw GpuUnavailable(backendName, $"[SDLGpu] SDL_ClaimWindowForGPUDevice failed: {SDL3.SDL.GetError()}");
        _windowClaimed = true;
        // Fixed from here on: every mode that is set later keeps the SDR composition, and with it the format.
        _targetFormat = SDL3.SDL.GetGPUSwapchainTextureFormat(_device, _window);

        if (_options.PresentMode is SDL3.SDL.GPUPresentMode presentMode)
            ApplyPresentMode(presentMode);

        // Font, rasterised at the window's native pixel density.
        float density = SdlDisplayScale.Query(_window).Density;
        LoadFont(density);
        _activeDensity    = _metrics.Density;
        _requestedDensity = _metrics.Density;

        // GPU shader pipeline (optional; falls back to CPU compositing on failure)
        TryCreateGpuPipeline();
    }

    /// <summary>Test seam: fail startup at this stage; None in normal use.</summary>
    internal SdlGpuStartupFault StartupFaultForTesting { get; init; }

    // No device or swapchain: a reason to fall back to the SDL renderer, unless the user forced a GPU backend.
    private static InvalidOperationException GpuUnavailable(string? forcedBackend, string message) =>
        forcedBackend is null ? new SdlGpuUnavailableException(message) : new InvalidOperationException(
            $"{message} (backend '{forcedBackend}' was requested by TSHARPVISION_SDLGPU_BACKEND or [sdl] backend; " +
            "SDL knows vulkan, direct3d12 and metal, as far as the system provides them)");

    private void TryCreateGpuPipeline()
    {
        // A bitmap base font draws without an outline face; a TrueType base needs its face.
        if (_font == IntPtr.Zero && _baseCells == null) return;
        try
        {
            _termPipeline = CreateGpuPipeline();
            if (_options.DiagnosticsEnabled)
                Console.Error.WriteLine("[SDLGpu] GPU pipeline active (shader-based rendering).");
        }
        catch (Exception ex) when (!GpuDeviceLoss.In(ex))
        {
            Console.Error.WriteLine(
                $"[SDLGpu] GPU pipeline unavailable ({ex.Message}); using CPU compositing.");
            _termPipeline = null;
        }
    }

    // For the screen's cell as the fields name it now.
    private TerminalGpuPipeline CreateGpuPipeline()
    {
        if (SimulatePipelineFailureForTesting)
            throw new InvalidOperationException("shader pipeline disabled by native-pixel qualification");
        StartShaderCross();
        return new TerminalGpuPipeline(
            _device, _targetFormat, _cellWidth, _cellHeight,
            glyphSource: this, underlineHeight: _underlineHeight);
    }

    // Set when a command buffer with recorded uploads (atlases, preview pictures) was not executed: SDL cancelled it, or
    // its submission failed. What the pipelines believe to be on the GPU may not be there, so they are built again.
    private bool _uploadsLost;

    // The same cell and fonts, new GPU resources.
    private void RebuildPipeline()
    {
        SDL3.SDL.WaitForGPUIdle(_device);
        ReleaseEmbedded();
        ReleaseCellFace();
        TerminalGpuPipeline? old = _termPipeline;
        _termPipeline = null;
        _uploadsLost = false;
        old?.Dispose();
        if (old != null) TryCreateGpuPipeline(); // the CPU fallback stays what it is
    }

    /// <summary>
    /// Opens the configured font for <paramref name="density"/>. The cell's logical size comes from
    /// the font at its configured point size (measured once); glyphs are rasterised from a handle at
    /// <c>pointSize × density</c> into the drawable-pixel cell, so text keeps its visual size and is
    /// rendered natively instead of being magnified by the compositor.
    /// </summary>
    private void LoadFont(float density) => LoadFont(density, _activeGrid);

    /// <summary>
    /// As <see cref="LoadFont(float)"/> for the cell of <paramref name="themeGrid"/> (a theme font that owns the grid),
    /// else the base font's cell. A TrueType base without a theme grid takes exactly the legacy path: the cell from the
    /// face at its configured size, glyphs at <c>pointSize x density</c>. Every other cell is a bitmap grid
    /// (<see cref="SdlBitmapGrid"/>) and the outline face is opened at a size that fits it.
    /// </summary>
    private void LoadFont(float density, SdlBitmapGrid? themeGrid)
    {
        AdoptFontSet(BuildFontSet(density, themeGrid, preview: false));
    }

    // The set becomes the screen's; the caller has released or keeps the one before.
    private void AdoptFontSet(SdlGpuFontSet set)
    {
        // TV20-R2c: the screen's fields are its font set's; a preview surface may build a set of its own the same way.
        _fontSet         = set;
        _metrics         = set.Metrics;
        _cellWidth       = set.CellWidth;
        _cellHeight      = set.CellHeight;
        _underlineHeight = set.UnderlineHeight;
        _activeGrid      = set.ThemeGrid;
        _gridBaseline    = set.GridBaseline;
        _font            = set.Font;
        _symbolFont      = set.SymbolFont;
        _symbolFontPath  = set.SymbolFontPath;
        _ascent          = set.Ascent;
        _cellGlyphs      = set.CellGlyphs;
        _generatedGlyphs = set.Generated;
        _baseCells       = set.BaseCells;
        _clusters        = set.Clusters;
        if (set.Clusters != null) _colorGlyphs = set.Clusters.ColorGlyphsAvailable;
    }

    // The screen's font set (null before the first load and after unloading).
    private SdlGpuFontSet? _fontSet;

    /// <summary>The screen's font set. Tests.</summary>
    internal SdlGpuFontSet? FontSetForTesting => _fontSet;

    /// <summary>Font sets built so far, the screen's and previews' (never per frame). Tests.</summary>
    internal int FontSetBuilds { get; private set; }

    /// <summary>
    /// The base glyphs for the cell of <paramref name="themeGrid"/> (null: the base font's cell) at
    /// <paramref name="density"/>, exactly as the screen builds them, without touching any field of the screen: the
    /// outline face at the size that fits the cell, the cell rasteriser, the generated graphics, the bitmap base masks and
    /// the cluster rasteriser. The caller owns the result. Window thread (SDL_ttf). A preview set's diagnostics lines
    /// are marked <c>surface=preview</c>; the screen's are unchanged.
    /// </summary>
    internal SdlGpuFontSet BuildFontSet(float density, SdlBitmapGrid? themeGrid, bool preview)
    {
        string prefix = preview ? "[SDLGpu] surface=preview " : "[SDLGpu] ";
        SdlGpuFontSet? set = null;
        try
        {
            if (!_ttfInitialized)
            {
                SdlNativeCalls.Record("TTF_Init");
                if (!SDL3.TTF.Init())
                    throw new InvalidOperationException($"SDL_ttf init failed: {SDL3.SDL.GetError()}");
                _ttfInitialized = true;
            }
            if (StartupFaultForTesting == SdlGpuStartupFault.Font)
                throw new InvalidOperationException("No suitable monospace font found (simulated for testing).");

            int ptSize = _fontSize ?? DefaultFontPtSize;
            if (!_baseResolved) ResolveBaseFont(ptSize);

            SdlBitmapGrid? grid = themeGrid ?? _baseFont.Grid;
            SdlCellMetrics metrics = grid is { } g ? g.Metrics(density) : SdlCellMetrics.ForDensity(_logicalCellWidth, _logicalCellHeight, density);
            set = new SdlGpuFontSet(metrics.Density, themeGrid, metrics, grid?.PixelBaseline(metrics.Density));
            int cellWidth = set.CellWidth, cellHeight = set.CellHeight;

            if (_fontPath.Length > 0)
            {
                float rasterPt = grid == null
                    ? metrics.RasterPointSize(ptSize)
                    : SdlBaseFont.FittedPointSize(ptSize, _outlineCellWidth, _outlineCellHeight, cellWidth, cellHeight);
                SdlNativeCalls.Record("TTF_OpenFont");
                set.Font = SDL3.TTF.OpenFont(_fontPath, rasterPt);
                if (set.Font == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        $"[SDLGpu] Could not open font '{_fontPath}': {SDL3.SDL.GetError()}");
                }
                set.RasterPointSize = rasterPt;
                set.Ascent = SDL3.TTF.GetFontAscent(set.Font);

                if (_options.DiagnosticsEnabled)
                    Console.Error.WriteLine(
                        $"{prefix}font='{_fontPath}' ptSize={ptSize} rasterPt={rasterPt:0.##} " +
                        $"cell={cellWidth}x{cellHeight} ascent={set.Ascent} {metrics.Describe()}");

                TryAddSymbolFallback(set, rasterPt, prefix);

                set.CellGlyphs = new SdlCellGlyphRasterizer(
                    set.Font, _fontPath, rasterPt, set.SymbolFontPath, cellWidth, cellHeight, _fontFit);
                if (_options.DiagnosticsEnabled)
                    Console.Error.WriteLine(
                        $"{prefix}textBaseline={set.CellGlyphs.TextBaseline} " +
                        $"descenderDepth={set.CellGlyphs.DescenderDepth} accentOverflow={set.CellGlyphs.AccentOverflow} " +
                        $"fontFit={set.CellGlyphs.FontFit} textSize={set.CellGlyphs.UniformPointSize}pt");
            }

            set.Generated = new CellGlyphBitmapCache(
                new Cp437GlyphGenerator(cellWidth, cellHeight,
                    Cp437GlyphGeneratorOptions.Default with { ShadingDotSize = metrics.ShadingDotSize }));

            if (_baseFont.IsBitmap)
            {
                set.BaseCells = new SdlTvfCellMasks(_baseFont.Bitmap!, cellWidth, cellHeight, set.GridBaseline ?? 0,
                    _baseOptions.Graphics, new SdlPixelPolicy(Gpu.Styled.StyledPixelScaling.Independent));
                if (_options.DiagnosticsEnabled)
                    Console.Error.WriteLine(
                        $"{prefix}baseFont='{_baseFont.BitmapPath}' format=tvf {_baseFont.Grid!.Value.Describe(metrics.Density)} " +
                        $"from={_baseFont.ScaleNote} graphics={_baseOptions.Graphics} {set.BaseCells.PixelFit.Describe()} " +
                        $"outline='{(_fontPath.Length > 0 ? _fontPath : "none")}'");
            }

            if (themeGrid is { } owned && _options.DiagnosticsEnabled)
                Console.Error.WriteLine($"{prefix}grid owner=theme {owned.Describe(metrics.Density)} {metrics.Describe()}");

            if (_fontPath.Length > 0)
            {
                set.Clusters = new SdlClusterRasterizer(
                    _fontPath, set.CellGlyphs!.UniformPointSize, cellWidth, cellHeight, set.CellGlyphs.TextBaseline,
                    SdlFallbackFontChain.Resolve());
                if (_options.DiagnosticsEnabled)
                    Console.Error.WriteLine(
                        $"{prefix}clusterFonts={string.Join(" > ", set.Clusters.Fonts.Select(f => $"{f.Role}:{Path.GetFileName(f.Path)}"))} " +
                        $"colorGlyphs={set.Clusters.ColorGlyphsAvailable}");
            }
            FontSetBuilds++;
            return set;
        }
        catch (Exception ex)
        {
            set?.Dispose();
            throw new InvalidOperationException($"[SDLGpu] Font load failed: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Once, at the first font load: the base font (a bitmap font that reads and maps text, else TrueType), the
    /// outline face (the configured TrueType font, else the default system monospace font) and the logical base cell.
    /// A configured bitmap font that cannot be used is reported and the TrueType default is used instead. Without any
    /// outline face a TrueType base cannot start; a bitmap base starts and draws only what it maps.
    /// </summary>
    internal void ResolveBaseFont(int ptSize)
    {
        _baseFont = SdlBaseFont.Resolve(_baseOptions, DefaultFontPtSize);
        if (_baseFont.Problem != null)
            Console.Error.WriteLine($"[SDLGpu] Base font: {_baseFont.Problem}; falling back to the default monospace font.");
        else if (!_baseFont.IsBitmap && _baseOptions.Scale != null)
            Console.Error.WriteLine("[SDLGpu] fontScale applies to a bitmap (.tvf) base font only; ignored for a TrueType font.");

        string? fontPath = null;
        if (!_baseFont.IsBitmap && _baseFont.Problem == null && !string.IsNullOrWhiteSpace(_baseOptions.FontName))
        {
            fontPath = SdlFontLocator.ProbeFontPathByName(_baseOptions.FontName);
            if (fontPath == null)
                Console.Error.WriteLine(
                    $"[SDLGpu] Font '{_baseOptions.FontName}' not found; falling back to default.");
        }
        fontPath ??= OutlineFontPathForTesting is { } forced ? (forced.Length > 0 ? forced : null) : SdlFontLocator.ProbeFontPath();

        if (fontPath == null)
        {
            if (!_baseFont.IsBitmap)
                throw new InvalidOperationException(SdlFontLocator.NoMonospaceFontMessage);
            Console.Error.WriteLine(
                "[SDLGpu] No monospace TrueType font found: characters the bitmap base font does not map are not drawn.");
            _fontPath = string.Empty;
        }
        else
        {
            SdlNativeCalls.Record("TTF_OpenFont");
            IntPtr logicalFont = SDL3.TTF.OpenFont(fontPath, ptSize);
            if (logicalFont == IntPtr.Zero)
            {
                throw new InvalidOperationException(
                    $"[SDLGpu] Could not open font '{fontPath}': {SDL3.SDL.GetError()}");
            }
            SdlFontMetrics.ComputeMetrics(logicalFont, out _outlineCellWidth, out _outlineCellHeight);
            SDL3.TTF.CloseFont(logicalFont);
            _fontPath = fontPath;
        }

        (_logicalCellWidth, _logicalCellHeight) = _baseFont.Grid is { } grid
            ? (grid.LogicalWidth, grid.LogicalHeight)
            : (_outlineCellWidth, _outlineCellHeight);
        _baseResolved = true;
    }

    /// <summary>Closes the fonts and rasteriser opened by <see cref="LoadFont(float, SdlBitmapGrid?)"/>; SDL_ttf stays initialised.</summary>
    private void UnloadFont()
    {
        DisposeUiText();
        ReleaseCellFace();
        // The set closes the faces and rasterisers the fields name (TV20-R2c). A surface that shared it was released
        // before: every caller releases the embedded surfaces first.
        _fontSet?.Dispose();
        _fontSet = null;
        _baseCells = null;
        _clusters = null;
        _cellGlyphs = null;
        _font = IntPtr.Zero;
        _symbolFont = IntPtr.Zero;
        _symbolFontPath = null;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Pixel density changes (window moved to a display with another scale)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Asks for <paramref name="density"/> and returns the cell metrics it gives, so the driver can lay out the grid and map
    /// the pointer at once. The font and atlas are rebuilt before the next frame (<see cref="ApplyFrameCell"/>), which may
    /// refuse it (<see cref="TakeCellRefusal"/>). No SDL_ttf or GPU call happens here.
    /// </summary>
    internal SdlCellMetrics RequestPixelDensity(float density)
    {
        SdlCellMetrics next = MetricsFor(density, _requestedGrid);
        _requestedDensity = next.Density;
        return next;
    }

    /// <summary>The cell metrics of <paramref name="themeGrid"/> (null: the base font's cell) at <paramref name="density"/>.</summary>
    internal SdlCellMetrics MetricsFor(float density, SdlBitmapGrid? themeGrid) =>
        (themeGrid ?? _baseFont.Grid) is { } grid
            ? grid.Metrics(density)
            : SdlCellMetrics.ForDensity(_logicalCellWidth, _logicalCellHeight, density);

    // The grid a theme font owns (null: the base font's cell): requested by the driver, pinned with each submitted frame
    // like the density, and applied before the first frame pinned with it is drawn, so no frame is ever drawn with a
    // cell it was not laid out for.
    private SdlBitmapGrid? _requestedGrid;
    private SdlBitmapGrid? _activeGrid;
    private int? _gridBaseline;   // the bitmap grid's baseline row in the drawable cell, or null for a TrueType cell

    /// <summary>
    /// Asks for the cell of <paramref name="themeGrid"/> (null: the base font's cell) for the frames submitted from now on
    /// and returns its metrics at the requested density, as <see cref="RequestPixelDensity"/> does.
    /// </summary>
    internal SdlCellMetrics RequestGrid(SdlBitmapGrid? themeGrid)
    {
        _requestedGrid = themeGrid;
        return RequestedMetrics;
    }

    /// <summary>The theme grid requested last (null: base).</summary>
    internal SdlBitmapGrid? RequestedGrid => _requestedGrid;

    /// <summary>
    /// The screen cell the next frame is drawn with (the requested density and grid). An embedded preview's
    /// layer is composed only onto a pipeline of this cell, so its geometry is computed from it.
    /// </summary>
    internal SdlCellMetrics RequestedMetrics => MetricsFor(_requestedDensity, _requestedGrid);

    /// <summary>The theme grid that is drawn with now (null: base). Tests.</summary>
    internal SdlBitmapGrid? ActiveGridForTesting => _activeGrid;

    /// <summary>Times the font and atlas were rebuilt for a grid change. Diagnostics and tests.</summary>
    internal int GridRebuilds { get; private set; }

    /// <summary>The text baseline row of the cell: the bitmap grid's when the cell is one, else the outline face's.</summary>
    internal int CellTextBaseline => _gridBaseline ?? _cellGlyphs?.TextBaseline ?? _cellHeight * 3 / 4;

    /// <summary>Times the font and atlas were rebuilt for a new density. Diagnostics and tests.</summary>
    internal int DensityRebuilds { get; private set; }

    /// <summary>
    /// Test seam: called before a new screen cell is built (<c>font</c>) and before its pipeline is (<c>pipeline</c>); an
    /// exception stands for the failure of that step. Null in use.
    /// </summary>
    internal Action<string>? CellStepForTesting { get; set; }

    /// <summary>A cell that was not built: why, and whether another grid was asked for with it (else only another density).</summary>
    internal readonly record struct CellRefusal(string Reason, bool Grid);

    private CellRefusal? _cellRefusal;

    /// <summary>
    /// Why the cell of the last frame could not be built, once, or null. The renderer then still has the cell before it,
    /// complete, and asks for that one again: the driver lays out for <see cref="RequestedMetrics"/>.
    /// </summary>
    internal CellRefusal? TakeCellRefusal()
    {
        CellRefusal? refusal = _cellRefusal;
        _cellRefusal = null;
        return refusal;
    }

    /// <summary>
    /// The font, glyph cache and atlas for the density and grid the waiting frame was laid out for. Work only on a change.
    /// The new font set and pipeline are complete before anything of the old cell goes. False when they could not be
    /// built: nothing has changed and the frame, laid out for the new cell, is dropped (<see cref="TakeCellRefusal"/>).
    /// </summary>
    private bool ApplyFrameCell()
    {
        float density = _frame.Density;
        SdlBitmapGrid? grid = _frame.Grid;
        bool densityChanged = density != _activeDensity, gridChanged = !Nullable.Equals(grid, _activeGrid);
        if (!densityChanged && !gridChanged) return true;

        SdlGpuFontSet? before = _fontSet, set = null;
        TerminalGpuPipeline? pipeline = null;
        if (DeviceGone(null)) return false; // nothing below may touch a lost device
        try
        {
            CellStepForTesting?.Invoke("font");
            set = BuildFontSet(density, grid, preview: false);
            _glyphCache.Clear();
            AdoptFontSet(set); // the pipeline draws its glyphs from the fields
            if (_termPipeline != null)
            {
                CellStepForTesting?.Invoke("pipeline");
                pipeline = CreateGpuPipeline();
            }
        }
        catch (Exception ex)
        {
            DeviceGone(ex.Message);
            if (before != null) AdoptFontSet(before);
            _glyphCache.Clear();
            set?.Dispose();
            (_requestedDensity, _requestedGrid) = (_activeDensity, _activeGrid);
            _waiting = Waiting.Nothing;
            string reason = $"the {(gridChanged ? "cell grid" : "pixel density")} could not be changed ({ex.Message})";
            _cellRefusal = new CellRefusal(reason, gridChanged);
            Console.Error.WriteLine($"[SDLGpu] {reason}; the cell before it is kept.");
            return false;
        }

        // Released before the old pipeline and set they were built for. An embedded surface may share the set.
        SDL3.SDL.WaitForGPUIdle(_device);
        ReleaseEmbedded();
        ReleaseCellFace();
        DisposeUiText();
        TerminalGpuPipeline? old = _termPipeline;
        _termPipeline = pipeline;
        old?.Dispose();
        before?.Dispose();
        _activeDensity = density;
        _uploadsLost = false;
        _compositedFrame = -1;
        if (densityChanged) DensityRebuilds++;
        if (gridChanged) GridRebuilds++;

        if (_options.DiagnosticsEnabled)
            Console.Error.WriteLine(
                $"[SDLGpu] {(densityChanged ? "pixelDensity" : "cell grid")} change → {_metrics.Describe()} " +
                $"atlas={_termPipeline?.AtlasSize ?? 0}px/{_termPipeline?.AtlasCapacity ?? 0} slots");
        return true;
    }

    /// <summary>The present mode asked for (null: SDL's default is kept) and the one the swapchain has.</summary>
    internal SDL3.SDL.GPUPresentMode? RequestedPresentMode => _options.PresentMode;

    /// <summary>VSync after the window is claimed, until SDL accepted another mode.</summary>
    internal SDL3.SDL.GPUPresentMode EffectivePresentMode { get; private set; } = SDL3.SDL.GPUPresentMode.VSync;

    private void ApplyPresentMode(SDL3.SDL.GPUPresentMode presentMode)
    {
        SdlNativeCalls.Record("SDL_WindowSupportsGPUPresentMode");
        if (!SDL3.SDL.WindowSupportsGPUPresentMode(_device, _window, presentMode))
        {
            Console.Error.WriteLine(
                $"[SDLGpu] Present mode '{presentMode}' not supported; using default.");
            return;
        }

        SdlNativeCalls.Record("SDL_SetGPUSwapchainParameters");
        bool ok = SDL3.SDL.SetGPUSwapchainParameters(
            _device, _window, SDL3.SDL.GPUSwapchainComposition.SDR, presentMode);

        if (ok) EffectivePresentMode = presentMode;
        if (!ok)
            Console.Error.WriteLine(
                $"[SDLGpu] SetGPUSwapchainParameters failed: {SDL3.SDL.GetError()}");
        else if (_options.DiagnosticsEnabled)
            Console.Error.WriteLine($"[SDLGpu] presentMode={presentMode}");
    }

    public void LogDiagnostics(IntPtr window)
    {
        if (!_options.DiagnosticsEnabled) return;

        Console.Error.WriteLine(
            $"[SDLGpu] backend={_backend} " +
            $"videoDriver={SDL3.SDL.GetCurrentVideoDriver() ?? "(unavailable)"} " +
            $"platform={RuntimeInformation.OSDescription} " +
            $"arch={RuntimeInformation.ProcessArchitecture}");

        SdlNativeCalls.Record("SDL_GetWindowDisplayScale");
        SDL3.SDL.GetWindowSize(window, out int logW, out int logH);
        SDL3.SDL.GetWindowSizeInPixels(window, out int pixW, out int pixH);
        Console.Error.WriteLine(
            $"[SDLGpu] window logical={logW}x{logH} pixels={pixW}x{pixH} " +
            $"density={SDL3.SDL.GetWindowPixelDensity(window):F2} " +
            $"scale={SDL3.SDL.GetWindowDisplayScale(window):F2} " +
            $"highPixelDensity={((SDL3.SDL.GetWindowFlags(window) & SDL3.SDL.WindowFlags.HighPixelDensity) != 0 ? "on" : "off")}");
        Console.Error.WriteLine($"[SDLGpu] {_metrics.Describe()}");

        Console.Error.WriteLine(
            $"[SDLGpu] allowedFrames={_options.AllowedFramesInFlight?.ToString() ?? "(default)"} " +
            $"presentMode={_options.PresentMode?.ToString() ?? "(default)"} effectivePresentMode={EffectivePresentMode}");

        Console.Error.WriteLine(
            $"[SDLGpu] swapchainFormat={SDL3.SDL.GetGPUSwapchainTextureFormat(_device, window)}");

        if (_termPipeline != null)
            Console.Error.WriteLine(
                $"[SDLGpu] atlas size={_termPipeline.AtlasSize}x{_termPipeline.AtlasSize} " +
                $"capacity={_termPipeline.AtlasCapacity} slots at {_cellWidth}x{_cellHeight}");
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Cursor
    // ─────────────────────────────────────────────────────────────────────────

    public void SetCursor(int x, int y, ushort cursorType)
    {
        _cursorX    = x;
        _cursorY    = y;
        _cursorType = cursorType;
    }

    /// <summary>The problem a check reports when the renderer was closed before it (never remembered).</summary>
    internal const string PixelFaceCheckClosed = "the renderer is closed";

    /// <summary>
    /// Whether <paramref name="bytes"/> is a TrueType pixel face of <paramref name="width"/> x
    /// <paramref name="height"/> source pixels (<see cref="SdlTtfPixelFace.TryOpen"/>): the baseline, or why not. SDL_ttf
    /// work, so it runs here and now on the window's thread; <see cref="Rendering.Fonts.SdlThemeGridResolver"/> remembers
    /// the answer by the font's content.
    /// </summary>
    internal (int Baseline, string? Problem) CheckPixelFace(byte[] bytes, int width, int height)
    {
        if (_disposed) return (0, PixelFaceCheckClosed);
        AssertOwner();
        if (!_ttfInitialized)
        {
            SdlNativeCalls.Record("TTF_Init");
            if (!SDL3.TTF.Init()) return (0, $"SDL_ttf init failed: {SDL3.SDL.GetError()}");
            _ttfInitialized = true;
        }
        using SdlTtfPixelFace? face = SdlTtfPixelFace.TryOpen(bytes, width, height, out string? problem);
        return face == null ? (0, problem ?? "it is no pixel face") : (face.Baseline, null);
    }

    /// <summary>The base font's logical cell (the reference of a theme grid). Valid after the first font load.</summary>
    internal (int Width, int Height) BaseLogicalCell => (_logicalCellWidth, _logicalCellHeight);

    // ─────────────────────────────────────────────────────────────────────────
    // IRenderer
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Pins the cells and tries once to present them (<see cref="SubmitFrame"/>). A frame that finds no swapchain image
    /// is kept and presented by a later pump. It does not ask to wait for one, but SDL may (<see cref="GpuFrameCalls"/>),
    /// and a frame that needs larger buffers, another cell or a new pipeline waits for the GPU to be idle.
    /// </summary>
    public void Render(
        ScreenBuffer screenBuffer,
        uint regionX, uint regionY, uint regionWidth, uint regionHeight)
    {
        SubmitFrame(screenBuffer, regionWidth, regionHeight);
    }

    // ── drawing a frame, for the window and for captures ────────────────────
    // PrepareFrame, then a command buffer, then DrawFrame into any texture of _targetFormat. Neither knows the window, its
    // swapchain or who asked: the presenter (Present) and a capture (StartCapture) bring the target and submit. A preview
    // surface is not drawn here but inside DrawFrame, by a pipeline of its own: it has another cell, no palette, effect or
    // hover, and shows nothing sooner than a classic picture. What it has in common is TerminalGpuPipeline.RenderFrame.

    // Everything of a frame that may wait for the GPU, allocate or fail before a command buffer exists.
    private void PrepareFrame(PinnedFrame frame)
    {
        PreparingForTesting?.Invoke();
        if (_uploadsLost) RebuildPipeline();
        if (_termPipeline != null)
        {
            _termPipeline.EnsureCapacity(frame.Columns, frame.Rows);
            EnsureEmbedded(frame.Embedded);
            // Classic, also while no swapchain image can be had. A frame that merely lacks its scene keeps the font.
            if (frame.Scene == null && !_styledEnabled) ReleaseCellFace();
            return;
        }
        EnsureScreenTexture(frame.Columns * (uint)_cellWidth, frame.Rows * (uint)_cellHeight);
        if (_compositedFrame == frame.Frame) return; // the same frame, tried again
        var composite = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        CompositeFrame(frame);
        _compositedFrame = frame.Frame;
        if (composite != null) _diag.RecordComposite(composite.Elapsed);
    }

    // The frame whose pixels _cpuPixels holds (-1: none that is presented).
    private long _compositedFrame = -1;

    /// <summary>What <see cref="DrawFrame"/> recorded: the effect and palette stage that were really used, and its time.</summary>
    private readonly record struct DrawnFrame(bool Shader, bool Styled, GpuDisplayEffect Effect, GpuPaletteStageKind Palette,
        TimeSpan VertexBuild, TimeSpan Record);

    /// <summary>
    /// Records a prepared <paramref name="frame"/> into <paramref name="target"/>, a texture of <see cref="_targetFormat"/>,
    /// by the shader pipeline or the CPU fallback. Throws when the picture is not complete; no pass is open then, and what
    /// becomes of the command buffer is the caller's business.
    /// </summary>
    private DrawnFrame DrawFrame(IntPtr commandBuffer, IntPtr target, uint targetW, uint targetH, PinnedFrame frame)
    {
        if (_termPipeline is not { } pipeline)
        {
            long start = Stopwatch.GetTimestamp();
            RecordFallbackFrame(commandBuffer, target, targetW, targetH, frame.Columns, frame.Rows,
                frame.Columns * (uint)_cellWidth, frame.Rows * (uint)_cellHeight);
            return new DrawnFrame(false, false, CpuFallbackEffect(frame.Effect),
                frame.Palette.IsIdentity ? GpuPaletteStageKind.None : GpuPaletteStageKind.FinalFrame,
                TimeSpan.Zero, Stopwatch.GetElapsedTime(start));
        }
        LogGridScalingIfChanged(GpuGridLayout.Compute((int)targetW, (int)targetH, (int)frame.Columns, (int)frame.Rows,
            _cellWidth, _cellHeight), frame.Columns, frame.Rows, "shader");
        pipeline.SetGraphics(frame.Graphics, GraphicsScale);
        if (frame.Scene != null) PrepareStyledTheme(frame.Theme);
        pipeline.SetStyled(frame.Scene, frame.Theme);
        pipeline.SetStyledHover(frame.Hover.X, frame.Hover.Y);
        pipeline.SetEmbedded(RecordEmbedded(commandBuffer, frame.Embedded));
        (TimeSpan vertexBuild, TimeSpan gpuRecord) = pipeline.RenderFrame(commandBuffer, target, targetW, targetH,
            frame.Buffer, frame.Columns, frame.Rows, frame.CursorX, frame.CursorY, frame.CursorType,
            frame.Palette, frame.Effect, _metrics.Density);
        if (!pipeline.LastFrameDrawn) throw new InvalidOperationException($"the vertex buffers could not be written: {SDL3.SDL.GetError()}");
        return new DrawnFrame(true, pipeline.LastFrameStyled, pipeline.LastDrawnEffect, pipeline.LastPaletteStage, vertexBuild, gpuRecord);
    }

    // The CPU fallback's picture of a frame: cells, graphics, palette and effect, all of them the frame's own.
    private void CompositeFrame(PinnedFrame frame)
    {
        uint width = frame.Columns * (uint)_cellWidth, height = frame.Rows * (uint)_cellHeight;
        CompositeScreen(frame.Buffer, 0, 0, frame.Columns, frame.Rows, width, frame.CursorX, frame.CursorY, frame.CursorType);
        RasterizeGraphics(frame.Graphics, width, height);
        ApplyCpuPhysicalPalette(frame.Palette, width, height);
        ApplyDisplayEffect(frame.Effect, width, height);
    }

    /// <summary>
    /// Records the CPU-fallback presentation of an already composited frame into
    /// <paramref name="target"/> (the swapchain texture, or a readable texture of the same format
    /// for native-pixel qualification): upload, full clear, 1:1 blit.
    /// </summary>
    private void RecordFallbackFrame(
        IntPtr cmdBuf, IntPtr target, uint targetW, uint targetH,
        uint regionWidth, uint regionHeight, uint screenW, uint screenH)
    {
        UploadScreenTexture(cmdBuf, screenW, screenH);

        GpuGridLayout fallbackLayout = GpuGridLayout.Compute(
            (int)targetW, (int)targetH, (int)regionWidth, (int)regionHeight, _cellWidth, _cellHeight);
        LogGridScalingIfChanged(fallbackLayout, regionWidth, regionHeight, "cpu-fallback");

        ClearTarget(cmdBuf, target, s_black);
        BlitToSwapchain(cmdBuf, target, in fallbackLayout);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Grid / swapchain scaling diagnostics  (reporting only; the fix itself is the viewport)
    // ─────────────────────────────────────────────────────────────────────────

    private uint   _lastLoggedSwapW;
    private uint   _lastLoggedSwapH;
    private uint   _lastLoggedCols;
    private uint   _lastLoggedRows;
    private string _lastLoggedPath = string.Empty;

    /// <summary>
    /// Reports how the logical cell grid maps onto the swapchain, whenever either changes.
    /// <para>
    /// The grid is confined to an exact grid-sized viewport and leftover pixels are letterboxed,
    /// so a non-zero remainder is normal at any window size that is not a multiple of the cell
    /// size. The signal that matters is <c>pixelExact=yes</c>: no cell is fractionally scaled.
    /// </para>
    /// </summary>
    private void LogGridScalingIfChanged(
        in GpuGridLayout layout, uint cols, uint rows, string path)
    {
        if (!_options.DiagnosticsEnabled) return;

        uint swapW = (uint)layout.SwapchainWidth;
        uint swapH = (uint)layout.SwapchainHeight;

        if (swapW == _lastLoggedSwapW && swapH == _lastLoggedSwapH &&
            cols  == _lastLoggedCols  && rows  == _lastLoggedRows  &&
            path  == _lastLoggedPath)
            return;

        _lastLoggedSwapW = swapW;
        _lastLoggedSwapH = swapH;
        _lastLoggedCols  = cols;
        _lastLoggedRows  = rows;
        _lastLoggedPath  = path;

        Console.Error.WriteLine(
            $"[SDLGpu] gridScale path={path} " +
            layout.Describe(_cellWidth, _cellHeight, (int)cols, (int)rows));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // CPU compositing
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Opens the font and builds the glyph generator exactly as <see cref="Initialize"/> does, but
    /// without a GPU device, so the glyph source, the vertex build and the CPU-compositing fallback
    /// can run for driver-output qualification.
    /// </summary>
    internal void LoadFontForTesting() => LoadFont(1f);

    /// <summary>As <see cref="LoadFontForTesting()"/> at <paramref name="density"/> drawable pixels per window coordinate.</summary>
    internal void LoadFontForTesting(float density) => LoadFont(density);

    /// <summary>As <see cref="LoadFontForTesting(float)"/> with the cell of <paramref name="themeGrid"/> (null: base).</summary>
    internal void LoadFontForTesting(float density, SdlBitmapGrid? themeGrid)
    {
        ReleaseEmbedded(); // a surface may share the set that goes
        UnloadFont();
        _glyphCache.Clear();
        LoadFont(density, themeGrid);
    }

    /// <summary>The cell font file (tests).</summary>
    internal string FontPathForTesting => _fontPath;

    /// <summary>
    /// Runs the CPU-compositing fallback for a full frame into a fresh pixel buffer and returns it
    /// (RGBA8, <c>cols * CellWidth</c> pixels wide). No GPU upload happens. For driver-output qualification.
    /// </summary>
    internal byte[] CompositeForTesting(ScreenBuffer buf, uint cols, uint rows) =>
        CompositeForTesting(buf, cols, rows, PixelGraphicsFrame.Empty);

    /// <summary><see cref="CompositeForTesting(ScreenBuffer, uint, uint)"/> with pixel graphics layers.</summary>
    internal byte[] CompositeForTesting(ScreenBuffer buf, uint cols, uint rows, PixelGraphicsFrame graphics)
    {
        uint screenW = cols * (uint)_cellWidth;
        _cpuPixels = new byte[screenW * rows * (uint)_cellHeight * 4];
        CompositeScreen(buf, 0, 0, cols, rows, screenW);
        RasterizeGraphics(graphics, screenW, rows * (uint)_cellHeight);
        ApplyCpuPhysicalPalette(_physicalPalette, screenW, rows * (uint)_cellHeight);
        ApplyDisplayEffect(_displayEffect, screenW, rows * (uint)_cellHeight);
        return _cpuPixels;
    }

    /// <summary>
    /// CPU-fallback physical palette: the same final-frame transform as the shader pass, once, on the
    /// composed <c>_cpuPixels</c> (cells drawn with the VGA table, then graphics), before the display effect.
    /// Default does nothing.
    /// </summary>
    private void ApplyCpuPhysicalPalette(GpuPhysicalPalette palette, uint width, uint height)
    {
        if (palette.IsIdentity) return;
        palette.TransformRgba(_cpuPixels.AsSpan(0, (int)(width * height * 4)));
    }

    // CPU-composite fallback: graphics go into the composed frame before the display effect, as in the shader path.
    private void RasterizeGraphics(PixelGraphicsFrame graphics, uint width, uint height)
    {
        if (graphics.IsEmpty) return;
        PixelGraphicsRasterizer.Rasterize(_cpuPixels, (int)width, (int)height, (int)width * 4,
            graphics, GraphicsScale, _graphicsRects);
    }

    /// <summary>
    /// CPU-fallback display effect on the composited <c>_cpuPixels</c> (<paramref name="width"/> x
    /// <paramref name="height"/>, tightly packed RGBA8). Default does nothing; Scanlines darkens the
    /// device-pixel rows the shader pass covers (strips start at the grid's top row, and the
    /// fallback blit is 1:1 and top-left anchored like the shader viewport). Post-process effects
    /// need the shader pipeline: they render as Default here (controlled fallback, logged once).
    /// </summary>
    private void ApplyDisplayEffect(GpuDisplayEffect effect, uint width, uint height)
    {
        if (GpuDisplayEffects.IsPostProcess(effect) && !_cpuPostFallbackLogged)
        {
            _cpuPostFallbackLogged = true;
            Console.Error.WriteLine(
                $"[SDLGpu] {GpuDisplayEffects.Id(effect)} display effect needs the shader pipeline; " +
                "CPU compositing renders Default.");
        }
        if (effect != GpuDisplayEffect.Scanlines) return;
        GpuScanlineGeometry.Apply(_cpuPixels, (int)width, (int)height, (int)width * 4, _metrics.Density);
    }

    private void CompositeScreen(
        ScreenBuffer buf,
        uint regionX, uint regionY, uint regionWidth, uint regionHeight,
        uint screenW) =>
        CompositeScreen(buf, regionX, regionY, regionWidth, regionHeight, screenW,
            _cursorX, _cursorY, _cursorType);

    private void CompositeScreen(
        ScreenBuffer buf,
        uint regionX, uint regionY, uint regionWidth, uint regionHeight,
        uint screenW, int cursorX, int cursorY, ushort cursorType)
    {
        // Cells are composed with the VGA table; the selected physical palette is applied afterwards to the
        // whole composed frame (ApplyCpuPhysicalPalette), exactly once.
        ReadOnlySpan<uint> palette = GpuPhysicalPalette.Default.ArgbSpan;
        for (uint row = regionY; row < regionY + regionHeight; row++)
        {
            for (uint col = regionX; col < regionX + regionWidth; col++)
            {
                TScreenChar cell = buf.GetChar(col, row);
                // Explicit RGB channels are drawn exactly (the final-frame physical palette still applies).
                var (fgArgb, bgArgb) = TScreenCellColors.Resolve(cell, palette);

                bool isCursor = cursorType != 0 && (int)col == cursorX && (int)row == cursorY;
                if (isCursor) (fgArgb, bgArgb) = (bgArgb, fgArgb);

                // Use absolute col/row for pixel addressing — _cpuPixels spans the full screen.
                FillCellRect(col, row, bgArgb, screenW);

                if (isCursor && cursorType < 100)
                {
                    var (origFg, origBg) = TScreenCellColors.Resolve(cell, palette);
                    FillCellRect(col, row, origBg, screenW);
                    FillUnderlineBar(col, row, origFg, screenW);
                    fgArgb = origFg;
                }

                char ch = cell.Character;
                if (ch is ' ' or '\0') continue;
                if (cell.Kind == TScreenCellKind.Lead && _clusters != null) continue;

                // Same shared phase helper, same key construction and same cache as the shader
                // path — there is one generated-glyph implementation, not one per path.
                GlyphPhase phase = _generatedGlyphs.Generator.PhaseForCell((int)col, (int)row);

                byte[]? alphaGlyph = GetOrCreateGlyphAlpha(ch, phase);
                if (alphaGlyph != null)
                    BlendGlyph(col, row, alphaGlyph, fgArgb, screenW);
            }

            // Clusters after the row's backgrounds, so a trail cell's background never covers its lead's glyph.
            if (_clusters != null)
                CompositeClusters(buf, row, regionX, regionX + regionWidth, screenW, palette, cursorX, cursorY, cursorType);
        }
    }

    // CPU fallback of the cluster pass: same span, clip and colour rules as TerminalGpuPipeline.BuildClusterVertices.
    private void CompositeClusters(
        ScreenBuffer buf, uint row, uint firstCol, uint endCol, uint screenW, ReadOnlySpan<uint> palette,
        int cursorX, int cursorY, ushort cursorType)
    {
        Span<char> scratch = stackalloc char[2];
        for (uint col = firstCol; col < endCol; col++)
        {
            TScreenChar cell = buf.GetChar(col, row);
            if (cell.Kind != TScreenCellKind.Lead) continue;
            int width = cell.CellWidth;
            int span = 1;
            while (span < width && col + span < endCol && buf.GetChar(col + (uint)span, row).Kind == TScreenCellKind.Trail)
                span++;
            SdlClusterGlyph? glyph = GetCluster(cell.GetText(scratch), width);
            if (glyph == null) continue;
            bool block = cursorType >= 100 && (int)col == cursorX && (int)row == cursorY;
            var (fg, bg) = TScreenCellColors.Resolve(cell, palette);
            BlendCluster(col, row, span, glyph, block ? bg : fg, screenW);
        }
    }

    private void BlendCluster(uint col, uint row, int span, SdlClusterGlyph glyph, uint fgArgb, uint screenW)
    {
        byte fgR = (byte)((fgArgb >> 16) & 0xFF), fgG = (byte)((fgArgb >> 8) & 0xFF), fgB = (byte)(fgArgb & 0xFF);
        int x0 = (int)(col * (uint)_cellWidth), y0 = (int)(row * (uint)_cellHeight);
        int w = Math.Min(span * _cellWidth, glyph.Width);
        for (int dy = 0; dy < _cellHeight && dy < glyph.Height; dy++)
        {
            int dstBase = ((y0 + dy) * (int)screenW + x0) * 4;
            for (int dx = 0; dx < w; dx++)
            {
                int si = (dy * glyph.Width + dx) * 4;
                byte a = glyph.Rgba[si + 3];
                if (a == 0) continue;
                int d = dstBase + dx * 4;
                byte r = glyph.IsColor ? glyph.Rgba[si] : fgR;
                byte g = glyph.IsColor ? glyph.Rgba[si + 1] : fgG;
                byte b = glyph.IsColor ? glyph.Rgba[si + 2] : fgB;
                _cpuPixels[d]     = GpuAlphaBlend.Blend(r, _cpuPixels[d], a);
                _cpuPixels[d + 1] = GpuAlphaBlend.Blend(g, _cpuPixels[d + 1], a);
                _cpuPixels[d + 2] = GpuAlphaBlend.Blend(b, _cpuPixels[d + 2], a);
                _cpuPixels[d + 3] = 255;
            }
        }
    }

    /// <inheritdoc />
    public SdlClusterGlyph? GetCluster(ReadOnlySpan<char> cluster, int cells) => _clusters?.Get(cluster, cells);

    private void FillCellRect(uint col, uint row, uint argb, uint screenW)
    {
        byte r = (byte)((argb >> 16) & 0xFF);
        byte g = (byte)((argb >>  8) & 0xFF);
        byte b = (byte)( argb        & 0xFF);

        int x0 = (int)(col * (uint)_cellWidth);
        int y0 = (int)(row * (uint)_cellHeight);

        for (int dy = 0; dy < _cellHeight; dy++)
        {
            int rowBase = ((y0 + dy) * (int)screenW + x0) * 4;
            for (int dx = 0; dx < _cellWidth; dx++)
            {
                int off = rowBase + dx * 4;
                _cpuPixels[off    ] = r;
                _cpuPixels[off + 1] = g;
                _cpuPixels[off + 2] = b;
                _cpuPixels[off + 3] = 255;
            }
        }
    }

    private void FillUnderlineBar(uint col, uint row, uint argb, uint screenW)
    {
        byte r = (byte)((argb >> 16) & 0xFF);
        byte g = (byte)((argb >>  8) & 0xFF);
        byte b = (byte)( argb        & 0xFF);

        int x0 = (int)(col * (uint)_cellWidth);
        int y0 = (int)(row * (uint)_cellHeight) + _cellHeight - _underlineHeight;
        int totalBytes = _cpuPixels.Length;

        for (int dy = 0; dy < _underlineHeight; dy++)
        {
            int rowBase = ((y0 + dy) * (int)screenW + x0) * 4;
            if (rowBase < 0 || rowBase >= totalBytes) continue;
            for (int dx = 0; dx < _cellWidth; dx++)
            {
                int off = rowBase + dx * 4;
                if (off + 3 >= totalBytes) break;
                _cpuPixels[off    ] = r;
                _cpuPixels[off + 1] = g;
                _cpuPixels[off + 2] = b;
                _cpuPixels[off + 3] = 255;
            }
        }
    }

    private void BlendGlyph(uint col, uint row, byte[] alphaGlyph, uint fgArgb, uint screenW)
    {
        byte fgR = (byte)((fgArgb >> 16) & 0xFF);
        byte fgG = (byte)((fgArgb >>  8) & 0xFF);
        byte fgB = (byte)( fgArgb        & 0xFF);

        int x0 = (int)(col * (uint)_cellWidth);
        int y0 = (int)(row * (uint)_cellHeight);

        for (int dy = 0; dy < _cellHeight; dy++)
        {
            int dstBase = ((y0 + dy) * (int)screenW + x0) * 4;
            int srcBase = dy * _cellWidth;
            for (int dx = 0; dx < _cellWidth; dx++)
            {
                byte a = alphaGlyph[srcBase + dx];
                if (a == 0) continue;

                int dstOff = dstBase + dx * 4;
                if (a == 255)
                {
                    _cpuPixels[dstOff    ] = fgR;
                    _cpuPixels[dstOff + 1] = fgG;
                    _cpuPixels[dstOff + 2] = fgB;
                    _cpuPixels[dstOff + 3] = 255;
                }
                else
                {
                    _cpuPixels[dstOff    ] = GpuAlphaBlend.Blend(fgR, _cpuPixels[dstOff    ], a);
                    _cpuPixels[dstOff + 1] = GpuAlphaBlend.Blend(fgG, _cpuPixels[dstOff + 1], a);
                    _cpuPixels[dstOff + 2] = GpuAlphaBlend.Blend(fgB, _cpuPixels[dstOff + 2], a);
                    _cpuPixels[dstOff + 3] = 255;
                }
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Glyph pixel cache
    // ─────────────────────────────────────────────────────────────────────────

    // ── IGpuGlyphSource ─────────────────────────────────────────────────
    // TerminalGpuPipeline and TerminalAtlas go through this interface so they never need to know
    // which characters are phase-dependent — that knowledge stays here, with the generator.

    /// <summary>
    /// Builds the atlas/cache key, normalising the lattice phase away for every glyph that cannot
    /// depend on it — only the three shading characters vary with phase, so everything else keeps
    /// one atlas slot per codepoint.
    /// </summary>
    public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
        _generatedGlyphs.Generator.PhaseForCell(column, row);

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => SdlGpuFontSet.KeyFor(_generatedGlyphs, ch, phase);

    /// <summary>
    /// Cell-sized alpha mask for <paramref name="key"/>, memoised. The source order (bitmap base font, built-in
    /// graphics, outline face) is <see cref="SdlGpuFontSet.AlphaFor"/>, shared with a preview's own font set.
    /// </summary>
    public byte[]? GetAlpha(GpuGlyphKey key) =>
        SdlGpuFontSet.AlphaFor(_glyphCache, _baseCells, _generatedGlyphs, _cellGlyphs, _cellWidth, _cellHeight, key);

    /// <summary>
    /// Convenience overload for the CPU-compositing fallback, which works in cell coordinates
    /// rather than atlas keys. Routes through exactly the same key construction and cache as the
    /// shader path, so both paths are guaranteed to see the same bytes.
    /// </summary>
    private byte[]? GetOrCreateGlyphAlpha(char ch, GlyphPhase phase) =>
        GetAlpha(CreateKey(ch, phase));

    // ─────────────────────────────────────────────────────────────────────────
    // GPU screen texture management
    // ─────────────────────────────────────────────────────────────────────────

    private void EnsureScreenTexture(uint w, uint h)
    {
        if (_screenTex != IntPtr.Zero && _screenTexW == w && _screenTexH == h) return;
        (_screenTexW, _screenTexH) = (0, 0); // until both the texture and its upload buffer are there

        if (_screenTex != IntPtr.Zero)
        {
            SDL3.SDL.WaitForGPUIdle(_device);
            SDL3.SDL.ReleaseGPUTexture(_device, _screenTex);
            _screenTex = IntPtr.Zero;
        }
        if (_transferBuf != IntPtr.Zero)
        {
            SDL3.SDL.ReleaseGPUTransferBuffer(_device, _transferBuf);
            _transferBuf = IntPtr.Zero;
        }

        // GPU texture: RGBA8, sampler usage (source for BlitGPUTexture).
        var texInfo = new SDL3.SDL.GPUTextureCreateInfo
        {
            Type              = SDL3.SDL.GPUTextureType.TextureType2D,
            Format            = SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm,
            Usage             = SDL3.SDL.GPUTextureUsageFlags.Sampler,
            Width             = w,
            Height            = h,
            LayerCountOrDepth = 1,
            NumLevels         = 1,
        };
        _screenTex = SDL3.SDL.CreateGPUTexture(_device, in texInfo);

        if (_screenTex == IntPtr.Zero)
        {
            throw new InvalidOperationException($"the screen texture {w}x{h} could not be created: {SDL3.SDL.GetError()}");
        }

        uint byteSize = w * h * 4;
        var tbInfo = new SDL3.SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUTransferBufferUsage.Upload,
            Size  = byteSize,
        };
        _transferBuf = SDL3.SDL.CreateGPUTransferBuffer(_device, in tbInfo);

        if (_transferBuf == IntPtr.Zero)
            throw new InvalidOperationException($"the screen upload buffer could not be created: {SDL3.SDL.GetError()}");

        _cpuPixels = new byte[byteSize];
        _compositedFrame = -1;
        (_screenTexW, _screenTexH) = (w, h); // only now: a failure above is tried again
    }

    private void UploadScreenTexture(IntPtr cmdBuf, uint w, uint h)
    {
        // Cycled: an earlier frame may still be uploading from it.
        IntPtr mapped = SDL3.SDL.MapGPUTransferBuffer(_device, _transferBuf, true);
        if (mapped == IntPtr.Zero)
            throw new InvalidOperationException($"the screen upload buffer could not be written: {SDL3.SDL.GetError()}");

        Marshal.Copy(_cpuPixels, 0, mapped, _cpuPixels.Length);
        SDL3.SDL.UnmapGPUTransferBuffer(_device, _transferBuf);

        SdlNativeCalls.Record("SDL_BeginGPUCopyPass");
        IntPtr copyPass = SDL3.SDL.BeginGPUCopyPass(cmdBuf);
        var src = new SDL3.SDL.GPUTextureTransferInfo
        {
            TransferBuffer = _transferBuf,
            Offset         = 0,
            PixelsPerRow   = w,
            RowsPerLayer   = h,
        };
        var dst = new SDL3.SDL.GPUTextureRegion
        {
            Texture  = _screenTex,
            MipLevel = 0,
            Layer    = 0,
            X = 0, Y = 0, Z = 0,
            W = w, H = h, D = 1,
        };
        SDL3.SDL.UploadToGPUTexture(copyPass, in src, in dst, false);
        SDL3.SDL.EndGPUCopyPass(copyPass);
    }

    /// <summary>
    /// Copies the grid-sized screen texture into the swapchain 1:1.
    /// <para>
    /// Source and destination rectangles are the same size, so no scaling happens. The letterbox
    /// area keeps the clear colour written by <see cref="ClearTarget"/> just before this.
    /// </para>
    /// </summary>
    private void BlitToSwapchain(IntPtr cmdBuf, IntPtr swapTex, in GpuGridLayout layout)
    {
        // Never sample outside the screen texture, and never write outside the swapchain.
        // Source and destination use the SAME size — that is what makes this copy unscaled.
        (int w, int h) = layout.ComputeOneToOneCopySize((int)_screenTexW, (int)_screenTexH);
        if (w == 0 || h == 0) return;

        uint copyW = (uint)w;
        uint copyH = (uint)h;

        var blitInfo = new SDL3.SDL.GPUBlitInfo
        {
            Source = new SDL3.SDL.GPUBlitRegion
            {
                Texture           = _screenTex,
                MipLevel          = 0,
                LayerOrDepthPlane = 0,
                X = 0, Y = 0, W = copyW, H = copyH,
            },
            Destination = new SDL3.SDL.GPUBlitRegion
            {
                Texture           = swapTex,
                MipLevel          = 0,
                LayerOrDepthPlane = 0,
                // Same anchor as the shader path's viewport: top-left, letterbox right/bottom.
                X = (uint)layout.ViewportX, Y = (uint)layout.ViewportY, W = copyW, H = copyH,
            },
            LoadOp   = SDL3.SDL.GPULoadOp.Load,   // keep the letterbox clear from ClearTarget
            FlipMode = SDL3.SDL.FlipMode.None,
            Filter   = OneToOneBlitFilter,
            Cycle    = false,
        };
        SDL3.SDL.BlitGPUTexture(cmdBuf, in blitInfo);
    }

    /// <summary>
    /// Filter for the 1:1 swapchain copy. Equal rectangles should mean no resampling either way;
    /// Nearest leaves no room for a driver to interpolate at the edges.
    /// </summary>
    internal const SDL3.SDL.GPUFilter OneToOneBlitFilter = SDL3.SDL.GPUFilter.Nearest;

    /// <summary>
    /// Clears the entire swapchain texture so the letterbox strip can never show stale contents.
    /// <para>
    /// A blit's <c>LoadOp</c> applies only to its destination region, so it cannot clear the
    /// letterbox; an empty render pass whose colour target uses <c>LoadOp.Clear</c> covers the
    /// whole attachment. This mirrors what the shader path gets for free from its own render
    /// pass clear.
    /// </para>
    /// </summary>
    private static void ClearTarget(IntPtr cmdBuf, IntPtr target, SDL3.SDL.FColor color)
    {
        var colorTarget = new SDL3.SDL.GPUColorTargetInfo
        {
            Texture           = target,
            MipLevel          = 0,
            LayerOrDepthPlane = 0,
            ClearColor        = color,
            LoadOp            = SDL3.SDL.GPULoadOp.Clear,
            StoreOp           = SDL3.SDL.GPUStoreOp.Store,
            Cycle             = false,
        };

        // A span over the stack struct: no per-frame array.
        SdlNativeCalls.Record("SDL_BeginGPURenderPass");
        IntPtr pass = SDL3.SDL.BeginGPURenderPass(
            cmdBuf, new ReadOnlySpan<SDL3.SDL.GPUColorTargetInfo>(in colorTarget), 1u, IntPtr.Zero);
        SDL3.SDL.EndGPURenderPass(pass);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 16-color physical palette (0xAARRGGBB); Default = the former Vga16 table
    // ─────────────────────────────────────────────────────────────────────────

    // The Default physical palette under its historical name, read by reflection by the
    // guard SdlMonochromePaletteTests.GpuPathsUseTheRendererVgaTable. Rendering uses
    // PhysicalPalette (Default unless changed), never this copy.
    private static readonly uint[] Vga16 = GpuPhysicalPalette.Default.Argb.ToArray();

    private static (uint fg, uint bg) DecodeAttr(ReadOnlySpan<uint> palette, byte attr) =>
        (palette[attr & 0x0F], palette[(attr >> 4) & 0x0F]);

    // ─────────────────────────────────────────────────────────────────────────
    // Clear-only frame (fallback before AllocateScreenBuffer is called)
    // ─────────────────────────────────────────────────────────────────────────

    private static readonly SDL3.SDL.FColor s_black = new() { R = 0f, G = 0f, B = 0f, A = 1f };

    // Navy-blue clear — visually confirms the GPU path is active.
    private readonly SDL3.SDL.FColor _clearColor = new() { R = 0.12f, G = 0.20f, B = 0.45f, A = 1.0f };

    // ─────────────────────────────────────────────────────────────────────────
    // Disposal
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Closes the renderer on the window's thread: a waiting frame is dropped, a capture is cancelled, and everything is
    /// released after the GPU is idle. From another thread it throws before anything is touched, so the owner can still
    /// close it. There is no thread to join.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        AssertCanClose();
        CancelDiagnosticCapture();
        _waiting = Waiting.Nothing;
        _disposed = true;

        _glyphCache.Clear();

        // Lost while nothing was drawn: found out now, not by the teardown.
        if (_deviceLost == null) DeviceGone(null);
        if (_device != IntPtr.Zero && _deviceLost == null) SDL3.SDL.WaitForGPUIdle(_device);
        ReleaseEmbedded();
        _termPipeline?.Dispose();
        _termPipeline = null;
        EndShaderCross();

        UnloadFont();
        if (_ttfInitialized)
        {
            SdlNativeCalls.Record("TTF_Quit");
            SDL3.TTF.Quit();
            _ttfInitialized = false;
        }

        // SDL's teardown of a lost device can crash (see the failure rules): it is left to the end of the process.
        // A host's device is the host's to give up: what is ours is released, which SDL only notes down.
        if (_deviceLost != null && Host == null) _device = IntPtr.Zero;
        if (_device != IntPtr.Zero)
        {
            // Captures whose completion was uncertain are safe to free only now: the GPU is idle.
            ReleaseRetainedCapturesAfterIdle();

            if (_screenTex != IntPtr.Zero)
            {
                SDL3.SDL.ReleaseGPUTexture(_device, _screenTex);
                _screenTex = IntPtr.Zero;
            }
            if (_transferBuf != IntPtr.Zero)
            {
                SDL3.SDL.ReleaseGPUTransferBuffer(_device, _transferBuf);
                _transferBuf = IntPtr.Zero;
            }
            ReleaseHosted(ref _hosted);
            ReleaseHosted(ref _hostedNext);
            if (_windowClaimed)
            {
                SdlNativeCalls.Record("SDL_ReleaseWindowFromGPUDevice");
                SDL3.SDL.ReleaseWindowFromGPUDevice(_device, _window);
                _windowClaimed = false;
            }

            if (Host == null)
            {
                SdlNativeCalls.Record("SDL_DestroyGPUDevice");
                SDL3.SDL.DestroyGPUDevice(_device);
            }
            _device = IntPtr.Zero;
        }

        _diag.Dispose();
    }
}
