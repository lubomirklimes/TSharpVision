using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>Why a submitted frame was pinned without a styled scene (diagnostics).</summary>
internal enum StyledPinResult
{
    /// <summary>Styled mode is off: classic, no scene work at all.</summary>
    Classic,
    /// <summary>A scene was pinned with the cells: the frame is drawn styled.</summary>
    Pinned,
    /// <summary>Styled mode is on but no scene was published yet (or it was cleared).</summary>
    NoScene,
    /// <summary>The latest scene describes another generation than the cells being submitted: whole frame classic.</summary>
    GenerationMismatch,
    /// <summary>The latest scene was captured for another grid size: whole frame classic.</summary>
    SizeMismatch,
}

// Frame coherence. The driver publishes the latest immutable scene (SceneFrame, from the semantic publisher's OnScene).
// SubmitFrame pins it together with the copied cells, and only when it describes exactly the cells being copied:
// scene.FrameGeneration == ScreenGeneration.Current (SubmitFrame runs inside PumpMessages, so Current is the generation of
// these cells) and the same grid size. Otherwise the frame is pinned without a scene and drawn entirely classic; a stale
// scene is never combined with newer cells. A frame that waits for a swapchain image keeps its pair, and a newer frame
// replaces both. Captures copy the pair too.
internal sealed partial class SDLGpuRenderer : IStyledTextRasterizer
{
    // ── UI text runs (SDL_ttf) ───────────────────────────────────────────
    // Created on the first styled frame that asks for text (never in classic mode), closed with the fonts (density
    // change, dispose). Sized from the current drawable cell, so it follows the density like the cell glyphs.
    private Rendering.Fonts.SdlUiTextRasterizer? _uiText;
    private bool _uiTextFailed;
    // The typography the UI rasteriser is (or will be) built for.
    private StyledTypography _uiTypography = StyledTypography.System;

    private Rendering.Fonts.SdlUiTextRasterizer? UiText
    {
        get
        {
            if (_uiText != null || _uiTextFailed || _cellGlyphs == null) return _uiText;
            try
            {
                _uiText = CreateUiText(_uiTypography);
                if (_options.DiagnosticsEnabled) Console.Error.WriteLine($"[SDLGpu] surface=screen {DescribeUiText(_uiText)}");
            }
            catch (Exception ex)
            {
                _uiTextFailed = true;
                Console.Error.WriteLine($"[SDLGpu] UI text fonts unavailable ({ex.Message}).");
            }
            return _uiText;
        }
    }

    // The theme's UI fonts, else the system UI font. A theme font that does not open falls back to the system
    // UI font (reported once), so a styled frame never loses its text to a bad font file.
    private Rendering.Fonts.SdlUiTextRasterizer CreateUiText(StyledTypography typography)
    {
        UiFontFallbackReason = null;
        Rendering.Fonts.SdlUiTextRasterizer text = CreateUiText(typography, BundledUiFonts(typography), ScreenCell, out string? fallback);
        UiFontFallbackReason = fallback;
        return text;
    }

    /// <summary>Bundled UI face files read into memory for the screen's text so far (one per face and build). Tests.</summary>
    internal int BundledUiFontReads { get; private set; }

    // TV20-R2b (R0-037a): the theme's bundled outline UI faces (those the loader knows by content: .ttf/.otf/.ttc inside
    // the theme folder) are read once per build of the rasteriser and opened from memory, so no theme font file stays
    // open (on Windows a replaced font can then be written while the theme is active, and a reload draws the new one).
    // System fonts (no content identity) keep the path-based open. A face that cannot be read, or is larger than the
    // loader allows, is held as empty bytes: it then fails to open exactly as a missing file did (the regular face: the
    // fallback reason and the system UI font; the semibold face: the regular face). Null when there is nothing to hold.
    private Dictionary<string, byte[]>? BundledUiFonts(StyledTypography typography)
    {
        if (typography.CellFont || typography.RegularPath == null) return null;
        Dictionary<string, byte[]>? held = null;
        Hold(typography.RegularPath, typography.RegularContent);
        // Without a semibold file the regular file is the semibold face (and its identity).
        if (typography.SemiboldPath is { } semibold) Hold(semibold, typography.SemiboldContent);
        return held;

        void Hold(string path, string content)
        {
            // A TVF is read whole by its own reader and never stays open: only outline files are held here.
            if (content.Length == 0 || TvfFormat.IsTvfPath(path) || held?.ContainsKey(path) == true) return;
            byte[] bytes;
            try
            {
                var info = new FileInfo(path);
                bytes = info.Length > StyledThemeLoader.MaxBytesFor(path) ? [] : File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                bytes = [];
            }
            BundledUiFontReads++;
            (held ??= new Dictionary<string, byte[]>(StringComparer.Ordinal))[path] = bytes;
        }
    }

    // One line per UI text build (never per frame): the effective faces, their metrics and the display they are for.
    private string DescribeUiText(Rendering.Fonts.SdlUiTextRasterizer text) =>
        $"{text.Describe()} cell={_cellWidth}x{_cellHeight} {DescribeDisplay()}" +
        (UiFontFallbackReason is { } why ? $" fontFallback=\"{why}\"" : "");

    // The density the cell was built for and the display's content scale (which the SDL GPU cell does not follow).
    private string DescribeDisplay()
    {
        SdlNativeCalls.Record("SDL_GetWindowDisplayScale");
        float content = _window != IntPtr.Zero ? SDL3.SDL.GetWindowDisplayScale(_window) : 0f;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"density={_metrics.Density:0.###} contentScale={(content > 0 ? content.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "n/a")}");
    }

    /// <summary>
    /// The cell a theme font is built for: its base glyph source (the fallback of a theme cell font), the
    /// outline rasteriser that sizes UI text and fits a TrueType cell font, the drawable cell and its text baseline. The
    /// screen's is <see cref="ScreenCell"/>; a preview surface with a grid of its own passes its own font set's.
    /// </summary>
    internal readonly record struct SurfaceCell(IGpuGlyphSource BuiltIn, Rendering.Fonts.SdlCellGlyphRasterizer? CellGlyphs,
        int Width, int Height, int Baseline)
    {
        public static SurfaceCell Of(SdlGpuFontSet set) => new(set, set.CellGlyphs, set.CellWidth, set.CellHeight, set.TextBaseline);
    }

    private SurfaceCell ScreenCell => new(this, _cellGlyphs, _cellWidth, _cellHeight, CellTextBaseline);

    // The same construction for any surface's typography; it touches no state of the screen's own text.
    private Rendering.Fonts.SdlUiTextRasterizer CreateUiText(StyledTypography typography,
        IReadOnlyDictionary<string, byte[]>? memoryFonts, SurfaceCell cell, out string? fallbackReason)
    {
        if (cell.CellGlyphs is not { } cellGlyphs)
            throw new InvalidOperationException("no monospace TrueType font is available to size UI text");
        float size = cellGlyphs.UniformPointSize * Math.Clamp(typography.SizeScale, StyledTypography.MinScale, StyledTypography.MaxScale);
        IReadOnlyList<Rendering.Fonts.SdlFallbackFont> chain = Rendering.Fonts.SdlFallbackFontChain.Resolve();
        fallbackReason = null;
        // Crisp rendering and the title face (only when the theme styles titles; the default titles otherwise).
        StyledTextRendering rendering = typography.Rendering;
        // ActiveSemibold titles use the UI faces (no title face).
        float? titleScale = typography.HasTitleFace ? typography.TitleSizeScale ?? 1f : null;
        StyledTitleWeight titleWeight = typography.TitleWeight is StyledTitleWeight.Regular ? StyledTitleWeight.Regular : StyledTitleWeight.Semibold;
        Rendering.Fonts.SdlPixelPolicy pixels = Rendering.Fonts.SdlPixelPolicy.Of(typography);
        StyledBoldSynthesis bold = typography.BoldSynthesis;
        // The terminal cell font as the UI face (monospace families); it always opens (it is the cell font).
        if (typography.CellFont)
            return new Rendering.Fonts.SdlUiTextRasterizer(_fontPath, null, _fontPath, size, cell.Height, chain, rendering, titleScale, titleWeight,
                boldSynthesis: bold);
        if (typography.RegularPath != null)
        {
            try
            {
                return new Rendering.Fonts.SdlUiTextRasterizer(typography.RegularPath, typography.SemiboldPath, _fontPath, size, cell.Height, chain,
                    rendering, titleScale, titleWeight, themeFontCellWidth: cell.Width, memoryFonts, // Fit the theme's own face
                    sizeScale: Math.Clamp(typography.SizeScale, StyledTypography.MinScale, StyledTypography.MaxScale), // A TVF's
                    pixels: pixels, boldSynthesis: bold);
            }
            catch (Exception ex)
            {
                fallbackReason = $"theme font '{Path.GetFileName(typography.RegularPath)}' could not be opened ({ex.Message})";
                Console.Error.WriteLine($"[SDLGpu] {fallbackReason}; using the system UI font.");
            }
        }
        (string? regular, string? semibold) = Rendering.Fonts.SdlUiFontLocator.Probe();
        return new Rendering.Fonts.SdlUiTextRasterizer(regular, semibold, _fontPath, size, cell.Height, chain, rendering, titleScale, titleWeight,
            boldSynthesis: bold);
    }

    /// <summary>Set when the active theme's UI font could not be opened and the system UI font is used instead.</summary>
    internal string? UiFontFallbackReason { get; private set; }

    /// <summary>Times the UI text rasteriser was rebuilt for a typography change (not colour changes). Tests.</summary>
    internal int UiTypographyRebuilds { get; private set; }

    /// <summary>
    /// Before a styled frame is recorded with <paramref name="theme"/>: when the theme's
    /// typography differs from the rasteriser's, the rasteriser is closed (rebuilt lazily with the new fonts) and the
    /// pipeline's text atlas is reset (its generation advances, so every projection that used old slots is rebuilt).
    /// Colour, metric, decoration and logo changes never touch the fonts or the atlas.
    /// </summary>
    private void PrepareStyledTheme(StyledTheme theme)
    {
        PrepareCellFace(theme);
        // The cell graphics choice belongs to the cell font alone: it never rebuilds the UI text.
        if ((theme.Typography with { GraphicGlyphs = _uiTypography.GraphicGlyphs, CellGrid = _uiTypography.CellGrid }).Equals(_uiTypography)) return;
        _uiTypography = theme.Typography;
        if (_uiText == null && !_uiTextFailed) return;   // not built yet: the next use builds it with the new fonts
        DisposeUiText();
        _termPipeline?.ResetStyledText();
        UiTypographyRebuilds++;
    }

    int IStyledTextRasterizer.TextLineHeight => UiText?.TextLineHeight ?? 0;
    int IStyledTextRasterizer.TextBaseline => UiText?.TextBaseline ?? 0;

    StyledTextMetrics IStyledTextRasterizer.TextMetrics => UiText is { } t
        ? new StyledTextMetrics(t.TextLineHeight, t.TextBaseline, t.TextCapTop, t.TitleCapTop) : default;

    StyledTextRaster? IStyledTextRasterizer.RasterizeText(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength) =>
        UiText?.RasterizeText(text, weight, maxWidth, hotkeyOffset, hotkeyLength);

    /// <summary>The UI text rasteriser once created (tests and diagnostics).</summary>
    internal Rendering.Fonts.SdlUiTextRasterizer? UiTextForTesting => _uiText;

    private void DisposeUiText()
    {
        _uiText?.Dispose();
        _uiText = null;
        _uiTextFailed = false;
    }

    // ── The theme's cell font ──────────────────────────────────────────────────────
    private StyledCellFace? _cellFace;
    private StyledTextRendering _cellFaceRendering;
    private StyledGraphicGlyphs _cellFaceGraphics;
    private Rendering.Fonts.SdlPixelPolicy _cellFacePixels;
    private IGpuGlyphSource? _cellFaceGlyphs; // SdlThemeCellGlyphs, or SdlTvfCellGlyphs

    /// <summary>Set when the active theme's cell font could not be used and the built-in cell font is drawn instead.</summary>
    internal string? CellFontFallbackReason { get; private set; }

    /// <summary>Cell font builds so far (never per frame or for a color change). Tests.</summary>
    internal int CellFaceBuilds { get; private set; }

    /// <summary>The screen's theme cell font while one is active. Tests.</summary>
    internal Rendering.Fonts.SdlThemeCellGlyphs? CellFaceForTesting => _cellFaceGlyphs as Rendering.Fonts.SdlThemeCellGlyphs;

    /// <summary>The glyph source of the screen's theme cell font, of either kind. Tests.</summary>
    internal IGpuGlyphSource? CellSourceForTesting => _cellFaceGlyphs;

    private void PrepareCellFace(StyledTheme theme)
    {
        StyledTextRendering rendering = theme.Typography.Rendering;
        StyledGraphicGlyphs graphics = theme.Typography.GraphicGlyphs;
        var pixels = Rendering.Fonts.SdlPixelPolicy.Of(theme.Typography);
        if (Equals(theme.CellFace, _cellFace)
            && (_cellFace == null || (rendering == _cellFaceRendering && graphics == _cellFaceGraphics && pixels == _cellFacePixels))) return;
        ReleaseCellFace();
        // A face that failed is remembered as well: it is not opened and reported again in every frame.
        // The rendering and the graphics source are part of the key for both kinds, although a TVF is always sharp:
        // a new source has a new atlas, so no glyph of the other choice is ever reused.
        (_cellFace, _cellFaceRendering, _cellFaceGraphics, _cellFacePixels) = (theme.CellFace, rendering, graphics, pixels);
        if (_cellFace == null || _termPipeline == null) return;
        _cellFaceGlyphs = CreateCellFace(_cellFace, rendering, graphics, pixels, memoryFonts: null, _termPipeline, ScreenCell, "screen", out string? problem);
        CellFontFallbackReason = problem;
    }

    // For the screen's pipeline and for a preview surface's: the source, already set on that pipeline, or null and why.
    private IGpuGlyphSource? CreateCellFace(StyledCellFace face, StyledTextRendering rendering, StyledGraphicGlyphs graphics,
        Rendering.Fonts.SdlPixelPolicy pixels, IReadOnlyDictionary<string, byte[]>? memoryFonts, TerminalGpuPipeline pipeline,
        SurfaceCell cell, string surface, out string? problem)
    {
        problem = null;
        IGpuGlyphSource? glyphs = null;
        try
        {
            CellStepForTesting?.Invoke("face");
            bool tvf = TvfFormat.IsTvfPath(face.Path);
            byte[] bytes = memoryFonts != null && memoryFonts.TryGetValue(face.Path, out byte[]? held) ? held
                : tvf ? SdlTvfFile.ReadBytes(face.Path)
                : File.ReadAllBytes(face.Path); // read once: no file stays open
            // A bitmap cell (a bitmap base font, or a font-owned grid) has its own baseline; otherwise the outline's.
            glyphs = tvf
                ? new Rendering.Fonts.SdlTvfCellGlyphs(TvfFont.Load(bytes), cell.BuiltIn, cell.Width, cell.Height, cell.Baseline, graphics, pixels)
                : new Rendering.Fonts.SdlThemeCellGlyphs(bytes, cell.BuiltIn,
                    cell.CellGlyphs ?? throw new InvalidOperationException("no monospace TrueType font is available to fit it"),
                    rendering, graphics, pixels);
            pipeline.SetCellFace(glyphs);
            CellFaceBuilds++;
            if (_options.DiagnosticsEnabled)
            {
                // The size that is drawn: the outline's point size only when it is used, the bitmap box otherwise.
                string fitted = glyphs switch
                {
                    Rendering.Fonts.SdlThemeCellGlyphs { PixelFace: not null } t =>
                        $"format=ttf-pixel {t.PixelFit.Describe()} fixedPitch={t.IsFixedPitch} standard={t.IsStandard}",
                    Rendering.Fonts.SdlThemeCellGlyphs t =>
                        $"format=ttf size={t.PointSize:0.#}pt dpiX={t.HorizontalDpi} {t.PixelFit.Describe()} fixedPitch={t.IsFixedPitch} standard={t.IsStandard}",
                    Rendering.Fonts.SdlTvfCellGlyphs b => $"format=tvf {b.PixelFit.Describe()}",
                    _ => "",
                };
                Console.Error.WriteLine($"[SDLGpu] surface={surface} cellFont='{Path.GetFileName(face.Path)}' {fitted} graphics={graphics} " +
                    $"cell={cell.Width}x{cell.Height} cellBaseline={cell.Baseline} {DescribeDisplay()}");
            }
            return glyphs;
        }
        catch (Exception ex)
        {
            (glyphs as IDisposable)?.Dispose();
            if (GpuDeviceLoss.In(ex)) throw; // no other font helps
            problem = $"theme cell font '{Path.GetFileName(face.Path)}' could not be opened ({ex.Message})";
            Console.Error.WriteLine($"[SDLGpu] {problem}; using the built-in cell font.");
            return null;
        }
    }

    private void ReleaseCellFace()
    {
        _termPipeline?.SetCellFace(null);
        (_cellFaceGlyphs as IDisposable)?.Dispose();
        _cellFaceGlyphs = null;
        _cellFace = null;
        CellFontFallbackReason = null;
    }

    // ── Renderer-local hover (presentation only) ────────────────────────────────────────────────────────────
    private int _styledHover = -1;   // packed (y << 16 | x), -1 = none; set by the driver, pinned per frame

    /// <summary>
    /// The cell under the pointer for styled hover visuals, or (-1, -1). The driver sets it only when the
    /// hovered styled target changes and then presents once, so hover never causes idle redraws. Never touches a view.
    /// </summary>
    internal void SetStyledHover(int x, int y) =>
        _styledHover = x < 0 || y < 0 ? -1 : (y & 0xFFFF) << 16 | (x & 0xFFFF);

    internal (int X, int Y) StyledHover => _styledHover < 0 ? (-1, -1) : (_styledHover & 0xFFFF, _styledHover >> 16);

    private SemanticSnapshot? _sceneFrame;
    private bool _styledEnabled;
    private StyledTheme _styledTheme = StyledTheme.Light;

    private long _styledPinned, _styledNoScene, _styledGenerationMismatch, _styledSizeMismatch;

    /// <summary>Styled mode (set by the driver). Off: no scene is pinned and frames are classic.</summary>
    internal bool StyledEnabled
    {
        get => _styledEnabled;
        set => _styledEnabled = value;
    }

    /// <summary>Theme of the next submitted styled frames (pinned with the scene in <see cref="SubmitFrame"/>).</summary>
    internal StyledTheme StyledTheme
    {
        get => _styledTheme;
        set => _styledTheme = value ?? StyledTheme.Light;
    }

    /// <summary>The latest scene published by the driver (null: none). The next submitted frame may pin it.</summary>
    internal SemanticSnapshot? SceneFrame
    {
        get => _sceneFrame;
        set => _sceneFrame = value;
    }

    /// <summary>
    /// True while styled frames can be drawn: the shader pipeline exists and its styled resources have not failed.
    /// Before the first styled frame this is optimistic.
    /// </summary>
    internal bool StyledAvailable =>
        StyledAvailableForTesting || _termPipeline is { StyledUnavailableReason: null };

    /// <summary>
    /// Test seam: reports the styled presentation available without a GPU pipeline (layout tests); set back to false
    /// to inject a styled failure. False in use.
    /// </summary>
    internal bool StyledAvailableForTesting { get; set; }

    /// <summary>Non-null when styled rendering was tried and is unavailable (frames are then classic).</summary>
    internal string? StyledUnavailableReason =>
        _termPipeline == null ? (_styledEnabled ? "no shader pipeline (CPU compositing)" : null) : _termPipeline.StyledUnavailableReason;

    /// <summary>The result of the last <see cref="SubmitFrame"/> pin.</summary>
    internal StyledPinResult LastPinResult { get; private set; }

    internal long StyledFramesPinned => _styledPinned;
    internal long StyledFramesWithoutScene => _styledNoScene;
    internal long StyledGenerationMismatches => _styledGenerationMismatch;
    internal long StyledSizeMismatches => _styledSizeMismatch;

    /// <summary>The scene pinned by the last submit (null: classic). Tests.</summary>
    internal SemanticSnapshot? PinnedSceneForTesting => _frame.Scene;

    /// <summary>The theme pinned by the last submit. Tests.</summary>
    internal StyledTheme PinnedThemeForTesting => _frame.Theme;

    // SubmitFrame: the scene for the cells just copied, or null.
    private SemanticSnapshot? PinScene(uint cols, uint rows)
    {
        if (!_styledEnabled) { LastPinResult = StyledPinResult.Classic; return null; }
        SemanticSnapshot? scene = SceneFrame;
        StyledPinResult result =
            scene == null ? StyledPinResult.NoScene
            : scene.FrameGeneration != ScreenGeneration.Current ? StyledPinResult.GenerationMismatch
            : scene.Columns != cols || scene.Rows != rows ? StyledPinResult.SizeMismatch
            : StyledPinResult.Pinned;
        LastPinResult = result;
        switch (result)
        {
            case StyledPinResult.Pinned: _styledPinned++; return scene;
            case StyledPinResult.NoScene: _styledNoScene++; break;
            case StyledPinResult.GenerationMismatch: _styledGenerationMismatch++; break;
            case StyledPinResult.SizeMismatch: _styledSizeMismatch++; break;
        }
        return null;
    }
}
