using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu;

// Styled composition (opt-in). With a pinned semantic scene the frame is recorded as
//   clear → styled underlay (painter order) → masked cell backgrounds → masked glyphs (theme-coloured GlyphOnly glyphs)
//         → masked clusters → theme logo → UI text runs → styled overlay (icons, marks, shadows, caret)
//         → pixel graphics (unchanged, still over text) → Scanlines → post effects (both apply to the styled scene too)
// The underlay and overlay are one instanced draw each (StyledShapeVert/Frag.hlsl); every instance is clipped to one
// rectangle in the vertex shader (a per-region scissor), so the draws need no scissor state. UI text runs are one draw
// of textured quads (GlyphVert + ClusterFrag) over the RGBA text atlas, clipped on the CPU.
//
// Nothing here exists until the first frame with a scene: a classic frame (no scene) runs the classic path with an empty
// mask, which is byte-identical to the classic vertex build. A failure to create the styled resources is logged once
// (StyledUnavailableReason); every later frame renders classic. A failure of only the text path (no rasteriser, text
// pipeline or atlas) is logged once too: frames stay styled with the GlyphOnly text policy, never half.
internal sealed unsafe partial class TerminalGpuPipeline
{
    // The scene the next RenderFrame draws and the theme it uses (set by the renderer right before each call, like
    // SetGraphics). Null = classic.
    private SemanticSnapshot? _styledScene;
    private StyledTheme _styledTheme = StyledTheme.Light;
    private int _styledHoverX = -1, _styledHoverY = -1;

    private IntPtr _styledPipeline;
    private IntPtr _styledInstanceBuf;
    private IntPtr _styledTransferBuf;
    private int    _styledCapacity;            // instances
    private string? _styledUnavailableReason;

    // UI text path.
    private IntPtr _styledTextPipeline;
    private StyledTextAtlas? _styledTextAtlas;
    private IntPtr _styledTextVertexBuf;
    private IntPtr _styledTextTransferBuf;
    private int    _styledTextCapacity;        // vertices
    private GlyphVertex[] _styledTextScratch = new GlyphVertex[6 * 64];
    private int    _styledTextVertexCount;
    private string? _styledTextUnavailableReason;
    private bool   _styledTextTried;

    // Theme logo: one RGBA texture per decoded image, drawn by the text pipeline (same shader, own sampler).
    // A new image always gets a NEW texture; the old one is released through SDL's deferred release, so a frame still
    // in flight keeps sampling the texture it was recorded with. Nothing is ever overwritten in place.
    private IntPtr _logoTexture, _logoSampler;
    private StyledThemeImage? _logoImage;
    private StyledThemeImage? _logoFailedImage;
    private IntPtr _logoUploadTransfer;
    private GlyphVertex[] _styledImageScratch = new GlyphVertex[6 * 4];
    private int    _styledImageVertexCount;

    private struct StyledVertexUniforms { public float InvW, InvH, Z0, Z1; }

    /// <summary>Selects the scene (null: classic) and theme the following <see cref="RenderFrame"/> calls draw.</summary>
    internal void SetStyled(SemanticSnapshot? scene, StyledTheme theme)
    {
        _styledScene = scene;
        _styledTheme = theme ?? StyledTheme.Light;
        // TV20-R2b (R2A-N08): a theme without a logo releases the previous theme's logo texture, sampler and staging
        // buffer. Only on that transition: with no logo resident this is one comparison per frame and nothing more.
        if (_styledTheme.Logo == null && LogoResident)
        {
            ReleaseLogo();
            LogoTexturesReleased++;
        }
    }

    /// <summary>Renderer-local hover cell for the next frames (-1: none). Presentation only.</summary>
    internal void SetStyledHover(int x, int y)
    {
        _styledHoverX = x;
        _styledHoverY = y;
    }

    /// <summary>Set when the styled pipeline could not be created or a styled frame failed; frames then render classic.</summary>
    internal string? StyledUnavailableReason => _styledUnavailableReason;

    /// <summary>Set when the UI text path is unavailable; styled frames then keep text roles as cell glyphs.</summary>
    internal string? StyledTextUnavailableReason => _styledTextUnavailableReason;

    /// <summary>True once the lazily created styled pipeline exists. Tests.</summary>
    internal bool StyledPipelineCreated => _styledPipeline != IntPtr.Zero;

    /// <summary>True once the UI text path (pipeline + atlas) exists. Tests.</summary>
    internal bool StyledTextActive => _styledTextPipeline != IntPtr.Zero && _styledTextAtlas != null;

    /// <summary>
    /// Evicts every UI text run (the UI fonts changed). The atlas generation advances, so the next preparation
    /// re-projects and re-rasterises with the new fonts.
    /// </summary>
    internal void ResetStyledText()
    {
        _styledTextAtlas?.Reset();
        StyledTextResetsForFonts++;
    }

    /// <summary>Atlas resets caused by font changes (tests: colour-only switches must not reset).</summary>
    internal int StyledTextResetsForFonts { get; private set; }

    /// <summary>Logo textures created so far (tests: unchanged logo → no new texture).</summary>
    internal int LogoTexturesCreated { get; private set; }

    /// <summary>Logo textures released because the theme drawn no longer has a logo. Tests.</summary>
    internal int LogoTexturesReleased { get; private set; }

    /// <summary>True while a logo texture, its sampler or its staging buffer is held. Tests and diagnostics.</summary>
    internal bool LogoResident => _logoTexture != IntPtr.Zero || _logoSampler != IntPtr.Zero || _logoUploadTransfer != IntPtr.Zero;

    /// <summary>Logo quads drawn by the last styled frame (vertices / 6).</summary>
    internal int LastStyledLogoQuads { get; private set; }

    /// <summary>The text atlas while the text path is active. Tests and diagnostics.</summary>
    internal StyledTextAtlas? StyledTextAtlasForTesting => _styledTextAtlas;

    /// <summary>Makes the lazy styled pipeline creation fail, to qualify the classic fallback.</summary>
    internal static bool SimulateStyledFailureForTesting { get; set; }

    /// <summary>Makes the next logo texture creation fail, to qualify the failed-logo path. Tests.</summary>
    internal static bool SimulateLogoFailureForTesting { get; set; }

    /// <summary>Makes the lazy UI text path creation fail, to qualify the GlyphOnly text fallback.</summary>
    internal static bool SimulateStyledTextFailureForTesting { get; set; }

    /// <summary>True when the last frame was drawn styled. Tests and diagnostics.</summary>
    internal bool LastFrameStyled { get; private set; }

    /// <summary>Underlay / overlay instances and text quads of the last styled frame. Tests and diagnostics.</summary>
    internal int LastStyledUnderlayCount { get; private set; }
    internal int LastStyledOverlayCount { get; private set; }
    internal int LastStyledTextQuads { get; private set; }

    /// <summary>Scene projections built so far (a frame whose scene data is shared with the last one reuses it).</summary>
    internal long StyledProjections { get; private set; }

    /// <summary>Clusters the last styled frame drew classic because their cells disagreed.</summary>
    internal int LastStyledForcedClusters { get; private set; }

    /// <summary>CPU time of the last styled preparation (projection when rebuilt, mask, text quads, upload staging).</summary>
    internal TimeSpan LastStyledBuild { get; private set; }

    /// <summary>The per-frame mask of the last styled frame (cols * rows). Tests.</summary>
    internal ReadOnlySpan<byte> LastStyledMaskForTesting => _styledCpu.FrameMask;

    /// <summary>
    /// Device-free part of a styled frame: refreshes the cached projection, ownership map and scene mask when the scene
    /// data, grid, metrics, theme, hover or text atlas changed, then writes the frame mask (scene mask + cluster and caret
    /// rules on the pinned cells) and the styled caret. Returns false when the scene does not match the grid (the frame is
    /// then classic). The text layout and hover come from <paramref name="state"/> (<see cref="StyledCpuState.Text"/>,
    /// <see cref="StyledCpuState.HoverX"/>).
    /// </summary>
    internal static bool PrepareStyledCpu(
        SemanticSnapshot scene, StyledTheme theme, ScreenBuffer buf, uint cols, uint rows, int cellWidth, int cellHeight,
        float density, int cursorX, int cursorY, ushort cursorType, StyledCpuState state)
    {
        if (scene.Columns != cols || scene.Rows != rows) return false;
        int cells = (int)(cols * rows);
        IStyledTextLayout? text = state.Text;
        int textGeneration = text?.Generation ?? -1;
        bool reuse = state.Scene != null && scene.SharesSceneWith(state.Scene) && ReferenceEquals(theme, state.Theme)
            && state.CellWidth == cellWidth && state.CellHeight == cellHeight && state.Density.Equals(density)
            && state.SceneMask.Length == cells && ReferenceEquals(text, state.ProjectedText)
            && textGeneration == state.TextGeneration
            && state.HoverX == state.ProjectedHoverX && state.HoverY == state.ProjectedHoverY
            // The ring fill follows the hidden lower cells and the cell colour table.
            && ReferenceEquals(scene.CoverUnderArray, state.ProjectedCover)
            && ReferenceEquals(state.CellPalette, state.ProjectedPalette);
        if (!reuse)
        {
            if (state.SceneMask.Length != cells) state.SceneMask = new byte[cells];
            if (state.FrameMask.Length != cells) state.FrameMask = new byte[cells];
            if (state.Owners.Length != cells) state.Owners = new int[cells];
            // Ownership (model mask written to FrameMask as scratch; it is rewritten below).
            CellTreatmentMask.BuildModel(scene, state.FrameMask, state.Owners);
            StyledProjectionInput input = state.Input;
            input.Text = text;
            input.HoverX = state.HoverX;
            input.HoverY = state.HoverY;
            input.Owners = state.Owners;
            input.CellPalette = state.CellPalette;
            StyledSceneProjection.Project(scene, cellWidth, cellHeight, density, theme, input, state.Batch);
            if (state.Batch.TextAtlasFull && text != null)
            {
                // A run did not fit: evict every run and project once more (the first frame after a reset re-rasterises).
                text.Reset();
                StyledSceneProjection.Project(scene, cellWidth, cellHeight, density, theme, input, state.Batch);
                state.TextResets++;
            }
            state.DroppedTextRuns += state.Batch.DroppedTextRuns;
            CellTreatmentMask.BuildStyled(scene, state.SceneMask, textAvailable: text != null);
            state.Scene = scene; state.Theme = theme;
            state.CellWidth = cellWidth; state.CellHeight = cellHeight; state.Density = density;
            state.ProjectedText = text; state.TextGeneration = text?.Generation ?? -1;
            state.ProjectedHoverX = state.HoverX; state.ProjectedHoverY = state.HoverY;
            state.ProjectedCover = scene.CoverUnderArray; state.ProjectedPalette = state.CellPalette;
            state.Projections++;
        }
        state.Scene = scene;
        state.SceneMask.CopyTo(state.FrameMask, 0);

        // Styled caret: the cursor is visible inside a focused input field the scene draws (a caret bar), or on a cell the
        // scene owns completely (Replace: a cluster's mark — its focus ring is the focus indicator, no classic cell).
        bool caretVisible = cursorType != 0 && cursorX >= 0 && cursorY >= 0 && cursorX < cols && cursorY < rows;
        bool caretBar = false, sceneOwnsCaret = false;
        if (caretVisible)
        {
            foreach (CellRect r in state.Input.CaretRegions)
                // In a region with its own colours the classic caret stays.
                if (r.Contains(cursorX, cursorY)) { caretBar = state.SceneMask[cursorY * (int)cols + cursorX] != CellTreatmentMask.Keep; break; }
            sceneOwnsCaret = caretBar || state.SceneMask[cursorY * (int)cols + cursorX] == CellTreatmentMask.Replace;
        }
        // A custom view's "text on the gray window surface" cells are drawn on the styled panel (before the
        // caret and cluster rules, which may make some of them classic again).
        state.PanelSurfaceCells = CellTreatmentMask.ApplyPanelSurface(state.FrameMask, scene, buf, cols, rows);
        state.ForcedClusters = CellTreatmentMask.ApplyFrameRules(state.FrameMask, buf, cols, rows, cursorX, cursorY, cursorType, sceneOwnsCaret);
        state.FrameCells = UnshadowKeepCells(scene, buf, cols, rows, state);
        StyledContentInk.ApplySyntax(scene, theme, buf, state.Input);
        state.Batch.SetFrameOverlay(caretBar && state.FrameMask[cursorY * (int)cols + cursorX] != CellTreatmentMask.Keep
            ? Caret(theme, cursorX, cursorY, cursorType, cellWidth, cellHeight, density) : null);
        state.StyledCaret = caretBar;
        return true;
    }

    /// <summary>
    /// The theme draws its own window and menu shadows (<see cref="StyledShadowStyle"/>: soft, hard or none),
    /// over lower views of every treatment. A <c>Keep</c> cell under a caster's classic shadow still carries core's
    /// <c>0x08</c> (TVWrite.applyShadow), which drew a black band over editor text (and, in soft themes, a second dimming
    /// under the styled shadow). Such a cell is drawn with the attribute its lower window's own buffer holds
    /// (<see cref="SemanticSnapshot.ShadowUnder"/>) when it is <c>Keep</c> in this frame and the pinned cell still has the
    /// shadow attribute. Returns a pipeline-owned copy of the cells with those attributes, or null when no cell changes;
    /// the pinned cells are never written (a later classic frame of the same cells stays classic).
    /// </summary>
    internal static ScreenBuffer? UnshadowKeepCells(SemanticSnapshot scene, ScreenBuffer buf, uint cols, uint rows,
        StyledCpuState state)
    {
        state.UnshadowedCells = 0;
        ReadOnlySpan<SemanticShadowCell> under = scene.ShadowUnder;
        if (under.IsEmpty) return null;
        ScreenBuffer? copy = null;
        foreach (SemanticShadowCell c in under)
        {
            if ((uint)c.X >= cols || (uint)c.Y >= rows || c.Attr == ClassicShadowAttr) continue;
            int i = c.Y * (int)cols + c.X;
            if (state.FrameMask[i] != CellTreatmentMask.Keep) continue;
            TScreenChar cell = buf.GetChar((uint)c.X, (uint)c.Y);
            if ((byte)cell.Attr != ClassicShadowAttr) continue;
            if (copy == null)
            {
                if (state.UnshadowBuffer is not { } b || b.Width != buf.Width || b.Height != buf.Height)
                    state.UnshadowBuffer = new ScreenBuffer(buf.Width, buf.Height);
                copy = state.UnshadowBuffer;
                buf.Data.CopyTo(copy.Data);
            }
            cell.Attr = c.Attr;
            // And the lower cell's explicit RGB channels (TVWrite's shadow cleared them in the pinned cell).
            cell.SetPackedRgb(c.ForegroundRgb, c.BackgroundRgb);
            copy.Data[(int)(c.Y * buf.Width + c.X)] = cell;
            state.UnshadowedCells++;
        }
        return copy;
    }

    /// <summary>The attribute TVWrite.applyShadow writes into a shadowed cell (dark grey on black).</summary>
    internal const byte ClassicShadowAttr = 0x08;

    // An insert caret is a thin bar at the cell's left edge; an overwrite caret a translucent accent block over the cell.
    private static StyledShapeInstance Caret(StyledTheme theme, int x, int y, ushort cursorType, int cw, int ch, float density)
    {
        float d = Math.Max(1f, density);
        var cell = new StyledSceneProjection.PxRect(x * cw, y * ch, (x + 1) * cw, (y + 1) * ch);
        if (cursorType >= 100)
            return StyledSceneProjection.Rounded(cell with { Y0 = cell.Y0 + 3f * d, Y1 = cell.Y1 - 3f * d }, cell, 2f * d, 0f,
                (theme.Accent & 0xFFFFFF00) | 0x60, 0);
        float w = Math.Max(1f, MathF.Round(1.5f * d));
        var bar = new StyledSceneProjection.PxRect(cell.X0, cell.Y0 + ch * 0.18f, cell.X0 + w, cell.Y1 - ch * 0.18f);
        return StyledSceneProjection.Rect(bar, cell with { X1 = cell.X0 + w }, theme.Caret);
    }

    /// <summary>
    /// Cache of <see cref="PrepareStyledCpu"/>: the projection, ownership map and scene mask of the last
    /// scene (reused while the scene data, grid, cell size, density, theme, hover and text atlas generation are the same)
    /// and the per-frame mask. One per pipeline (and per test); never shared across threads.
    /// </summary>
    internal sealed class StyledCpuState
    {
        public StyledInstanceBatch Batch { get; } = new();
        public StyledProjectionInput Input { get; } = new();
        public SemanticSnapshot? Scene;
        public StyledTheme? Theme;
        public int CellWidth, CellHeight;
        public float Density;
        public byte[] SceneMask = Array.Empty<byte>();
        public byte[] FrameMask = Array.Empty<byte>();
        public int[] Owners = Array.Empty<int>();
        public long Projections;
        public int ForcedClusters;
        /// <summary>Cells the panel-surface rule made GlyphOnly in the last styled frame.</summary>
        public int PanelSurfaceCells;
        public bool StyledCaret;

        /// <summary>The cells this frame draws when <see cref="UnshadowKeepCells"/> changed some (else null).</summary>
        public ScreenBuffer? FrameCells;
        public ScreenBuffer? UnshadowBuffer;
        public int UnshadowedCells;

        /// <summary>Inputs for the next preparation: the UI text path (null: none) and the hover cell.</summary>
        public IStyledTextLayout? Text;
        public int HoverX = -1, HoverY = -1;
        /// <summary>The cell pass's colour table this frame (null: no ring fill, e.g. device-free tests).</summary>
        public StyledCellPalette? CellPalette;

        internal IStyledTextLayout? ProjectedText;
        internal int TextGeneration = -1;
        internal int ProjectedHoverX = -1, ProjectedHoverY = -1;
        internal SemanticShadowCell[]? ProjectedCover;
        internal StyledCellPalette? ProjectedPalette;
        public int TextResets;
        public long DroppedTextRuns;

        /// <summary>Per-cell theme glyph colours of the current projection (0: the cell's own colour).</summary>
        public ReadOnlySpan<uint> GlyphColors => Input.GlyphColors;
    }

    private readonly StyledCpuState _styledCpu = new();

    /// <summary>The CPU state of the styled frames (tests and diagnostics).</summary>
    internal StyledCpuState StyledCpuForTesting => _styledCpu;

    // Outside any pass: CPU preparation, lazy pipelines, instance and text upload staging. False = classic frame.
    private bool PrepareStyled(ScreenBuffer buf, uint cols, uint rows, int cursorX, int cursorY, ushort cursorType,
        float density, in GpuGridLayout layout)
    {
        LastFrameStyled = false;
        LastStyledUnderlayCount = 0;
        LastStyledOverlayCount = 0;
        LastStyledTextQuads = 0;
        LastStyledForcedClusters = 0;
        LastStyledLogoQuads = 0;
        _styledTextVertexCount = 0;
        _styledImageVertexCount = 0;
        SemanticSnapshot? scene = _styledScene;
        if (scene == null || _styledUnavailableReason != null || !layout.IsRenderable) return false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if (_styledPipeline == IntPtr.Zero) CreateStyledPipeline();
            if (!_styledTextTried) TryCreateStyledText();
            _styledCpu.Text = _styledTextAtlas;
            _styledCpu.HoverX = _styledHoverX;
            _styledCpu.HoverY = _styledHoverY;
            if (!PrepareStyledCpu(scene, _styledTheme, buf, cols, rows, _cellWidth, _cellHeight, density,
                    cursorX, cursorY, cursorType, _styledCpu))
                return false;
            StyledProjections = _styledCpu.Projections;
            LastStyledForcedClusters = _styledCpu.ForcedClusters;
            StyledInstanceBatch batch = _styledCpu.Batch;
            if (batch.Count > 0)
            {
                EnsureStyledCapacity(batch.Count);
                var dst = (StyledShapeInstance*)SDL3.SDL.MapGPUTransferBuffer(_device, _styledTransferBuf, true);
                if (dst == null) throw new InvalidOperationException($"MapGPUTransferBuffer (styled): {SDL3.SDL.GetError()}");
                batch.Instances.CopyTo(new Span<StyledShapeInstance>(dst, batch.Count));
                SDL3.SDL.UnmapGPUTransferBuffer(_device, _styledTransferBuf);
            }
            if (batch.TextCount > 0 && StyledTextActive)
                _styledTextVertexCount = BuildStyledTextVertices(batch.Text, layout.GridWidth, layout.GridHeight, ref _styledTextScratch);
            if (batch.ImageCount > 0 && StyledTextActive && _styledTheme.Logo is { } logo && EnsureLogoTexture(logo.Image))
                _styledImageVertexCount = BuildStyledTextVertices(batch.Image, layout.GridWidth, layout.GridHeight, ref _styledImageScratch);
            int vertices = _styledTextVertexCount + _styledImageVertexCount;
            if (vertices > 0)
            {
                // Text vertices first, logo vertices after them in the same buffer (two draws, two textures).
                EnsureStyledTextCapacity(vertices);
                var dst = (GlyphVertex*)SDL3.SDL.MapGPUTransferBuffer(_device, _styledTextTransferBuf, true);
                if (dst == null) throw new InvalidOperationException($"MapGPUTransferBuffer (styled text): {SDL3.SDL.GetError()}");
                new ReadOnlySpan<GlyphVertex>(_styledTextScratch, 0, _styledTextVertexCount)
                    .CopyTo(new Span<GlyphVertex>(dst, _styledTextVertexCount));
                new ReadOnlySpan<GlyphVertex>(_styledImageScratch, 0, _styledImageVertexCount)
                    .CopyTo(new Span<GlyphVertex>(dst + _styledTextVertexCount, _styledImageVertexCount));
                SDL3.SDL.UnmapGPUTransferBuffer(_device, _styledTextTransferBuf);
            }
            LastStyledLogoQuads = _styledImageVertexCount / 6;
            LastStyledUnderlayCount = batch.UnderlayCount;
            LastStyledOverlayCount = batch.OverlayCount;
            LastStyledTextQuads = _styledTextVertexCount / 6;
            LastFrameStyled = true;
            return true;
        }
        catch (Exception ex) when (!GpuDeviceLoss.In(ex))
        {
            _styledUnavailableReason = ex.Message;
            Console.Error.WriteLine($"[SDLGpu] Styled rendering unavailable ({ex.Message}); rendering classic cells.");
            ReleaseStyledResources();
            return false;
        }
        finally
        {
            LastStyledBuild = System.Diagnostics.Stopwatch.GetElapsedTime(t0);
        }
    }

    /// <summary>The mask of the frame <see cref="PrepareStyled"/> accepted.</summary>
    private ReadOnlySpan<byte> StyledFrameMask => _styledCpu.FrameMask;

    /// <summary>The theme glyph colours of the frame <see cref="PrepareStyled"/> accepted.</summary>
    private ReadOnlySpan<uint> StyledGlyphColors => _styledCpu.GlyphColors;

    /// <summary>
    /// Text quads → glyph-pipeline vertices in NDC, each quad clipped to its clip rectangle (UVs follow the cut). Returns
    /// the vertex count; <paramref name="scratch"/> grows geometrically. Device-free (tests).
    /// </summary>
    internal static int BuildStyledTextVertices(ReadOnlySpan<StyledTextQuad> quads, int gridWidth, int gridHeight, ref GlyphVertex[] scratch)
    {
        float invW = 2f / Math.Max(1, gridWidth), invH = 2f / Math.Max(1, gridHeight);
        int count = 0;
        foreach (ref readonly StyledTextQuad q in quads)
        {
            float x0 = Math.Max(q.X0, q.ClipX0), x1 = Math.Min(q.X1, q.ClipX1);
            float y0 = Math.Max(q.Y0, q.ClipY0), y1 = Math.Min(q.Y1, q.ClipY1);
            if (x1 <= x0 || y1 <= y0) continue;
            float du = (q.U1 - q.U0) / (q.X1 - q.X0), dv = (q.V1 - q.V0) / (q.Y1 - q.Y0);
            float u0 = q.U0 + (x0 - q.X0) * du, u1 = q.U0 + (x1 - q.X0) * du;
            float v0 = q.V0 + (y0 - q.Y0) * dv, v1 = q.V0 + (y1 - q.Y0) * dv;
            if (count + 6 > scratch.Length) Array.Resize(ref scratch, scratch.Length * 2);
            byte r = (byte)(q.Color >> 24), g = (byte)(q.Color >> 16), b = (byte)(q.Color >> 8), a = (byte)q.Color;
            float nx0 = x0 * invW - 1f, nx1 = x1 * invW - 1f, ny0 = 1f - y0 * invH, ny1 = 1f - y1 * invH;
            scratch[count++] = new GlyphVertex { X = nx0, Y = ny0, U = u0, V = v0, R = r, G = g, B = b, A = a };
            scratch[count++] = new GlyphVertex { X = nx1, Y = ny0, U = u1, V = v0, R = r, G = g, B = b, A = a };
            scratch[count++] = new GlyphVertex { X = nx0, Y = ny1, U = u0, V = v1, R = r, G = g, B = b, A = a };
            scratch[count++] = new GlyphVertex { X = nx1, Y = ny0, U = u1, V = v0, R = r, G = g, B = b, A = a };
            scratch[count++] = new GlyphVertex { X = nx1, Y = ny1, U = u1, V = v1, R = r, G = g, B = b, A = a };
            scratch[count++] = new GlyphVertex { X = nx0, Y = ny1, U = u0, V = v1, R = r, G = g, B = b, A = a };
        }
        return count;
    }

    private void CreateStyledPipeline()
    {
        if (SimulateStyledFailureForTesting)
            throw new InvalidOperationException("styled pipeline disabled for testing");
        IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero;
        try
        {
            vs = LoadPostShaderFromSpirv("TSharpVision.Drivers.SDL.Gpu.Shaders.StyledShapeVert.spv",
                SDL3.ShaderCross.ShaderStage.Vertex, numSamplers: 0, numUniformBuffers: 1);
            ps = LoadPostShaderFromSpirv("TSharpVision.Drivers.SDL.Gpu.Shaders.StyledShapeFrag.spv",
                SDL3.ShaderCross.ShaderStage.Fragment, numSamplers: 0, numUniformBuffers: 0);
            _styledPipeline = CreateStyledInstancePipeline(vs, ps);
        }
        finally
        {
            if (vs != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, vs);
            if (ps != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, ps);
        }
    }

    // The UI text path. Needs the renderer's text rasteriser; any failure keeps styled frames with GlyphOnly text.
    private void TryCreateStyledText()
    {
        _styledTextTried = true;
        IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero;
        try
        {
            if (SimulateStyledTextFailureForTesting) throw new InvalidOperationException("styled text disabled for testing");
            if (_glyphSource is not IStyledTextRasterizer rasterizer || rasterizer.TextLineHeight <= 0)
                throw new InvalidOperationException("no UI text rasteriser");
            vs = LoadShaderFromSpirv("TSharpVision.Drivers.SDL.Gpu.Shaders.GlyphVert.spv", SDL3.ShaderCross.ShaderStage.Vertex);
            ps = LoadShaderFromSpirv("TSharpVision.Drivers.SDL.Gpu.Shaders.ClusterFrag.spv", SDL3.ShaderCross.ShaderStage.Fragment, numSamplers: 1);
            _styledTextPipeline = CreateGlyphPipeline(vs, ps, _colorTargetFormat);
            _styledTextAtlas = new StyledTextAtlas(_device, rasterizer);
        }
        catch (Exception ex) when (!GpuDeviceLoss.In(ex))
        {
            _styledTextUnavailableReason = ex.Message;
            Console.Error.WriteLine($"[SDLGpu] Styled UI text unavailable ({ex.Message}); styled frames keep cell text.");
            ReleaseStyledTextResources();
        }
        finally
        {
            if (vs != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, vs);
            if (ps != IntPtr.Zero) SDL3.SDL.ReleaseGPUShader(_device, ps);
        }
    }

    // StyledShapeInstance layout, instance rate, source-over blending.
    private IntPtr CreateStyledInstancePipeline(IntPtr vs, IntPtr ps)
    {
        var bufDesc = new SDL3.SDL.GPUVertexBufferDescription
        {
            Slot             = 0,
            Pitch            = StyledShapeInstance.Size,
            InputRate        = SDL3.SDL.GPUVertexInputRate.Instance,
            InstanceStepRate = 0,
        };
        var attribs = stackalloc SDL3.SDL.GPUVertexAttribute[5];
        attribs[0] = new() { Location = 0, BufferSlot = 0, Format = SDL3.SDL.GPUVertexElementFormat.Float4,     Offset = 0  };
        attribs[1] = new() { Location = 1, BufferSlot = 0, Format = SDL3.SDL.GPUVertexElementFormat.Float4,     Offset = 16 };
        attribs[2] = new() { Location = 2, BufferSlot = 0, Format = SDL3.SDL.GPUVertexElementFormat.Float4,     Offset = 32 };
        attribs[3] = new() { Location = 3, BufferSlot = 0, Format = SDL3.SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 48 };
        attribs[4] = new() { Location = 4, BufferSlot = 0, Format = SDL3.SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 52 };
        var colorTarget = new SDL3.SDL.GPUColorTargetDescription
        {
            Format     = _colorTargetFormat,
            BlendState = SourceOverBlendState(),
        };
        var info = new SDL3.SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader   = vs,
            FragmentShader = ps,
            PrimitiveType  = SDL3.SDL.GPUPrimitiveType.TriangleList,
            VertexInputState = new SDL3.SDL.GPUVertexInputState
            {
                VertexBufferDescriptions = (IntPtr)(&bufDesc), NumVertexBuffers    = 1,
                VertexAttributes         = (IntPtr)attribs,    NumVertexAttributes = 5,
            },
            TargetInfo = new SDL3.SDL.GPUGraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = (IntPtr)(&colorTarget),
                NumColorTargets         = 1,
            },
        };
        IntPtr p = SDL3.SDL.CreateGPUGraphicsPipeline(_device, in info);
        if (p == IntPtr.Zero)
            throw new InvalidOperationException($"CreateGPUGraphicsPipeline (styled shapes) failed: {SDL3.SDL.GetError()}");
        return p;
    }

    private void EnsureStyledCapacity(int instances)
    {
        if (instances <= _styledCapacity) return;
        // Released buffers stay alive until in-flight command buffers finish (SDL defers).
        ReleaseStyledBuffers();
        int capacity = Math.Max(instances, Math.Max(256, 2 * _styledCapacity));
        uint bytes = (uint)(capacity * StyledShapeInstance.Size);
        _styledInstanceBuf = SDL3.SDL.CreateGPUBuffer(_device, new SDL3.SDL.GPUBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUBufferUsageFlags.Vertex,
            Size  = bytes,
        });
        _styledTransferBuf = SDL3.SDL.CreateGPUTransferBuffer(_device, new SDL3.SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUTransferBufferUsage.Upload,
            Size  = bytes,
        });
        if (_styledInstanceBuf == IntPtr.Zero || _styledTransferBuf == IntPtr.Zero)
            throw new InvalidOperationException($"Styled instance buffers: {SDL3.SDL.GetError()}");
        _styledCapacity = capacity;
    }

    private void EnsureStyledTextCapacity(int vertices)
    {
        if (vertices <= _styledTextCapacity) return;
        ReleaseStyledTextBuffers();
        int capacity = Math.Max(vertices, Math.Max(6 * 256, 2 * _styledTextCapacity));
        uint bytes = (uint)(capacity * sizeof(GlyphVertex));
        _styledTextVertexBuf = SDL3.SDL.CreateGPUBuffer(_device, new SDL3.SDL.GPUBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUBufferUsageFlags.Vertex,
            Size  = bytes,
        });
        _styledTextTransferBuf = SDL3.SDL.CreateGPUTransferBuffer(_device, new SDL3.SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUTransferBufferUsage.Upload,
            Size  = bytes,
        });
        if (_styledTextVertexBuf == IntPtr.Zero || _styledTextTransferBuf == IntPtr.Zero)
            throw new InvalidOperationException($"Styled text buffers: {SDL3.SDL.GetError()}");
        _styledTextCapacity = capacity;
    }

    // Copy pass.
    private void UploadStyled(IntPtr copyPass)
    {
        int count = _styledCpu.Batch.Count;
        if (count > 0)
            SDL3.SDL.UploadToGPUBuffer(copyPass,
                new SDL3.SDL.GPUTransferBufferLocation { TransferBuffer = _styledTransferBuf, Offset = 0 },
                new SDL3.SDL.GPUBufferRegion { Buffer = _styledInstanceBuf, Offset = 0, Size = (uint)(count * StyledShapeInstance.Size) },
                true);
        if (_styledTextAtlas != null) _styledTextAtlas.UploadIfDirty(copyPass);
        UploadLogoIfPending(copyPass);
        int vertices = _styledTextVertexCount + _styledImageVertexCount;
        if (vertices > 0)
            SDL3.SDL.UploadToGPUBuffer(copyPass,
                new SDL3.SDL.GPUTransferBufferLocation { TransferBuffer = _styledTextTransferBuf, Offset = 0 },
                new SDL3.SDL.GPUBufferRegion
                {
                    Buffer = _styledTextVertexBuf, Offset = 0, Size = (uint)(vertices * sizeof(GlyphVertex)),
                },
                true);
    }

    // ── logo texture ───────────────────────────────────────────────────────

    /// <summary>
    /// Makes <paramref name="image"/> the logo texture (outside any pass). The same or an equal image keeps the current
    /// texture; a new image creates a new texture and stages its pixels (uploaded in the next copy pass) and releases
    /// the previous texture (deferred by SDL until in-flight command buffers are done). A failure is logged once per
    /// image and only drops the logo, never the styled frame. False = no logo this frame.
    /// </summary>
    private bool EnsureLogoTexture(StyledThemeImage image)
    {
        if (_logoTexture != IntPtr.Zero && _logoImage != null && _logoImage.Equals(image)) return true;
        if (_logoFailedImage != null && _logoFailedImage.Equals(image)) return false;
        ReleaseLogo();
        try
        {
            if (SimulateLogoFailureForTesting) throw new InvalidOperationException("simulated logo texture failure");
            var texInfo = new SDL3.SDL.GPUTextureCreateInfo
            {
                Type = SDL3.SDL.GPUTextureType.TextureType2D,
                Format = SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm,
                Usage = SDL3.SDL.GPUTextureUsageFlags.Sampler,
                Width = (uint)image.Width,
                Height = (uint)image.Height,
                LayerCountOrDepth = 1,
                NumLevels = 1,
                SampleCount = SDL3.SDL.GPUSampleCount.SampleCount1,
            };
            _logoTexture = SDL3.SDL.CreateGPUTexture(_device, in texInfo);
            var samplerInfo = new SDL3.SDL.GPUSamplerCreateInfo
            {
                MinFilter = SDL3.SDL.GPUFilter.Linear,
                MagFilter = SDL3.SDL.GPUFilter.Linear,
                MipmapMode = SDL3.SDL.GPUSamplerMipmapMode.Nearest,
                AddressModeU = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
                AddressModeV = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
                AddressModeW = SDL3.SDL.GPUSamplerAddressMode.ClampToEdge,
            };
            _logoSampler = SDL3.SDL.CreateGPUSampler(_device, in samplerInfo);
            _logoUploadTransfer = SDL3.SDL.CreateGPUTransferBuffer(_device, new SDL3.SDL.GPUTransferBufferCreateInfo
            {
                Usage = SDL3.SDL.GPUTransferBufferUsage.Upload,
                Size = (uint)image.Rgba.Length,
            });
            if (_logoTexture == IntPtr.Zero || _logoSampler == IntPtr.Zero || _logoUploadTransfer == IntPtr.Zero)
                throw new InvalidOperationException($"logo texture: {SDL3.SDL.GetError()}");
            IntPtr mapped = SDL3.SDL.MapGPUTransferBuffer(_device, _logoUploadTransfer, false);
            if (mapped == IntPtr.Zero) throw new InvalidOperationException($"logo upload: {SDL3.SDL.GetError()}");
            image.Rgba.AsSpan().CopyTo(new Span<byte>((void*)mapped, image.Rgba.Length));
            SDL3.SDL.UnmapGPUTransferBuffer(_device, _logoUploadTransfer);
            _logoImage = image;
            LogoTexturesCreated++;
            return true;
        }
        catch (Exception ex) when (!GpuDeviceLoss.In(ex))
        {
            Console.Error.WriteLine($"[SDLGpu] Theme logo unavailable ({ex.Message}); the theme is drawn without it.");
            ReleaseLogo();
            _logoFailedImage = image;
            return false;
        }
    }

    // Copy pass: the staged logo pixels into the (new, never sampled yet) logo texture; the staging buffer is released.
    private void UploadLogoIfPending(IntPtr copyPass)
    {
        if (_logoUploadTransfer == IntPtr.Zero || _logoImage == null || _logoTexture == IntPtr.Zero) return;
        var src = new SDL3.SDL.GPUTextureTransferInfo
        {
            TransferBuffer = _logoUploadTransfer, Offset = 0, PixelsPerRow = (uint)_logoImage.Width, RowsPerLayer = (uint)_logoImage.Height,
        };
        var dst = new SDL3.SDL.GPUTextureRegion
        {
            Texture = _logoTexture, MipLevel = 0, Layer = 0, X = 0, Y = 0, Z = 0,
            W = (uint)_logoImage.Width, H = (uint)_logoImage.Height, D = 1,
        };
        SDL3.SDL.UploadToGPUTexture(copyPass, in src, in dst, false);
        SDL3.SDL.ReleaseGPUTransferBuffer(_device, _logoUploadTransfer);   // deferred by SDL until the copy is done
        _logoUploadTransfer = IntPtr.Zero;
    }

    private void ReleaseLogo()
    {
        if (_logoUploadTransfer != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTransferBuffer(_device, _logoUploadTransfer); _logoUploadTransfer = IntPtr.Zero; }
        if (_logoSampler != IntPtr.Zero) { SDL3.SDL.ReleaseGPUSampler(_device, _logoSampler); _logoSampler = IntPtr.Zero; }
        if (_logoTexture != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTexture(_device, _logoTexture); _logoTexture = IntPtr.Zero; }
        _logoImage = null;
    }

    // Render pass: one instanced draw of [first, first + count).
    private void DrawStyled(IntPtr cmdBuf, IntPtr renderPass, in GpuGridLayout layout, int first, int count)
    {
        if (count == 0) return;
        var uniforms = new StyledVertexUniforms { InvW = 2f / layout.GridWidth, InvH = 2f / layout.GridHeight };
        SDL3.SDL.BindGPUGraphicsPipeline(renderPass, _styledPipeline);
        SDL3.SDL.PushGPUVertexUniformData(cmdBuf, 0u, (IntPtr)(&uniforms), (uint)sizeof(StyledVertexUniforms));
        var binding = new SDL3.SDL.GPUBufferBinding { Buffer = _styledInstanceBuf, Offset = (uint)(first * StyledShapeInstance.Size) };
        SDL3.SDL.BindGPUVertexBuffers(renderPass, 0u, (IntPtr)(&binding), 1u);
        SDL3.SDL.DrawGPUPrimitives(renderPass, 6u, (uint)count, 0u, 0u);
    }

    // Render pass: the UI text quads over the text atlas.
    private void DrawStyledText(IntPtr renderPass)
    {
        if (_styledImageVertexCount > 0 && _logoTexture != IntPtr.Zero && _styledTextPipeline != IntPtr.Zero)
        {
            // The logo (desktop cells only) before the UI text.
            var imageBinding = new SDL3.SDL.GPUBufferBinding { Buffer = _styledTextVertexBuf, Offset = (uint)(_styledTextVertexCount * sizeof(GlyphVertex)) };
            var logoBinding = new SDL3.SDL.GPUTextureSamplerBinding { Texture = _logoTexture, Sampler = _logoSampler };
            SDL3.SDL.BindGPUGraphicsPipeline(renderPass, _styledTextPipeline);
            SDL3.SDL.BindGPUVertexBuffers(renderPass, 0u, (IntPtr)(&imageBinding), 1u);
            SDL3.SDL.BindGPUFragmentSamplers(renderPass, 0u, (IntPtr)(&logoBinding), 1u);
            SDL3.SDL.DrawGPUPrimitives(renderPass, (uint)_styledImageVertexCount, 1u, 0u, 0u);
        }
        if (_styledTextVertexCount == 0 || _styledTextAtlas == null) return;
        var binding = new SDL3.SDL.GPUBufferBinding { Buffer = _styledTextVertexBuf, Offset = 0 };
        var atlasBinding = new SDL3.SDL.GPUTextureSamplerBinding { Texture = _styledTextAtlas.Texture, Sampler = _styledTextAtlas.Sampler };
        SDL3.SDL.BindGPUGraphicsPipeline(renderPass, _styledTextPipeline);
        SDL3.SDL.BindGPUVertexBuffers(renderPass, 0u, (IntPtr)(&binding), 1u);
        SDL3.SDL.BindGPUFragmentSamplers(renderPass, 0u, (IntPtr)(&atlasBinding), 1u);
        SDL3.SDL.DrawGPUPrimitives(renderPass, (uint)_styledTextVertexCount, 1u, 0u, 0u);
    }

    private void ReleaseStyledBuffers()
    {
        if (_styledTransferBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTransferBuffer(_device, _styledTransferBuf); _styledTransferBuf = IntPtr.Zero; }
        if (_styledInstanceBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUBuffer(_device, _styledInstanceBuf);         _styledInstanceBuf = IntPtr.Zero; }
        _styledCapacity = 0;
    }

    private void ReleaseStyledTextBuffers()
    {
        if (_styledTextTransferBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUTransferBuffer(_device, _styledTextTransferBuf); _styledTextTransferBuf = IntPtr.Zero; }
        if (_styledTextVertexBuf != IntPtr.Zero) { SDL3.SDL.ReleaseGPUBuffer(_device, _styledTextVertexBuf); _styledTextVertexBuf = IntPtr.Zero; }
        _styledTextCapacity = 0;
    }

    private void ReleaseStyledTextResources()
    {
        ReleaseStyledTextBuffers();
        _styledTextAtlas?.Dispose();
        _styledTextAtlas = null;
        if (_styledTextPipeline != IntPtr.Zero) { SDL3.SDL.ReleaseGPUGraphicsPipeline(_device, _styledTextPipeline); _styledTextPipeline = IntPtr.Zero; }
        _styledCpu.Text = null;
    }

    private void ReleaseStyledResources()
    {
        ReleaseLogo();
        ReleaseStyledBuffers();
        ReleaseStyledTextResources();
        if (_styledPipeline != IntPtr.Zero) { SDL3.SDL.ReleaseGPUGraphicsPipeline(_device, _styledPipeline); _styledPipeline = IntPtr.Zero; }
    }
}
