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
/// Rendering strategy per frame:
///   1. Composite entire screen buffer into a CPU-side RGBA8 pixel buffer
///      (background fill + SDL_ttf glyph alpha-blend).
///   2. Upload that buffer to a persistent GPU "screen texture" via a
///      transfer buffer + copy pass.
///   3. Acquire the swapchain texture (<c>WaitAndAcquireGPUSwapchainTexture</c>
///      — the key latency measurement point for macOS investigation).
///   4. Blit the screen texture to the swapchain with <c>BlitGPUTexture</c>
///      (format-converting blit; no custom shaders required).
///   5. Submit the command buffer.
/// </summary>
internal sealed partial class SDLGpuRenderer : IRenderer, IDisposable, IGpuGlyphSource, IGpuClusterSource
{
    private const int DefaultFontPtSize   = 20;
    private const int MaxGlyphCacheSize   = 4096;

    private readonly IntPtr  _window;
    private readonly SDLGpuOptions _options;
    private readonly SDLGpuPerformanceDiagnostics _diag;

    // Font params (passed in from SDLGpuDriver / ScreenDriverFactory)
    private readonly string? _fontName;
    private readonly int?    _fontSize;
    private readonly FontFitMode _fontFit;

    // Font / cell metrics (populated in Initialize)
    private IntPtr _font       = IntPtr.Zero;
    private IntPtr _symbolFont = IntPtr.Zero;
    private string? _symbolFontPath;

    // Font glyph → cell mask, shared placement with SDLRenderer.
    private SdlCellGlyphRasterizer? _cellGlyphs;

    // Grapheme clusters (lead cells): one primary font per cluster, shared with SDLRenderer.
    private SdlClusterRasterizer? _clusters;
    private volatile bool _colorGlyphs;

    /// <summary>The cluster rasteriser (font chain, fitted sizes, counters) for qualification.</summary>
    internal SdlClusterRasterizer? ClustersForTesting => _clusters;

    /// <summary>
    /// True when the last font load found a colour emoji font whose reference glyph rasterised in colour. Written when
    /// the font loads (initialisation or a density change), readable from any thread.
    /// </summary>
    internal bool ColorGlyphsAvailable => _colorGlyphs;
    private string _fontPath = string.Empty;
    private int    _cellWidth  = 8;
    private int    _cellHeight = 16;
    private int    _underlineHeight = SdlCellMetrics.LogicalUnderlineHeight;
    private int    _ascent;

    // Cell size at 1× (measured once from the configured font size) and at the active pixel
    // density. _cellWidth/_cellHeight are the drawable-pixel cell the render thread draws with.
    private int            _logicalCellWidth;
    private int            _logicalCellHeight;
    private SdlCellMetrics _metrics;

    // Pixel density: requested by the driver (main thread), applied by the render thread before
    // its next frame, which re-rasterises the font and rebuilds the atlas at the new size.
    private volatile float _requestedDensity = 1f;
    private float          _activeDensity    = 1f;

    // Physical palette and display effect: written by the driver (any thread), read once per frame
    // by the render thread. A reference/enum-sized write is atomic; volatile publishes it.
    private volatile GpuPhysicalPalette _physicalPalette = GpuPhysicalPalette.Default;
    private volatile GpuDisplayEffect   _displayEffect   = GpuDisplayEffect.Default;

    /// <summary>
    /// Physical palette. A non-Default palette is applied once to the whole composed frame (shader: the
    /// final-frame pass of <see cref="TerminalGpuPipeline"/>; CPU fallback: <see cref="GpuPhysicalPalette.TransformRgba"/>
    /// after graphics, before Scanlines); the source layers always use the VGA table. Default is the identity and is
    /// never run. Takes effect on the next frame; the render thread reads it once per frame.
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
    /// <see cref="PresentedEffect"/>). Takes effect on the next frame; the render thread reads it once per frame.
    /// Changing it rebuilds no font or atlas.
    /// </summary>
    internal GpuDisplayEffect DisplayEffect
    {
        get => _displayEffect;
        set => _displayEffect = value;
    }

    // The effect the render thread read for the frame it is presenting (once per RenderLoop
    // iteration). The capture served in that iteration rerenders with the same value, so a capture
    // shows what was presented even if DisplayEffect changes concurrently.
    private GpuDisplayEffect _frameEffect = GpuDisplayEffect.Default;

    // The palette pinned for the frame being presented, like _frameEffect (the capture uses the same value).
    private GpuPhysicalPalette _framePalette = GpuPhysicalPalette.Default;

    /// <summary>Which stage applied the physical palette to the last presented frame. Diagnostics and tests.</summary>
    internal GpuPaletteStageKind PresentedPaletteStage => _presentedPaletteStage;
    private volatile GpuPaletteStageKind _presentedPaletteStage = GpuPaletteStageKind.None;

    // Pixel graphics layers (IPixelGraphicsDriver). The UI thread publishes an immutable frame; SubmitFrame pins it
    // with the cell snapshot under _snapLock, so text and graphics of one presented frame always belong together.
    private PixelGraphicsFrame _graphicsFrame = PixelGraphicsFrame.Empty;
    private PixelGraphicsFrame _snapGraphics  = PixelGraphicsFrame.Empty;
    private PixelGraphicsFrame _frameGraphics = PixelGraphicsFrame.Empty;
    private readonly List<DeviceRect> _graphicsRects = new();

    /// <summary>The layers the next submitted frame shows. Set on the UI thread by the driver.</summary>
    internal PixelGraphicsFrame GraphicsFrame
    {
        get => Volatile.Read(ref _graphicsFrame);
        set => Volatile.Write(ref _graphicsFrame, value ?? PixelGraphicsFrame.Empty);
    }

    // Logical layer coordinates to drawable pixels at the density the render thread draws with.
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

    // Written by the render thread after each presented frame; read by the driver (any thread).
    private volatile GpuDisplayEffect _presentedEffect = GpuDisplayEffect.Default;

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
    private bool   _disposed;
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
        _fontName = fontName;
        _fontSize = fontSize;
        _fontFit  = fontFit;
        _diag     = diag;
    }

    /// <summary>How text is fitted into the cell (<c>[graphics] fontFit</c>).</summary>
    internal FontFitMode FontFit => _fontFit;

    /// <summary>The shared glyph rasteriser (fit mode, common text size, baseline) for qualification.</summary>
    internal SdlCellGlyphRasterizer? GlyphsForTesting => _cellGlyphs;

    // ─────────────────────────────────────────────────────────────────────────
    // Font probing / metrics
    // ─────────────────────────────────────────────────────────────────────────
    // Font path lookup lives in SdlFontLocator and cell metrics in SdlFontMetrics, shared with
    // SDLRenderer and the glyph-diagnostic tool.

    private void TryAddSymbolFallback(float ptSize)
    {
        string? symbolPath = SdlFontLocator.ProbeSymbolFontPath();
        if (symbolPath == null) return;

        _symbolFont = SDL3.TTF.OpenFont(symbolPath, ptSize);
        if (_symbolFont == IntPtr.Zero) return;

        SDL3.TTF.AddFallbackFont(_font, _symbolFont);
        _symbolFontPath = symbolPath;
        if (_options.DiagnosticsEnabled)
            Console.Error.WriteLine($"[SDLGpu] symbolFallback='{symbolPath}'");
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
        if (!SDL3.SDL.ClaimWindowForGPUDevice(_device, _window))
            throw GpuUnavailable(backendName, $"[SDLGpu] SDL_ClaimWindowForGPUDevice failed: {SDL3.SDL.GetError()}");
        _windowClaimed = true;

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
        forcedBackend is null ? new SdlGpuUnavailableException(message) : new InvalidOperationException(message);

    private void TryCreateGpuPipeline()
    {
        if (_font == IntPtr.Zero) return;
        try
        {
            if (SimulatePipelineFailureForTesting)
                throw new InvalidOperationException("shader pipeline disabled by native-pixel qualification");
            _termPipeline = new TerminalGpuPipeline(
                _device, _window, _cellWidth, _cellHeight,
                glyphSource: this, underlineHeight: _underlineHeight);
            if (_options.DiagnosticsEnabled)
                Console.Error.WriteLine("[SDLGpu] GPU pipeline active (shader-based rendering).");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"[SDLGpu] GPU pipeline unavailable ({ex.Message}); using CPU compositing.");
            _termPipeline = null;
        }
    }

    /// <summary>
    /// Opens the configured font for <paramref name="density"/>. The cell's logical size comes from
    /// the font at its configured point size (measured once); glyphs are rasterised from a handle at
    /// <c>pointSize × density</c> into the drawable-pixel cell, so text keeps its visual size and is
    /// rendered natively instead of being magnified by the compositor.
    /// </summary>
    private void LoadFont(float density)
    {
        try
        {
            if (!_ttfInitialized)
            {
                if (!SDL3.TTF.Init())
                    throw new InvalidOperationException($"SDL_ttf init failed: {SDL3.SDL.GetError()}");
                _ttfInitialized = true;
            }
            if (StartupFaultForTesting == SdlGpuStartupFault.Font)
                throw new InvalidOperationException("No suitable monospace font found (simulated for testing).");

            int ptSize = _fontSize ?? DefaultFontPtSize;
            if (_logicalCellWidth == 0)
            {
                string? fontPath = null;
                if (!string.IsNullOrWhiteSpace(_fontName))
                {
                    fontPath = SdlFontLocator.ProbeFontPathByName(_fontName);
                    if (fontPath == null)
                        Console.Error.WriteLine(
                            $"[SDLGpu] Font '{_fontName}' not found; falling back to default.");
                }
                fontPath ??= SdlFontLocator.ProbeFontPath();

                if (fontPath == null)
                {
                    throw new InvalidOperationException("No suitable monospace font found.");
                }

                IntPtr logicalFont = SDL3.TTF.OpenFont(fontPath, ptSize);
                if (logicalFont == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        $"[SDLGpu] Could not open font '{fontPath}': {SDL3.SDL.GetError()}");
                }
                SdlFontMetrics.ComputeMetrics(logicalFont, out _logicalCellWidth, out _logicalCellHeight);
                SDL3.TTF.CloseFont(logicalFont);
                _fontPath = fontPath;
            }

            _metrics         = SdlCellMetrics.ForDensity(_logicalCellWidth, _logicalCellHeight, density);
            _cellWidth       = _metrics.PixelWidth;
            _cellHeight      = _metrics.PixelHeight;
            _underlineHeight = _metrics.UnderlineHeight;

            float rasterPt = _metrics.RasterPointSize(ptSize);
            _font = SDL3.TTF.OpenFont(_fontPath, rasterPt);
            if (_font == IntPtr.Zero)
            {
                throw new InvalidOperationException(
                    $"[SDLGpu] Could not open font '{_fontPath}': {SDL3.SDL.GetError()}");
            }
            _ascent = SDL3.TTF.GetFontAscent(_font);

            if (_options.DiagnosticsEnabled)
                Console.Error.WriteLine(
                    $"[SDLGpu] font='{_fontPath}' ptSize={ptSize} rasterPt={rasterPt:0.##} " +
                    $"cell={_cellWidth}x{_cellHeight} ascent={_ascent} {_metrics.Describe()}");

            TryAddSymbolFallback(rasterPt);

            _cellGlyphs = new SdlCellGlyphRasterizer(
                _font, _fontPath, rasterPt, _symbolFontPath, _cellWidth, _cellHeight, _fontFit);
            if (_options.DiagnosticsEnabled)
                Console.Error.WriteLine(
                    $"[SDLGpu] textBaseline={_cellGlyphs.TextBaseline} " +
                    $"descenderDepth={_cellGlyphs.DescenderDepth} accentOverflow={_cellGlyphs.AccentOverflow} " +
                    $"fontFit={_cellGlyphs.FontFit} textSize={_cellGlyphs.UniformPointSize}pt");

            _generatedGlyphs = new CellGlyphBitmapCache(
                new Cp437GlyphGenerator(_cellWidth, _cellHeight,
                    Cp437GlyphGeneratorOptions.Default with { ShadingDotSize = _metrics.ShadingDotSize }));

            _clusters = new SdlClusterRasterizer(
                _fontPath, _cellGlyphs.UniformPointSize, _cellWidth, _cellHeight, _cellGlyphs.TextBaseline,
                SdlFallbackFontChain.Resolve());
            _colorGlyphs = _clusters.ColorGlyphsAvailable;
            if (_options.DiagnosticsEnabled)
                Console.Error.WriteLine(
                    $"[SDLGpu] clusterFonts={string.Join(" > ", _clusters.Fonts.Select(f => $"{f.Role}:{Path.GetFileName(f.Path)}"))} " +
                    $"colorGlyphs={_clusters.ColorGlyphsAvailable}");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"[SDLGpu] Font load failed: {ex.Message}", ex);
        }
    }

    /// <summary>Closes the fonts and rasteriser opened by <see cref="LoadFont"/>; SDL_ttf stays initialised.</summary>
    private void UnloadFont()
    {
        DisposeUiText();
        ReleaseCellFace();
        _clusters?.Dispose();
        _clusters = null;
        _cellGlyphs?.Dispose();
        _cellGlyphs = null;

        if (_font != IntPtr.Zero)
        {
            SDL3.TTF.ClearFallbackFonts(_font);
            SDL3.TTF.CloseFont(_font);
            _font = IntPtr.Zero;
        }
        if (_symbolFont != IntPtr.Zero)
        {
            SDL3.TTF.CloseFont(_symbolFont);
            _symbolFont = IntPtr.Zero;
        }
        _symbolFontPath = null;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Pixel density changes (window moved to a display with another scale)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Asks the render thread to switch to <paramref name="density"/> before its next frame and
    /// returns the cell metrics it will use, so the driver can recompute the grid and mouse
    /// mapping immediately on the main thread. No SDL_ttf or GPU call happens here.
    /// </summary>
    internal SdlCellMetrics RequestPixelDensity(float density)
    {
        SdlCellMetrics next = SdlCellMetrics.ForDensity(_logicalCellWidth, _logicalCellHeight, density);
        _requestedDensity = next.Density;
        return next;
    }

    /// <summary>Times the font and atlas were rebuilt for a new density. Diagnostics and tests.</summary>
    internal int DensityRebuilds { get; private set; }

    /// <summary>
    /// Render thread: re-rasterises the font and rebuilds the glyph cache and atlas when the
    /// requested density differs from the active one. Runs only on a change, never per frame.
    /// </summary>
    private void ApplyPendingDensity()
    {
        float requested = _requestedDensity;
        if (requested == _activeDensity || _device == IntPtr.Zero) return;

        SDL3.SDL.WaitForGPUIdle(_device);
        ReleaseEmbedded();
        _termPipeline?.Dispose();
        _termPipeline = null;
        _glyphCache.Clear();
        UnloadFont();

        LoadFont(requested);
        TryCreateGpuPipeline();
        _activeDensity = requested;
        DensityRebuilds++;

        if (_options.DiagnosticsEnabled)
            Console.Error.WriteLine(
                $"[SDLGpu] pixelDensity change → {_metrics.Describe()} " +
                $"atlas={_termPipeline?.AtlasSize ?? 0}px/{_termPipeline?.AtlasCapacity ?? 0} slots");
    }

    private void ApplyPresentMode(SDL3.SDL.GPUPresentMode presentMode)
    {
        if (!SDL3.SDL.WindowSupportsGPUPresentMode(_device, _window, presentMode))
        {
            Console.Error.WriteLine(
                $"[SDLGpu] Present mode '{presentMode}' not supported; using default.");
            return;
        }

        bool ok = SDL3.SDL.SetGPUSwapchainParameters(
            _device, _window, SDL3.SDL.GPUSwapchainComposition.SDR, presentMode);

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

        SDL3.SDL.GetWindowSize(window, out int logW, out int logH);
        SDL3.SDL.GetWindowSizeInPixels(window, out int pixW, out int pixH);
        Console.Error.WriteLine(
            $"[SDLGpu] window logical={logW}x{logH} pixels={pixW}x{pixH} " +
            $"density={SDL3.SDL.GetWindowPixelDensity(window):F2} " +
            $"scale={SDL3.SDL.GetWindowDisplayScale(window):F2} " +
            $"highPixelDensity={((SDL3.SDL.GetWindowFlags(window) & SDL3.SDL.WindowFlags.HighPixelDensity) != 0 ? "on" : "off")}");
        Console.Error.WriteLine($"[SDLGpu] {_metrics.Describe()}");

        Console.Error.WriteLine(
            $"[SDLGpu] mode={(_options.Continuous ? "continuous" : "on-demand")} " +
            $"allowedFrames={_options.AllowedFramesInFlight?.ToString() ?? "(default)"} " +
            $"presentMode={_options.PresentMode?.ToString() ?? "(default)"}");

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

    // ─────────────────────────────────────────────────────────────────────────
    // Render thread — compositing and GPU work on a background thread
    // ─────────────────────────────────────────────────────────────────────────

    // Render() copies a snapshot of the ScreenBuffer, signals the render thread,
    // and returns immediately so the driver's event loop is never blocked by CPU
    // compositing or GPU submit latency. The render thread also owns all SDL_TTF
    // glyph-rendering calls, which must come from a single thread.

    private Thread?                          _renderThread;
    private readonly SemaphoreSlim           _frameReady = new(0, 1);
    private readonly CancellationTokenSource _renderCts  = new();

    // Snapshot — written by main thread, copied by render thread (both under _snapLock).
    private readonly object _snapLock = new();
    private ScreenBuffer?   _snap;
    private uint            _snapCols;
    private uint            _snapRows;
    private long            _snapFrame;  // frames submitted so far; identifies the snapshot

    // Private render-thread buffer — populated from snapshot; main thread never touches it.
    private ScreenBuffer? _privateBuf;
    private uint          _privateCols;
    private uint          _privateRows;

    // Timestamp (Stopwatch ticks) written by SubmitFrame, read by RenderLoop to measure
    // render-thread wake latency (OS scheduling delay between signal and actual wakeup).
    private long _submitTimestamp;

    internal void StartRenderThread()
    {
        _renderThread = new Thread(RenderLoop)
        {
            IsBackground = true,
            Name         = "SDLGpu.Render",
        };
        _renderThread.Start();
    }

    private void SubmitFrame(ScreenBuffer screenBuffer, uint cols, uint rows)
    {
        if (_renderCts.IsCancellationRequested) return;
        lock (_snapLock)
        {
            if (_snap == null || _snapCols != cols || _snapRows != rows)
                _snap = new ScreenBuffer((ushort)cols, (ushort)rows);
            _snapCols = cols;
            _snapRows = rows;
            for (uint row = 0; row < rows; row++)
                for (uint col = 0; col < cols; col++)
                    _snap.SetChar(col, row, screenBuffer.GetChar(col, row));
            _snapGraphics = GraphicsFrame;
            _snapEmbedded = EmbeddedFrames;
            _snapScene = PinScene(cols, rows);
            _snapFrame++;
            PinCaptureFrame(cols, rows);
        }
        if (_frameReady.CurrentCount == 0)
        {
            Interlocked.Exchange(ref _submitTimestamp, Stopwatch.GetTimestamp());
            _frameReady.Release();
        }
    }

    private void RenderLoop()
    {
        while (true)
        {
            try   { _frameReady.Wait(_renderCts.Token); }
            catch (OperationCanceledException) { break; }
            if (_renderCts.IsCancellationRequested) break;

            if (_options.DiagnosticsEnabled)
            {
                long wakeTs   = Stopwatch.GetTimestamp();
                long submitTs = Interlocked.Read(ref _submitTimestamp);
                if (submitTs != 0)
                    _diag.RecordWakeLatency(Stopwatch.GetElapsedTime(submitTs, wakeTs));
            }

            uint cols, rows;
            lock (_snapLock)
            {
                cols = _snapCols;
                rows = _snapRows;
                if (_privateBuf == null || _privateCols != cols || _privateRows != rows)
                {
                    _privateBuf  = new ScreenBuffer((ushort)cols, (ushort)rows);
                    _privateCols = cols;
                    _privateRows = rows;
                }
                for (uint row = 0; row < rows; row++)
                    for (uint col = 0; col < cols; col++)
                        _privateBuf.SetChar(col, row, _snap!.GetChar(col, row));
                _frameGraphics = _snapGraphics;
                _frameEmbedded = _snapEmbedded;
                _frameScene = _snapScene;
                _frameTheme = _snapTheme;
            }
            FrameConsumedForTesting?.Invoke(_privateBuf!, _frameScene);
            _frameEffect = _displayEffect;
            _framePalette = _physicalPalette;
            RenderSync(_privateBuf!, 0, 0, cols, rows);
            ServeCaptureRequest();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // IRenderer — non-blocking submit; actual work runs on the render thread
    // ─────────────────────────────────────────────────────────────────────────

    public void Render(
        ScreenBuffer screenBuffer,
        uint regionX, uint regionY, uint regionWidth, uint regionHeight)
    {
        SubmitFrame(screenBuffer, regionWidth, regionHeight);
    }

    private void RenderSync(
        ScreenBuffer screenBuffer,
        uint regionX, uint regionY, uint regionWidth, uint regionHeight)
    {
        if (_device == IntPtr.Zero) return;

        ApplyPendingDensity();

        var frameSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;

        if (_termPipeline != null)
        {
            // Grow vertex buffers before acquiring a command buffer (requires WaitForGPUIdle).
            _termPipeline.EnsureCapacity(regionWidth, regionHeight);
            EnsureEmbedded(_frameEmbedded);
            // Classic, also while no swapchain image can be had. A frame that merely lacks its scene keeps the font.
            if (_frameScene == null && !_styledEnabled) ReleaseCellFace();

            // GPU pipeline path: no CPU compositing, vertex data built on GPU.
            IntPtr cmdBuf = SDL3.SDL.AcquireGPUCommandBuffer(_device);
            if (cmdBuf == IntPtr.Zero)
            {
                Console.Error.WriteLine($"[SDLGpu] AcquireGPUCommandBuffer failed: {SDL3.SDL.GetError()}");
                return;
            }

            var swapSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
            bool acquired = SDL3.SDL.WaitAndAcquireGPUSwapchainTexture(
                cmdBuf, _window, out IntPtr swapTex, out uint swapW, out uint swapH);
            swapSw?.Stop();

            if (!acquired || swapTex == IntPtr.Zero)
            {
                SDL3.SDL.SubmitGPUCommandBuffer(cmdBuf);
                _diag.RecordSwapchainSkipped();
                Interlocked.Increment(ref _framesSkipped);
                return;
            }
            if (swapSw != null) _diag.RecordAcquireSwapchain(swapSw.Elapsed);

            GpuGridLayout shaderLayout = GpuGridLayout.Compute(
                (int)swapW, (int)swapH, (int)regionWidth, (int)regionHeight,
                _cellWidth, _cellHeight);
            LogGridScalingIfChanged(shaderLayout, regionWidth, regionHeight, "shader");

            _termPipeline.SetGraphics(_frameGraphics, GraphicsScale);
            if (_frameScene != null) PrepareStyledTheme(_frameTheme);
            _termPipeline.SetStyled(_frameScene, _frameTheme);
            (int hoverX, int hoverY) = StyledHover;
            _termPipeline.SetStyledHover(hoverX, hoverY);
            _termPipeline.SetEmbedded(RecordEmbedded(cmdBuf, _frameEmbedded));
            var (vertexBuild, gpuRecord) = _termPipeline.RenderFrame(
                cmdBuf, swapTex, swapW, swapH,
                screenBuffer, regionWidth, regionHeight,
                _cursorX, _cursorY, _cursorType, _framePalette, _frameEffect, _metrics.Density);
            _presentedEffect = _termPipeline.LastDrawnEffect;
            _presentedPaletteStage = _termPipeline.LastPaletteStage;
            if (_options.DiagnosticsEnabled)
            {
                _diag.RecordVertexBuild(vertexBuild);
                _diag.RecordRenderPass(gpuRecord);
                if (_termPipeline.LastFrameStyled) _diag.RecordStyledBuild(_termPipeline.LastStyledBuild);
            }

            var submitSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
            SDL3.SDL.SubmitGPUCommandBuffer(cmdBuf);
            submitSw?.Stop();
            if (submitSw != null) _diag.RecordSubmit(submitSw.Elapsed);
            Interlocked.Increment(ref _framesPresented);

            frameSw?.Stop();
            if (frameSw != null) _diag.RecordFrame(frameSw.Elapsed);
            _diag.MaybeReportSummary();
            return;
        }

        // CPU compositing fallback (original path).
        uint screenW = regionWidth  * (uint)_cellWidth;
        uint screenH = regionHeight * (uint)_cellHeight;
        EnsureScreenTexture(screenW, screenH);
        if (_screenTex == IntPtr.Zero) return;

        // Step 1: composite full screen into CPU pixel buffer.
        var compositeSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        CompositeScreen(screenBuffer, regionX, regionY, regionWidth, regionHeight, screenW);
        RasterizeGraphics(_frameGraphics, screenW, screenH);
        ApplyCpuPhysicalPalette(_framePalette, screenW, screenH);
        ApplyDisplayEffect(_frameEffect, screenW, screenH);
        compositeSw?.Stop();
        if (compositeSw != null) _diag.RecordComposite(compositeSw.Elapsed);

        // Step 2: acquire GPU command buffer + swapchain texture.
        IntPtr cmdBuf2 = SDL3.SDL.AcquireGPUCommandBuffer(_device);
        if (cmdBuf2 == IntPtr.Zero)
        {
            Console.Error.WriteLine($"[SDLGpu] AcquireGPUCommandBuffer failed: {SDL3.SDL.GetError()}");
            return;
        }

        var swapSw2 = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        bool acquired2 = SDL3.SDL.WaitAndAcquireGPUSwapchainTexture(
            cmdBuf2, _window, out IntPtr swapTex2, out uint swapW2, out uint swapH2);
        swapSw2?.Stop();

        if (!acquired2 || swapTex2 == IntPtr.Zero)
        {
            // GPU error or window minimized — no swapchain image to render into.
            SDL3.SDL.SubmitGPUCommandBuffer(cmdBuf2);
            _diag.RecordSwapchainSkipped();
            Interlocked.Increment(ref _framesSkipped);
            return;
        }

        if (swapSw2 != null) _diag.RecordAcquireSwapchain(swapSw2.Elapsed);

        // Step 3: upload CPU pixels → screen texture; clear the target; blit 1:1 → swapchain.
        var passSw2 = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        RecordFallbackFrame(cmdBuf2, swapTex2, swapW2, swapH2, regionWidth, regionHeight, screenW, screenH);
        _presentedEffect = CpuFallbackEffect(_frameEffect);
        _presentedPaletteStage = _framePalette.IsIdentity ? GpuPaletteStageKind.None : GpuPaletteStageKind.FinalFrame;
        passSw2?.Stop();
        if (passSw2 != null) _diag.RecordRenderPass(passSw2.Elapsed);

        // Step 4: submit.
        var submitSw2 = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        SDL3.SDL.SubmitGPUCommandBuffer(cmdBuf2);
        submitSw2?.Stop();
        if (submitSw2 != null) _diag.RecordSubmit(submitSw2.Elapsed);
        Interlocked.Increment(ref _framesPresented);

        frameSw?.Stop();
        if (frameSw != null) _diag.RecordFrame(frameSw.Elapsed);
        _diag.MaybeReportSummary();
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

        ClearSwapchain(cmdBuf, target);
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

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase)
    {
        if (!_generatedGlyphs.Generator.RequiresPhase(ch))
            return GpuGlyphKey.PhaseIndependent(ch);

        GlyphPhase normalized = phase.Normalized();
        return new GpuGlyphKey((uint)ch, normalized.X, normalized.Y);
    }

    /// <summary>Cell-sized alpha mask for <paramref name="key"/>, memoised.</summary>
    public byte[]? GetAlpha(GpuGlyphKey key)
    {
        if (_glyphCache.TryGetValue(key, out byte[]? cached)) return cached;

        if (_glyphCache.Count >= MaxGlyphCacheSize) _glyphCache.Clear();

        char ch = key.Character;
        byte[]? alpha = TryGenerateGlyphAlpha(ch, key.Phase) ?? RenderGlyphToAlpha(ch);

        _glyphCache[key] = alpha;
        return alpha;
    }

    /// <summary>
    /// Convenience overload for the CPU-compositing fallback, which works in cell coordinates
    /// rather than atlas keys. Routes through exactly the same key construction and cache as the
    /// shader path, so both paths are guaranteed to see the same bytes.
    /// </summary>
    private byte[]? GetOrCreateGlyphAlpha(char ch, GlyphPhase phase) =>
        GetAlpha(CreateKey(ch, phase));

    /// <summary>Generated CP437 B0-DF alpha, or <c>null</c> when the character is out of range.</summary>
    private byte[]? TryGenerateGlyphAlpha(char ch, GlyphPhase phase)
    {
        if (!_generatedGlyphs.TryGet(ch, phase, out AlphaBitmap bitmap))
            return null;

        GeneratedGlyphValidator.EnsureExpectedSize(bitmap, _cellWidth, _cellHeight, ch);
        return bitmap.Alpha;
    }

    /// <summary>
    /// Cell-sized font glyph mask from the shared <see cref="SdlCellGlyphRasterizer"/>: the same
    /// bytes SDLRenderer tints, so both back-ends agree about where a font glyph sits in its cell.
    /// Generated B0-DF glyphs never reach this method.
    /// </summary>
    private byte[]? RenderGlyphToAlpha(char ch) => _cellGlyphs?.Rasterize(ch);

    // ─────────────────────────────────────────────────────────────────────────
    // GPU screen texture management
    // ─────────────────────────────────────────────────────────────────────────

    private void EnsureScreenTexture(uint w, uint h)
    {
        if (_screenTex != IntPtr.Zero && _screenTexW == w && _screenTexH == h) return;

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
            Console.Error.WriteLine($"[SDLGpu] CreateGPUTexture({w}x{h}) failed: {SDL3.SDL.GetError()}");
            return;
        }

        _screenTexW = w;
        _screenTexH = h;

        uint byteSize = w * h * 4;
        var tbInfo = new SDL3.SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUTransferBufferUsage.Upload,
            Size  = byteSize,
        };
        _transferBuf = SDL3.SDL.CreateGPUTransferBuffer(_device, in tbInfo);

        if (_transferBuf == IntPtr.Zero)
            Console.Error.WriteLine($"[SDLGpu] CreateGPUTransferBuffer failed: {SDL3.SDL.GetError()}");

        _cpuPixels = new byte[byteSize];
    }

    private void UploadScreenTexture(IntPtr cmdBuf, uint w, uint h)
    {
        if (_transferBuf == IntPtr.Zero || _screenTex == IntPtr.Zero) return;

        IntPtr mapped = SDL3.SDL.MapGPUTransferBuffer(_device, _transferBuf, false);
        if (mapped == IntPtr.Zero) return;

        Marshal.Copy(_cpuPixels, 0, mapped, _cpuPixels.Length);
        SDL3.SDL.UnmapGPUTransferBuffer(_device, _transferBuf);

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
    /// area keeps the clear colour written by <see cref="ClearSwapchain"/> just before this.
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
            LoadOp   = SDL3.SDL.GPULoadOp.Load,   // keep the letterbox clear from ClearSwapchain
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
    private static void ClearSwapchain(IntPtr cmdBuf, IntPtr swapTex)
    {
        var colorTarget = new SDL3.SDL.GPUColorTargetInfo
        {
            Texture           = swapTex,
            MipLevel          = 0,
            LayerOrDepthPlane = 0,
            ClearColor        = new SDL3.SDL.FColor { R = 0f, G = 0f, B = 0f, A = 1f },
            LoadOp            = SDL3.SDL.GPULoadOp.Clear,
            StoreOp           = SDL3.SDL.GPUStoreOp.Store,
            Cycle             = false,
        };

        // A span over the stack struct: no per-frame array.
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

    // Navy-blue clear — visually confirms the GPU path is active.
    private SDL3.SDL.FColor _clearColor = new() { R = 0.12f, G = 0.20f, B = 0.45f, A = 1.0f };

    public bool RenderFrame()
    {
        var frameSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;

        IntPtr cmdBuf = SDL3.SDL.AcquireGPUCommandBuffer(_device);
        if (cmdBuf == IntPtr.Zero)
        {
            Console.Error.WriteLine($"[SDLGpu] AcquireGPUCommandBuffer failed: {SDL3.SDL.GetError()}");
            return false;
        }

        var swapSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        bool acquired = SDL3.SDL.WaitAndAcquireGPUSwapchainTexture(
            cmdBuf, _window, out IntPtr swapTex, out _, out _);
        swapSw?.Stop();

        if (!acquired || swapTex == IntPtr.Zero)
        {
            SDL3.SDL.SubmitGPUCommandBuffer(cmdBuf);
            _diag.RecordSwapchainSkipped();
            return false;
        }

        if (swapSw != null) _diag.RecordAcquireSwapchain(swapSw.Elapsed);

        var passSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        SDL3.SDL.GPUColorTargetInfo[] colorTargets = { new()
        {
            Texture           = swapTex,
            MipLevel          = 0,
            LayerOrDepthPlane = 0,
            ClearColor        = _clearColor,
            LoadOp            = SDL3.SDL.GPULoadOp.Clear,
            StoreOp           = SDL3.SDL.GPUStoreOp.Store,
            Cycle             = false,
        }};
        IntPtr pass = SDL3.SDL.BeginGPURenderPass(cmdBuf, colorTargets, 1u, IntPtr.Zero);
        SDL3.SDL.EndGPURenderPass(pass);
        passSw?.Stop();
        if (passSw != null) _diag.RecordRenderPass(passSw.Elapsed);

        var submitSw = _options.DiagnosticsEnabled ? Stopwatch.StartNew() : null;
        SDL3.SDL.SubmitGPUCommandBuffer(cmdBuf);
        submitSw?.Stop();
        if (submitSw != null) _diag.RecordSubmit(submitSw.Elapsed);

        frameSw?.Stop();
        if (frameSw != null) _diag.RecordFrame(frameSw.Elapsed);
        _diag.MaybeReportSummary();
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Disposal
    // ─────────────────────────────────────────────────────────────────────────

    public void Dispose() => Dispose(TimeSpan.FromSeconds(2));

    internal void Dispose(TimeSpan shutdownTimeout)
    {
        if (_disposed) return;

        CancelDiagnosticCapture();
        // Stop the render thread before releasing any GPU or TTF resources.
        _renderCts.Cancel();
        try { _frameReady.Release(); } catch (SemaphoreFullException) { }
        if (_renderThread != null && !_renderThread.Join(shutdownTimeout))
            throw new TimeoutException("The SDL GPU render worker has not stopped; its resources are retained. Retry shutdown after it exits.");
        _renderThread = null;
        _disposed = true;

        _glyphCache.Clear();

        ReleaseEmbedded();
        _termPipeline?.Dispose();
        _termPipeline = null;

        UnloadFont();
        if (_ttfInitialized)
        {
            SDL3.TTF.Quit();
            _ttfInitialized = false;
        }

        if (_device != IntPtr.Zero)
        {
            SDL3.SDL.WaitForGPUIdle(_device);
            // Captures whose completion was uncertain are safe to free only now.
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
            if (_windowClaimed)
            {
                SDL3.SDL.ReleaseWindowFromGPUDevice(_device, _window);
                _windowClaimed = false;
            }

            SDL3.SDL.DestroyGPUDevice(_device);
            _device = IntPtr.Zero;
        }

        _diag.Dispose();
    }
}
