using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;

namespace TSharpVision.Drivers.SDL.Gpu;

// Embedded surfaces, render thread only. Each has a pipeline of its own on this device (so its own
// projection cache, masks, atlases, logo and cell table), its own UI rasteriser and one offscreen texture. Nothing here
// exists until a pinned frame has a surface, and everything of a surface is released when one no longer has it.
// The editor's theme, typography and pipeline state are never read or written here.
internal sealed partial class SDLGpuRenderer
{
    private GpuEmbeddedFrame[] _embeddedFrames = [];
    private GpuEmbeddedFrame[] _snapEmbedded = [];
    private GpuEmbeddedFrame[] _frameEmbedded = [];
    private readonly List<EmbeddedSurface> _surfaces = [];
    private readonly List<GpuEmbeddedLayer> _layers = [];
    private int _liveSurfaces;

    /// <summary>The surfaces of the next submitted frame. Set on the UI thread by the driver; pinned with the cells.</summary>
    internal GpuEmbeddedFrame[] EmbeddedFrames
    {
        get => Volatile.Read(ref _embeddedFrames);
        set => Volatile.Write(ref _embeddedFrames, value ?? []);
    }

    /// <summary>Surfaces that hold GPU resources now. Tests.</summary>
    internal int LiveEmbeddedSurfaces => Volatile.Read(ref _liveSurfaces);

    /// <summary>Offscreen renders, UI rasteriser builds and texture creations so far. Tests.</summary>
    internal long EmbeddedRenders { get; private set; }

    internal long EmbeddedFontBuilds { get; private set; }

    internal long EmbeddedTexturesCreated { get; private set; }

    /// <summary>The pipeline of the only surface. Tests.</summary>
    internal TerminalGpuPipeline? EmbeddedPipelineForTesting => _surfaces.Count == 1 ? _surfaces[0].Pipeline : null;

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
        Volatile.Write(ref _liveSurfaces, _surfaces.Count);
    }

    /// <summary>Records the offscreen passes of changed surfaces and lists what the screen frame composes.</summary>
    private List<GpuEmbeddedLayer> RecordEmbedded(IntPtr commandBuffer, GpuEmbeddedFrame[] frames)
    {
        _layers.Clear();
        foreach (GpuEmbeddedFrame frame in frames)
        {
            if (SurfaceOf(frame.Link) is not { } surface || !surface.Record(commandBuffer, frame.Content)) continue;
            _layers.Add(new GpuEmbeddedLayer(surface.Texture, frame.X, frame.Y, frame.Content.Columns, frame.Content.Rows, frame.Visible));
        }
        return _layers;
    }

    private EmbeddedSurface? SurfaceOf(GpuEmbeddedLink link)
    {
        foreach (EmbeddedSurface surface in _surfaces)
            if (ReferenceEquals(surface.Link, link)) return surface;
        return null;
    }

    // A command buffer with recorded surfaces was not submitted: their textures do not hold that content.
    private void InvalidateEmbedded()
    {
        foreach (EmbeddedSurface surface in _surfaces) surface.Invalidate();
    }

    // Before the fonts and the main pipeline go (density change, disposal).
    private void ReleaseEmbedded()
    {
        foreach (EmbeddedSurface surface in _surfaces) surface.Dispose();
        _surfaces.Clear();
        _layers.Clear();
        Volatile.Write(ref _liveSurfaces, 0);
    }

    private sealed class EmbeddedSurface(SDLGpuRenderer renderer, GpuEmbeddedLink link) : IDisposable
    {
        private EmbeddedSource? _source;
        private IntPtr _texture;
        private uint _width, _height;
        private GpuEmbeddedContent? _drawn, _failed;
        private string? _failure;

        public GpuEmbeddedLink Link { get; } = link;

        public TerminalGpuPipeline? Pipeline { get; private set; }

        public IntPtr Texture => _texture;

        public void Ensure(GpuEmbeddedContent content)
        {
            if (ReferenceEquals(content, _drawn) || ReferenceEquals(content, _failed)) return;
            try
            {
                TerminalGpuPipeline main = renderer._termPipeline
                    ?? throw new InvalidOperationException("this GPU backend has no shader pipeline");
                _source ??= new EmbeddedSource(renderer);
                // ShaderCross is process-wide and belongs to the main pipeline.
                Pipeline ??= new TerminalGpuPipeline(renderer._device, renderer._window, renderer._cellWidth, renderer._cellHeight,
                    glyphSource: _source, underlineHeight: renderer._underlineHeight, ownsShaderCross: false);
                if (_source.SetTypography(content.Theme.Typography, content.Fonts)) Pipeline.ResetStyledText();
                _source.SetCellFace(content.Theme, content.Fonts, Pipeline);
                Pipeline.EnsureCapacity((uint)content.Columns, (uint)content.Rows);
                EnsureTexture(main, (uint)(content.Columns * renderer._cellWidth), (uint)(content.Rows * renderer._cellHeight));
                _failed = null;
                _failure = null;
            }
            catch (Exception ex)
            {
                Fail(content, ex.Message);
            }
        }

        /// <summary>True when the texture shows <paramref name="content"/>.</summary>
        public bool Record(IntPtr commandBuffer, GpuEmbeddedContent content)
        {
            if (ReferenceEquals(content, _drawn)) return true;
            if (ReferenceEquals(content, _failed) || Pipeline is not { } pipeline || _texture == IntPtr.Zero) return false;
            _drawn = null;
            try
            {
                pipeline.SetStyled(content.Scene, content.Theme);
                pipeline.SetStyledHover(content.HoverX, content.HoverY);
                // No physical palette and no effect here: both apply once, to the composed screen.
                pipeline.RenderFrame(commandBuffer, _texture, _width, _height, content.Cells, (uint)content.Columns,
                    (uint)content.Rows, content.CaretX, content.CaretY, content.CaretType, GpuPhysicalPalette.Default,
                    GpuDisplayEffect.Default, renderer._metrics.Density);
                if (!pipeline.LastFrameStyled)
                {
                    // A classic picture would not be this theme: nothing is shown.
                    Fail(content, pipeline.StyledUnavailableReason ?? "the scene could not be drawn styled");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Fail(content, ex.Message);
                return false;
            }
            renderer.EmbeddedRenders++;
            _drawn = content;
            Link.Report(_failure, _source?.FontProblem);
            return true;
        }

        public void Invalidate() => _drawn = null;

        private void Fail(GpuEmbeddedContent content, string message)
        {
            _drawn = null;
            _failed = content;
            if (_failure != message) Console.Error.WriteLine($"[SDLGpu] Embedded theme preview unavailable ({message}).");
            _failure = message;
            Link.Report(message, null);
        }

        private void EnsureTexture(TerminalGpuPipeline main, uint width, uint height)
        {
            if (_texture != IntPtr.Zero && width == _width && height == _height) return;
            ReleaseTexture();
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
            _texture = SDL3.SDL.CreateGPUTexture(renderer._device, in info);
            if (_texture == IntPtr.Zero)
                throw new InvalidOperationException($"preview texture {width}x{height}: {SDL3.SDL.GetError()}");
            (_width, _height) = (width, height);
            renderer.EmbeddedTexturesCreated++;
        }

        private void ReleaseTexture()
        {
            // SDL defers the release until the command buffers that use it are done.
            if (_texture != IntPtr.Zero) SDL3.SDL.ReleaseGPUTexture(renderer._device, _texture);
            _texture = IntPtr.Zero;
            _drawn = null;
        }

        public void Dispose()
        {
            ReleaseTexture();
            Pipeline?.Dispose();
            Pipeline = null;
            _source?.Dispose();
            _source = null;
        }
    }

    // A surface's glyph source: the cell font's masks (no colour, so shared) and UI text in the surface's typography.
    private sealed class EmbeddedSource(SDLGpuRenderer renderer)
        : IGpuGlyphSource, IGpuClusterSource, IStyledTextRasterizer, IDisposable
    {
        private StyledTypography _typography = StyledTypography.System;
        private IReadOnlyDictionary<string, byte[]> _fonts = new Dictionary<string, byte[]>();
        private SdlUiTextRasterizer? _text;
        private bool _tried;
        private StyledCellFace? _face;
        private StyledTextRendering _faceRendering;
        private IGpuGlyphSource? _faceGlyphs;
        private string? _textProblem, _faceProblem;

        public string? FontProblem => _faceProblem == null ? _textProblem
            : _textProblem == null ? _faceProblem : $"{_textProblem}; {_faceProblem}";

        /// <summary>This surface's cell font. A snapshot names it by content, so equal bytes rebuild nothing.</summary>
        public void SetCellFace(StyledTheme theme, IReadOnlyDictionary<string, byte[]> fonts, TerminalGpuPipeline pipeline)
        {
            StyledTextRendering rendering = theme.Typography.Rendering;
            if (Equals(theme.CellFace, _face) && (_face == null || rendering == _faceRendering)) return;
            pipeline.SetCellFace(null);
            (_faceGlyphs as IDisposable)?.Dispose();
            _faceGlyphs = null;
            _faceProblem = null;
            (_face, _faceRendering) = (theme.CellFace, rendering);
            if (_face != null) _faceGlyphs = renderer.CreateCellFace(_face, rendering, fonts, pipeline, out _faceProblem);
        }

        /// <summary>True when text drawn so far is of another typography. A font's identity includes its content.</summary>
        public bool SetTypography(StyledTypography typography, IReadOnlyDictionary<string, byte[]> fonts)
        {
            _fonts = fonts;
            if (typography.Equals(_typography)) return false;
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
                try
                {
                    _text = renderer.CreateUiText(_typography, _fonts, out string? fallback);
                    _textProblem = fallback;
                    renderer.EmbeddedFontBuilds++;
                }
                catch (Exception ex)
                {
                    _textProblem = $"UI text fonts are unavailable ({ex.Message})";
                }
                return _text;
            }
        }

        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => renderer.CreateKey(ch, phase);

        public byte[]? GetAlpha(GpuGlyphKey key) => renderer.GetAlpha(key);

        public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
            renderer.PhaseForCell(column, row, cellWidth, cellHeight);

        public SdlClusterGlyph? GetCluster(ReadOnlySpan<char> cluster, int cells) => renderer.GetCluster(cluster, cells);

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
            _text?.Dispose();
            _text = null;
            _tried = false;
        }
    }
}
