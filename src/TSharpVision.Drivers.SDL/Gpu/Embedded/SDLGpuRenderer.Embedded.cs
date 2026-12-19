using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;

namespace TSharpVision.Drivers.SDL.Gpu;

// Embedded surfaces. Each has a pipeline of its own on this device (so its own
// projection cache, masks, atlases, logo and cell table), its own UI rasteriser and one offscreen texture. Nothing here
// exists until a pinned frame has a surface, and everything of a surface is released when one no longer has it.
// The editor's theme, typography and pipeline state are never read or written here.
//
// TV20-R2c: a surface has its own geometry (PreviewGeometry, carried by each content): its cell is the one its theme's
// grid decision gives, not the host's. The fonts of that cell come from a font set: the screen's own when it is built
// for the same density and grid (no copy), otherwise one the surface owns (SdlGpuFontSet, built like the screen's and
// closed with the surface). A cell change builds the new set and pipeline before the old ones go; when that fails the
// last picture stays and is reported as kept. The texture is the view's pixel rectangle; the grid is anchored top-left
// and the remainder is letterbox.
internal sealed partial class SDLGpuRenderer
{
    private GpuEmbeddedFrame[] _embeddedFrames = [];
    private readonly List<EmbeddedSurface> _surfaces = [];
    private readonly List<GpuEmbeddedLayer> _layers = [];
    private int _ownedSurfaceSets;
    private long _surfaceArea; // pixels of the textures the surfaces hold now

    /// <summary>
    /// The most pixels of all surface textures together, twice what one may have
    /// (<see cref="PreviewGeometry.MaxSurfaceArea"/>): 75,497,472 pixels, 288 MiB at 4 bytes each. So the largest preview
    /// can still be replaced by another of its size, whose texture is created before the old one goes. A texture that does
    /// not fit is refused with its reason, and the surface keeps its last picture. It bounds these textures only, not
    /// atlases, pipelines or what a driver allocates; SDL keeps a released texture until the frames in flight are done.
    /// </summary>
    internal const long MaxSurfacesArea = 2 * PreviewGeometry.MaxSurfaceArea;

    /// <summary>The limit in force. Tests set a small one.</summary>
    internal long SurfacesAreaLimitForTesting { get; set; } = MaxSurfacesArea;

    /// <summary>Pixels of the surface textures held now. Tests.</summary>
    internal long SurfacesArea => _surfaceArea;

    /// <summary>The surfaces of the next submitted frame. Set by the driver; pinned with the cells.</summary>
    internal GpuEmbeddedFrame[] EmbeddedFrames
    {
        get => _embeddedFrames;
        set => _embeddedFrames = value ?? [];
    }

    /// <summary>Surfaces that hold GPU resources now. Tests.</summary>
    internal int LiveEmbeddedSurfaces => _surfaces.Count;

    /// <summary>Font sets owned by surfaces now (not the screen's, shared). Tests.</summary>
    internal int OwnedEmbeddedFontSets => _ownedSurfaceSets;

    /// <summary>Offscreen renders, UI rasteriser builds and texture creations so far. Tests.</summary>
    internal long EmbeddedRenders { get; private set; }

    internal long EmbeddedFontBuilds { get; private set; }

    internal long EmbeddedTexturesCreated { get; private set; }

    /// <summary>Surface cell changes (a new pipeline for another cell) and font sets built for surfaces. Tests.</summary>
    internal long EmbeddedCellChanges { get; private set; }

    internal long EmbeddedFontSetBuilds { get; private set; }

    /// <summary>Typography reports built (once per font or geometry change, never per frame). Tests.</summary>
    internal long EmbeddedReports { get; private set; }

    /// <summary>
    /// Test seam: called before a surface builds a cell (<c>cell</c>: font set and
    /// pipeline) and before it creates a texture (<c>texture</c>); an exception stands for the failure of that step.
    /// Null in use.
    /// </summary>
    internal Action<string, PreviewGeometry>? EmbeddedStepForTesting { get; set; }

    /// <summary>The pipeline of the only surface. Tests.</summary>
    internal TerminalGpuPipeline? EmbeddedPipelineForTesting => _surfaces.Count == 1 ? _surfaces[0].Pipeline : null;

    /// <summary>The font set the only surface draws with (the screen's when shared). Tests.</summary>
    internal SdlGpuFontSet? EmbeddedFontSetForTesting => _surfaces.Count == 1 ? _surfaces[0].FontSet : null;

    /// <summary>The texture size of the only surface. Tests.</summary>
    internal (int Width, int Height) EmbeddedTextureSizeForTesting => _surfaces.Count == 1 ? _surfaces[0].TextureSize : default;

    /// <summary>
    /// Before a command buffer is acquired (growing a pipeline waits for the GPU): releases the surfaces that
    /// <paramref name="frames"/> no longer has and readies the others.
    /// </summary>
    private void EnsureEmbedded(GpuEmbeddedFrame[] frames)
    {
        if (frames.Length == 0 && _surfaces.Count == 0) return;
        for (int i = _surfaces.Count - 1; i >= 0; i--)
        {
            bool used = false;
            foreach (GpuEmbeddedFrame frame in frames) used |= ReferenceEquals(frame.Link, _surfaces[i].Link);
            if (used) continue;
            _surfaces[i].Dispose();
            _surfaces.RemoveAt(i);
        }
        foreach (GpuEmbeddedFrame frame in frames)
        {
            EmbeddedSurface? surface = SurfaceOf(frame.Link);
            if (surface == null)
            {
                surface = new EmbeddedSurface(this, frame.Link);
                _surfaces.Add(surface);
            }
            surface.Ensure(frame.Content);
        }
    }

    /// <summary>Records the offscreen passes of changed surfaces and lists what the screen frame composes.</summary>
    private List<GpuEmbeddedLayer> RecordEmbedded(IntPtr commandBuffer, GpuEmbeddedFrame[] frames)
    {
        _layers.Clear();
        foreach (GpuEmbeddedFrame frame in frames)
        {
            if (SurfaceOf(frame.Link) is not { } surface || surface.Record(commandBuffer, frame.Content) is not { } shown) continue;
            _layers.Add(new GpuEmbeddedLayer(surface.Texture, frame.X, frame.Y, shown.Width, shown.Height,
                shown.HostCellWidth, shown.HostCellHeight, frame.Visible));
        }
        return _layers;
    }

    private EmbeddedSurface? SurfaceOf(GpuEmbeddedLink link)
    {
        foreach (EmbeddedSurface surface in _surfaces)
            if (ReferenceEquals(surface.Link, link)) return surface;
        return null;
    }

    // Before the fonts and the main pipeline go (density change, disposal): a surface may share the screen's font set.
    private void ReleaseEmbedded()
    {
        foreach (EmbeddedSurface surface in _surfaces) surface.Dispose();
        _surfaces.Clear();
        _layers.Clear();
    }

    // What draws the cells without a theme cell font, for the report.
    private string DescribeBaseCell(SdlGpuFontSet? set)
    {
        string outline = _fontPath.Length == 0 ? "no outline face"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"'{Path.GetFileName(_fontPath)}' {(set?.RasterPointSize ?? 0f):0.#}pt");
        return _baseFont.IsBitmap
            ? $"bitmap '{Path.GetFileName(_baseFont.BitmapPath)}' (outline fallback {outline})"
            : outline;
    }

    private sealed class EmbeddedSurface(SDLGpuRenderer renderer, GpuEmbeddedLink link) : IDisposable
    {
        private EmbeddedSource? _source;
        private SdlGpuFontSet? _owned;          // null while the screen's set is shared
        private (float Density, SdlBitmapGrid? Grid)? _cellKey;
        private IntPtr _texture;
        private uint _width, _height;
        private GpuEmbeddedContent? _drawn, _failed;
        private PreviewGeometry? _shown;        // the geometry of the picture in the texture
        private long _refusedArea;              // pixels _failed needs that the limit of all surfaces did not leave; else 0
        private string? _failure;
        private PreviewTypographyReport? _report;
        private (PreviewGeometry, PreviewGridDecision, int)? _reportKey;
        // What could not be built is not tried again for the same typography: a hover, caret or colour change makes new
        // content, and a font set or texture that fails on every one would stall the application. A cell (font set and
        // pipeline) by its density and grid; a picture (vertex buffers and texture) by its geometry, so
        // another size tries a picture again, but not a cell. Another grid, density or typography tries both, and so does
        // reopening the preview (a new surface).
        private ((float Density, SdlBitmapGrid? Grid) Cell, StyledTypography Typography, StyledCellFace? Face, string Message)? _cellFailure;
        private (PreviewGeometry Geometry, StyledTypography Typography, StyledCellFace? Face, string Message)? _pictureFailure;

        public GpuEmbeddedLink Link { get; } = link;

        public TerminalGpuPipeline? Pipeline { get; private set; }

        public IntPtr Texture => _texture;

        public SdlGpuFontSet? FontSet => _owned ?? (Pipeline != null ? renderer._fontSet : null);

        public (int Width, int Height) TextureSize => ((int)_width, (int)_height);

        public void Ensure(GpuEmbeddedContent content)
        {
            if (ReferenceEquals(content, _drawn)) return;
            // Refused for the sake of other surfaces: tried again as soon as they leave room, and only then.
            if (ReferenceEquals(content, _failed) && (_refusedArea == 0 || !Fits(_refusedArea))) return;
            _refusedArea = 0;
            try
            {
                TerminalGpuPipeline main = renderer._termPipeline
                    ?? throw new InvalidOperationException("this GPU backend has no shader pipeline");
                PreviewGeometry geometry = content.Geometry;
                if (geometry.IsEmpty) throw new InvalidOperationException("not one whole preview cell fits the view");
                // Before anything is built, so that a refused size leaves the picture, its cell and its fonts as they are.
                if (geometry.SurfaceProblem is { } tooLarge) throw new InvalidOperationException(tooLarge);
                long area = geometry.Width == _width && geometry.Height == _height ? 0 : (long)geometry.Width * geometry.Height;
                if (!Fits(area))
                {
                    _refusedArea = area;
                    throw new InvalidOperationException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"the previews are too large together: {geometry.Width}x{geometry.Height} px more than the {renderer._surfaceArea / 1_000_000.0:0.0} million pixels in use, at most {renderer.SurfacesAreaLimitForTesting / 1_000_000.0:0.0} million; close another preview or make its window smaller"));
                }
                if (_pictureFailure is { } p && p.Geometry.Equals(geometry) && p.Typography.Equals(content.Theme.Typography)
                    && Equals(p.Face, content.Theme.CellFace))
                    throw new InvalidOperationException(p.Message);
                if (Pipeline == null || _cellKey != (geometry.Density, geometry.Grid))
                {
                    (float, SdlBitmapGrid?) wanted = (geometry.Density, geometry.Grid);
                    if (_cellFailure is { } f && f.Cell == wanted && f.Typography.Equals(content.Theme.Typography)
                        && Equals(f.Face, content.Theme.CellFace))
                        throw new InvalidOperationException(f.Message);
                    try { SwitchCell(geometry); }
                    catch (Exception ex)
                    {
                        _cellFailure = (wanted, content.Theme.Typography, content.Theme.CellFace, ex.Message);
                        throw;
                    }
                    _cellFailure = null;
                }
                EmbeddedSource source = _source!;
                if (source.SetTypography(content.Theme.Typography, content.Fonts)) Pipeline!.ResetStyledText();
                source.SetCellFace(content.Theme, content.Fonts, Pipeline!);
                try
                {
                    Pipeline!.EnsureCapacity((uint)content.Columns, (uint)content.Rows);
                    EnsureTexture(main, geometry);
                }
                catch (Exception ex)
                {
                    _pictureFailure = (geometry, content.Theme.Typography, content.Theme.CellFace, ex.Message);
                    throw;
                }
                _pictureFailure = null;
                _failed = null;
                _failure = null;
            }
            catch (Exception ex) when (!GpuDeviceLoss.In(ex))
            {
                Fail(content, ex.Message);
            }
        }

        // The surface's own old texture counts too: it goes only after the new one was created. A smaller one is always
        // allowed: it leaves less in use than before, and for that moment no more than what was allowed plus itself.
        private bool Fits(long area) => area <= (long)_width * _height || renderer._surfaceArea + area <= renderer.SurfacesAreaLimitForTesting;

        // A new cell: the new set and pipeline are complete before the old ones go, so a failure keeps the old picture.
        private void SwitchCell(PreviewGeometry geometry)
        {
            renderer.EmbeddedStepForTesting?.Invoke("cell", geometry);
            bool shared = renderer._fontSet is { } screen && screen.Matches(geometry.Density, geometry.Grid);
            SdlGpuFontSet? owned = null;
            TerminalGpuPipeline? pipeline = null;
            try
            {
                if (!shared)
                {
                    owned = renderer.BuildFontSet(geometry.Density, geometry.Grid, preview: true);
                    renderer.EmbeddedFontSetBuilds++;
                }
                SurfaceCell cell = owned != null ? SurfaceCell.Of(owned) : renderer.ScreenCell;
                IGpuClusterSource? clusters = owned != null ? owned : renderer;
                var source = new EmbeddedSource(renderer, cell, clusters);
                pipeline = new TerminalGpuPipeline(renderer._device, renderer._targetFormat, cell.Width, cell.Height,
                    glyphSource: source, underlineHeight: owned?.UnderlineHeight ?? renderer._underlineHeight);
                if (Pipeline != null)
                {
                    // The old pipeline may still be read by a command buffer in flight; a cell change is rare.
                    SDL3.SDL.WaitForGPUIdle(renderer._device);
                    ReleaseResources();
                }
                (Pipeline, _source, _owned, _cellKey) = (pipeline, source, owned, (geometry.Density, geometry.Grid));
                if (owned != null) renderer._ownedSurfaceSets++;
                renderer.EmbeddedCellChanges++;
                _report = null;
                _reportKey = null;
                if (renderer._options.DiagnosticsEnabled)
                    Console.Error.WriteLine($"[SDLGpu] surface=preview cell={cell.Width}x{cell.Height} grid=" +
                        $"{(geometry.Grid is { } g ? g.Describe(geometry.Density) : "base")} fontSet={(owned != null ? "own" : "screen")} " +
                        $"view={geometry.Width}x{geometry.Height} cells={geometry.Columns}x{geometry.Rows}");
            }
            catch
            {
                pipeline?.Dispose();
                owned?.Dispose();
                throw;
            }
        }

        /// <summary>
        /// The geometry of the picture the texture holds after recording <paramref name="content"/>: its own when it was
        /// drawn, the last valid one when it failed after an earlier picture, or null when nothing can be composed.
        /// </summary>
        public PreviewGeometry? Record(IntPtr commandBuffer, GpuEmbeddedContent content)
        {
            if (ReferenceEquals(content, _drawn)) return _shown;
            if (ReferenceEquals(content, _failed) || Pipeline is not { } pipeline || _texture == IntPtr.Zero || _source is not { } source)
                return Kept();
            _drawn = null;
            try
            {
                pipeline.SetStyled(content.Scene, content.Theme);
                // No physical palette and no effect here: both apply once, to the composed screen.
                pipeline.RenderFrame(commandBuffer, _texture, _width, _height, content.Cells, (uint)content.Columns,
                    (uint)content.Rows, content.CaretX, content.CaretY, content.CaretType, GpuPhysicalPalette.Default,
                    GpuDisplayEffect.Default, content.Geometry.Density);
                if (!pipeline.LastFrameStyled)
                {
                    // A classic picture would not be this theme: nothing is shown.
                    Fail(content, pipeline.StyledUnavailableReason ?? "the scene could not be drawn styled");
                    _shown = null;
                    return null;
                }
                if (!pipeline.LastFrameDrawn) throw new InvalidOperationException($"the vertex buffers could not be written: {SDL3.SDL.GetError()}");
            }
            catch (Exception ex) when (!GpuDeviceLoss.In(ex))
            {
                Fail(content, ex.Message);
                _shown = null;
                return null;
            }
            renderer.EmbeddedRenders++;
            _drawn = content;
            _shown = content.Geometry;
            Link.Report(_failure, source.FontProblem);
            Link.Drawn(content.Generation, ReportFor(content, source));
            return _shown;
        }

        // A content that could not be prepared: the last picture is still composed where it fits the host's cell.
        private PreviewGeometry? Kept() => _shown != null && _texture != IntPtr.Zero && _width == _shown.Width && _height == _shown.Height
            ? _shown : null;

        private PreviewTypographyReport ReportFor(GpuEmbeddedContent content, EmbeddedSource source)
        {
            var key = (content.Geometry, content.Grid, source.FontVersion);
            if (_report != null && _reportKey == key) return _report;
            _report = PreviewTypographyReport.Build(content.Theme, content.Geometry, content.Grid,
                renderer.DescribeBaseCell(FontSet), source.CellFace, source.CellFaceProblem, source.BuiltText, source.TextProblem);
            _reportKey = key;
            renderer.EmbeddedReports++;
            return _report;
        }

        private void Fail(GpuEmbeddedContent content, string message)
        {
            _drawn = null;
            _failed = content;
            // TV20-R2c: an earlier picture stays composed; it is reported as kept, not as this content.
            string reported = _shown != null && Kept() != null ? $"kept the last valid preview ({message})" : message;
            if (_failure != reported) Console.Error.WriteLine($"[SDLGpu] Embedded theme preview: {reported}.");
            _failure = reported;
            Link.Report(reported, null);
        }

        private void EnsureTexture(TerminalGpuPipeline main, PreviewGeometry geometry)
        {
            uint width = (uint)geometry.Width, height = (uint)geometry.Height;
            if (_texture != IntPtr.Zero && width == _width && height == _height) return;
            renderer.EmbeddedStepForTesting?.Invoke("texture", geometry);
            var info = new SDL3.SDL.GPUTextureCreateInfo
            {
                Type = SDL3.SDL.GPUTextureType.TextureType2D,
                Format = main.ColorTargetFormat,
                Usage = SDL3.SDL.GPUTextureUsageFlags.ColorTarget | SDL3.SDL.GPUTextureUsageFlags.Sampler,
                Width = width,
                Height = height,
                LayerCountOrDepth = 1,
                NumLevels = 1,
                SampleCount = SDL3.SDL.GPUSampleCount.SampleCount1,
            };
            // The new texture first: when it cannot be created the old one (and its picture) stays.
            IntPtr texture = SDL3.SDL.CreateGPUTexture(renderer._device, in info);
            if (texture == IntPtr.Zero)
                throw new InvalidOperationException($"preview texture {width}x{height}: {SDL3.SDL.GetError()}");
            ReleaseTexture();
            _texture = texture;
            (_width, _height) = (width, height);
            renderer._surfaceArea += (long)width * height;
            renderer.EmbeddedTexturesCreated++;
        }

        private void ReleaseTexture()
        {
            // SDL defers the release until the command buffers that use it are done.
            if (_texture != IntPtr.Zero) SDL3.SDL.ReleaseGPUTexture(renderer._device, _texture);
            renderer._surfaceArea -= (long)_width * _height;
            _texture = IntPtr.Zero;
            (_width, _height) = (0, 0);
            _drawn = null;
            _shown = null;
        }

        // The pipeline, its glyph source and the owned set (never the screen's), not the texture.
        private void ReleaseResources()
        {
            Pipeline?.Dispose();
            Pipeline = null;
            _source?.Dispose();
            _source = null;
            if (_owned != null)
            {
                _owned.Dispose();
                _owned = null;
                renderer._ownedSurfaceSets--;
            }
            _cellKey = null;
        }

        public void Dispose()
        {
            ReleaseTexture();
            ReleaseResources();
            _report = null;
            _reportKey = null;
        }
    }

    // A surface's glyph source for one cell: the base glyphs and clusters of its font set (the screen's, or its own),
    // its theme cell font's masks and UI text in its typography.
    private sealed class EmbeddedSource(SDLGpuRenderer renderer, SurfaceCell cell, IGpuClusterSource? clusters)
        : IGpuGlyphSource, IGpuClusterSource, IStyledTextRasterizer, IDisposable
    {
        private StyledTypography _typography = StyledTypography.System;
        private IReadOnlyDictionary<string, byte[]> _fonts = new Dictionary<string, byte[]>();
        private SdlUiTextRasterizer? _text;
        private bool _tried;
        private StyledCellFace? _face;
        private StyledTextRendering _faceRendering;
        private StyledGraphicGlyphs _faceGraphics;
        private SdlPixelPolicy _facePixels;
        private IGpuGlyphSource? _faceGlyphs;
        private string? _textProblem, _faceProblem;

        /// <summary>Advances whenever the text or the cell font is built or dropped (the report follows it).</summary>
        public int FontVersion { get; private set; }

        // What the preview shows differently from its theme: a font that failed. (TV20-R2c: a font-owned grid is applied
        // in the preview's own geometry, so it is no difference any more.)
        public string? FontProblem
        {
            get
            {
                string?[] parts = [_textProblem, _faceProblem];
                string joined = string.Join("; ", parts.Where(p => p != null));
                return joined.Length == 0 ? null : joined;
            }
        }

        public IGpuGlyphSource? CellFace => _faceGlyphs;

        public string? CellFaceProblem => _faceProblem;

        public SdlUiTextRasterizer? BuiltText => _text;

        public string? TextProblem => _textProblem;

        /// <summary>This surface's cell font. A snapshot names it by content, so equal bytes rebuild nothing.</summary>
        public void SetCellFace(StyledTheme theme, IReadOnlyDictionary<string, byte[]> fonts, TerminalGpuPipeline pipeline)
        {
            StyledTextRendering rendering = theme.Typography.Rendering;
            StyledGraphicGlyphs graphics = theme.Typography.GraphicGlyphs;
            var pixels = SdlPixelPolicy.Of(theme.Typography);
            if (Equals(theme.CellFace, _face)
                && (_face == null || (rendering == _faceRendering && graphics == _faceGraphics && pixels == _facePixels))) return;
            pipeline.SetCellFace(null);
            (_faceGlyphs as IDisposable)?.Dispose();
            _faceGlyphs = null;
            _faceProblem = null;
            FontVersion++;
            (_face, _faceRendering, _faceGraphics, _facePixels) = (theme.CellFace, rendering, graphics, pixels);
            if (_face != null)
                _faceGlyphs = renderer.CreateCellFace(_face, rendering, graphics, pixels, fonts, pipeline, cell, "preview", out _faceProblem);
        }

        /// <summary>True when text drawn so far is of another typography. A font's identity includes its content.</summary>
        public bool SetTypography(StyledTypography typography, IReadOnlyDictionary<string, byte[]> fonts)
        {
            _fonts = fonts;
            // The cell graphics choice is the cell font's (SetCellFace): it never rebuilds the text.
            if ((typography with { GraphicGlyphs = _typography.GraphicGlyphs, CellGrid = _typography.CellGrid }).Equals(_typography)) return false;
            _typography = typography;
            DisposeText();
            _textProblem = null;
            return true;
        }

        private SdlUiTextRasterizer? Text
        {
            get
            {
                if (_tried) return _text;
                _tried = true;
                FontVersion++;
                try
                {
                    _text = renderer.CreateUiText(_typography, _fonts, cell, out string? fallback);
                    _textProblem = fallback;
                    renderer.EmbeddedFontBuilds++;
                    if (renderer._options.DiagnosticsEnabled)
                        Console.Error.WriteLine($"[SDLGpu] surface=preview {_text.Describe()} cell={cell.Width}x{cell.Height} " +
                            renderer.DescribeDisplay() + (fallback != null ? $" fontFallback=\"{fallback}\"" : ""));
                }
                catch (Exception ex)
                {
                    _textProblem = $"UI text fonts are unavailable ({ex.Message})";
                }
                return _text;
            }
        }

        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => cell.BuiltIn.CreateKey(ch, phase);

        public byte[]? GetAlpha(GpuGlyphKey key) => cell.BuiltIn.GetAlpha(key);

        public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
            cell.BuiltIn.PhaseForCell(column, row, cellWidth, cellHeight);

        public SdlClusterGlyph? GetCluster(ReadOnlySpan<char> cluster, int cells) => clusters?.GetCluster(cluster, cells);

        public int TextLineHeight => Text?.TextLineHeight ?? 0;

        public int TextBaseline => Text?.TextBaseline ?? 0;

        public StyledTextMetrics TextMetrics => Text is { } text
            ? new StyledTextMetrics(text.TextLineHeight, text.TextBaseline, text.TextCapTop, text.TitleCapTop)
            : default;

        public StyledTextRaster? RasterizeText(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength) =>
            Text?.RasterizeText(text, weight, maxWidth, hotkeyOffset, hotkeyLength);

        public void Dispose()
        {
            DisposeText();
            (_faceGlyphs as IDisposable)?.Dispose();
            _faceGlyphs = null;
            _face = null;
        }

        private void DisposeText()
        {
            if (_tried) FontVersion++;
            _text?.Dispose();
            _text = null;
            _tried = false;
        }
    }
}
