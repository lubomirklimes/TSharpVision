using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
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

// Frame coherence. The UI thread publishes the latest immutable scene (SceneFrame, from the semantic publisher's
// OnScene). SubmitFrame pins it together with the copied cells under _snapLock, and only when it describes exactly the
// cells being copied: scene.FrameGeneration == ScreenGeneration.Current (SubmitFrame runs on the UI thread inside
// PumpMessages, so Current is the generation of these cells) and the same grid size. Otherwise the frame is pinned without
// a scene and drawn entirely classic; a stale scene is never combined with newer cells. RenderLoop copies the pair
// (_snap → _privateBuf, _snapScene → _frameScene) under the same lock, so the render thread draws exactly that pair; a
// dropped frame (the render thread was busy) is simply replaced by the next pinned pair. Captures pin the pair too.
internal sealed partial class SDLGpuRenderer : IStyledTextRasterizer
{
    // ── UI text runs (render thread only, like every SDL_ttf call) ───────────────────────────────────────────
    // Created on the first styled frame that asks for text (never in classic mode), closed with the fonts (density
    // change, dispose). Sized from the current drawable cell, so it follows the density like the cell glyphs.
    private Rendering.Fonts.SdlUiTextRasterizer? _uiText;
    private bool _uiTextFailed;
    // The typography the UI rasteriser is (or will be) built for. Render thread only.
    private StyledTypography _uiTypography = StyledTypography.System;

    private Rendering.Fonts.SdlUiTextRasterizer? UiText
    {
        get
        {
            if (_uiText != null || _uiTextFailed || _cellGlyphs == null) return _uiText;
            try
            {
                _uiText = CreateUiText(_uiTypography);
                if (_options.DiagnosticsEnabled)
                    Console.Error.WriteLine($"[SDLGpu] uiFont='{_uiText.RegularPath}' semibold='{_uiText.SemiboldPath}' " +
                        $"size={_uiText.PointSize:0.#}pt line={_uiText.TextLineHeight}px");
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
        Rendering.Fonts.SdlUiTextRasterizer text = CreateUiText(typography, memoryFonts: null, out string? fallback);
        UiFontFallbackReason = fallback;
        return text;
    }

    // The same construction for any surface's typography; it touches no state of the screen's own text.
    private Rendering.Fonts.SdlUiTextRasterizer CreateUiText(StyledTypography typography,
        IReadOnlyDictionary<string, byte[]>? memoryFonts, out string? fallbackReason)
    {
        float size = _cellGlyphs!.UniformPointSize * Math.Clamp(typography.SizeScale, StyledTypography.MinScale, StyledTypography.MaxScale);
        IReadOnlyList<Rendering.Fonts.SdlFallbackFont> chain = Rendering.Fonts.SdlFallbackFontChain.Resolve();
        fallbackReason = null;
        // Crisp rendering and the title face (only when the theme styles titles; the default titles otherwise).
        StyledTextRendering rendering = typography.Rendering;
        // ActiveSemibold titles use the UI faces (no title face).
        float? titleScale = typography.HasTitleFace ? typography.TitleSizeScale ?? 1f : null;
        StyledTitleWeight titleWeight = typography.TitleWeight is StyledTitleWeight.Regular ? StyledTitleWeight.Regular : StyledTitleWeight.Semibold;
        // The terminal cell font as the UI face (monospace families); it always opens (it is the cell font).
        if (typography.CellFont)
            return new Rendering.Fonts.SdlUiTextRasterizer(_fontPath, null, _fontPath, size, _cellHeight, chain, rendering, titleScale, titleWeight);
        if (typography.RegularPath != null)
        {
            try
            {
                return new Rendering.Fonts.SdlUiTextRasterizer(typography.RegularPath, typography.SemiboldPath, _fontPath, size, _cellHeight, chain,
                    rendering, titleScale, titleWeight, themeFontCellWidth: _cellWidth, memoryFonts, // Fit the theme's own face
                    sizeScale: Math.Clamp(typography.SizeScale, StyledTypography.MinScale, StyledTypography.MaxScale)); // A TVF's
            }
            catch (Exception ex)
            {
                fallbackReason = $"theme font '{Path.GetFileName(typography.RegularPath)}' could not be opened ({ex.Message})";
                Console.Error.WriteLine($"[SDLGpu] {fallbackReason}; using the system UI font.");
            }
        }
        (string? regular, string? semibold) = Rendering.Fonts.SdlUiFontLocator.Probe();
        return new Rendering.Fonts.SdlUiTextRasterizer(regular, semibold, _fontPath, size, _cellHeight, chain, rendering, titleScale, titleWeight);
    }

    /// <summary>Set when the active theme's UI font could not be opened and the system UI font is used instead.</summary>
    internal string? UiFontFallbackReason { get; private set; }

    /// <summary>Times the UI text rasteriser was rebuilt for a typography change (not colour changes). Tests.</summary>
    internal int UiTypographyRebuilds { get; private set; }

    /// <summary>
    /// Render thread, before a styled frame is recorded with <paramref name="theme"/>: when the theme's
    /// typography differs from the rasteriser's, the rasteriser is closed (rebuilt lazily with the new fonts) and the
    /// pipeline's text atlas is reset (its generation advances, so every projection that used old slots is rebuilt).
    /// Colour, metric, decoration and logo changes never touch the fonts or the atlas.
    /// </summary>
    private void PrepareStyledTheme(StyledTheme theme)
    {
        PrepareCellFace(theme);
        if (theme.Typography.Equals(_uiTypography)) return;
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

    // ── The theme's cell font (render thread only) ──────────────────────────────────────────────────────
    private StyledCellFace? _cellFace;
    private StyledTextRendering _cellFaceRendering;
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
        if (Equals(theme.CellFace, _cellFace) && (_cellFace == null || rendering == _cellFaceRendering)) return;
        ReleaseCellFace();
        // A face that failed is remembered as well: it is not opened and reported again in every frame.
        // The rendering is part of the key for both kinds, although a TVF is always sharp.
        (_cellFace, _cellFaceRendering) = (theme.CellFace, rendering);
        if (_cellFace == null || _termPipeline == null) return;
        _cellFaceGlyphs = CreateCellFace(_cellFace, rendering, memoryFonts: null, _termPipeline, out string? problem);
        CellFontFallbackReason = problem;
    }

    // For the screen's pipeline and for a preview surface's: the source, already set on that pipeline, or null and why.
    private IGpuGlyphSource? CreateCellFace(StyledCellFace face, StyledTextRendering rendering,
        IReadOnlyDictionary<string, byte[]>? memoryFonts, TerminalGpuPipeline pipeline, out string? problem)
    {
        problem = null;
        IGpuGlyphSource? glyphs = null;
        try
        {
            bool tvf = TvfFormat.IsTvfPath(face.Path);
            byte[] bytes = memoryFonts != null && memoryFonts.TryGetValue(face.Path, out byte[]? held) ? held
                : tvf ? TvfReader.ReadBytes(face.Path)
                : File.ReadAllBytes(face.Path); // read once: no file stays open
            glyphs = tvf
                ? new Rendering.Fonts.SdlTvfCellGlyphs(TvfReader.Read(bytes), this, _cellWidth, _cellHeight, _cellGlyphs!.TextBaseline)
                : new Rendering.Fonts.SdlThemeCellGlyphs(bytes, this, _cellGlyphs!, rendering);
            pipeline.SetCellFace(glyphs);
            CellFaceBuilds++;
            if (_options.DiagnosticsEnabled)
            {
                string fitted = glyphs switch
                {
                    Rendering.Fonts.SdlThemeCellGlyphs t =>
                        $"size={t.PointSize:0.#}pt dpiX={t.HorizontalDpi} fixedPitch={t.IsFixedPitch} standard={t.IsStandard}",
                    Rendering.Fonts.SdlTvfCellGlyphs b => $"bitmap={b.Scale.Width}x{b.Scale.Height}px",
                    _ => "",
                };
                Console.Error.WriteLine($"[SDLGpu] cellFont='{Path.GetFileName(face.Path)}' {fitted}");
            }
            return glyphs;
        }
        catch (Exception ex)
        {
            (glyphs as IDisposable)?.Dispose();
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
    private int _styledHover = -1;   // packed (y << 16 | x), -1 = none; written by the UI thread, read per frame

    /// <summary>
    /// The cell under the pointer for styled hover visuals, or (-1, -1). UI thread; the driver sets it only when the
    /// hovered styled target changes and then presents once, so hover never causes idle redraws. Never touches a view.
    /// </summary>
    internal void SetStyledHover(int x, int y) =>
        Volatile.Write(ref _styledHover, x < 0 || y < 0 ? -1 : (y & 0xFFFF) << 16 | (x & 0xFFFF));

    internal (int X, int Y) StyledHover
    {
        get
        {
            int h = Volatile.Read(ref _styledHover);
            return h < 0 ? (-1, -1) : (h & 0xFFFF, h >> 16);
        }
    }

    private SemanticSnapshot? _sceneFrame;
    private SemanticSnapshot? _snapScene;
    private SemanticSnapshot? _frameScene;
    // The theme is pinned with the scene and cells (SubmitFrame, under _snapLock) and drawn from the pin, so
    // one frame never combines scene N with theme N+1. Themes are immutable: a pinned one is never modified.
    private StyledTheme _snapTheme = StyledTheme.Light;
    private StyledTheme _frameTheme = StyledTheme.Light;
    private volatile bool _styledEnabled;
    private volatile StyledTheme _styledTheme = StyledTheme.Light;

    private long _styledPinned, _styledNoScene, _styledGenerationMismatch, _styledSizeMismatch;

    /// <summary>Experimental styled mode (set by the driver). Off: no scene is pinned and frames are classic.</summary>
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

    /// <summary>The latest scene published by the UI thread (null: none). The next submitted frame may pin it.</summary>
    internal SemanticSnapshot? SceneFrame
    {
        get => Volatile.Read(ref _sceneFrame);
        set => Volatile.Write(ref _sceneFrame, value);
    }

    /// <summary>
    /// True while styled frames can be drawn: the shader pipeline exists and its styled resources have not failed.
    /// Before the render thread first tries, this is optimistic.
    /// </summary>
    internal bool StyledAvailable => _termPipeline is { StyledUnavailableReason: null };

    /// <summary>Non-null when styled rendering was tried and is unavailable (frames are then classic).</summary>
    internal string? StyledUnavailableReason =>
        _termPipeline == null ? (_styledEnabled ? "no shader pipeline (CPU compositing)" : null) : _termPipeline.StyledUnavailableReason;

    /// <summary>The result of the last <see cref="SubmitFrame"/> pin.</summary>
    internal StyledPinResult LastPinResult { get; private set; }

    internal long StyledFramesPinned => Interlocked.Read(ref _styledPinned);
    internal long StyledFramesWithoutScene => Interlocked.Read(ref _styledNoScene);
    internal long StyledGenerationMismatches => Interlocked.Read(ref _styledGenerationMismatch);
    internal long StyledSizeMismatches => Interlocked.Read(ref _styledSizeMismatch);

    /// <summary>The scene pinned by the last submit (null: classic). Under the snapshot lock. Tests.</summary>
    internal SemanticSnapshot? PinnedSceneForTesting { get { lock (_snapLock) return _snapScene; } }

    /// <summary>The theme pinned by the last submit. Under the snapshot lock. Tests.</summary>
    internal StyledTheme PinnedThemeForTesting { get { lock (_snapLock) return _snapTheme; } }

    /// <summary>The theme the render thread last took from a pin (render thread). Tests.</summary>
    internal StyledTheme FrameThemeForTesting => _frameTheme;

    /// <summary>
    /// Called by the render thread right after it copied a submitted pair, with its private copies, before drawing.
    /// Device-free coherence tests only; null in normal operation.
    /// </summary>
    internal Action<ScreenBuffer, SemanticSnapshot?>? FrameConsumedForTesting { get; set; }

    // SubmitFrame, under _snapLock: the scene for the cells just copied, or null.
    private SemanticSnapshot? PinScene(uint cols, uint rows)
    {
        _snapTheme = _styledTheme;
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
            case StyledPinResult.Pinned: Interlocked.Increment(ref _styledPinned); return scene;
            case StyledPinResult.NoScene: Interlocked.Increment(ref _styledNoScene); break;
            case StyledPinResult.GenerationMismatch: Interlocked.Increment(ref _styledGenerationMismatch); break;
            case StyledPinResult.SizeMismatch: Interlocked.Increment(ref _styledSizeMismatch); break;
        }
        return null;
    }
}
