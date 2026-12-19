using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Rendering.PixelAnalysis;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// The base glyphs of one cell size: the outline face opened for that cell (with its symbol fallback), the
/// cell rasteriser, the generated CP437 graphics, the bitmap base font's masks, the cluster rasteriser and the glyph
/// alpha cache. The screen has one (the renderer's fields are this set's), and a preview surface whose grid differs from
/// the screen's has one of its own (<see cref="SDLGpuRenderer.BuildFontSet"/>). Window thread only, like every SDL_ttf
/// call; built once per density or grid change, never per frame.
/// </summary>
internal sealed class SdlGpuFontSet : IGpuGlyphSource, IGpuClusterSource, IDisposable
{
    internal const int MaxGlyphCacheSize = 4096;

    // Glyph alpha cache: GpuGlyphKey → alpha-only byte[cellW×cellH] (or null). Colour is excluded from the key — it is
    // applied by the shader — so one cached shape serves all 16 VGA colours.
    private readonly Dictionary<GpuGlyphKey, byte[]?> _glyphCache = new();

    internal SdlGpuFontSet(float density, SdlBitmapGrid? themeGrid, SdlCellMetrics metrics, int? gridBaseline)
    {
        Density = density;
        ThemeGrid = themeGrid;
        Metrics = metrics;
        GridBaseline = gridBaseline;
    }

    /// <summary>The density the set was built for.</summary>
    public float Density { get; }

    /// <summary>The theme grid the cell belongs to, or null for the base font's cell.</summary>
    public SdlBitmapGrid? ThemeGrid { get; }

    public SdlCellMetrics Metrics { get; }

    public int CellWidth => Metrics.PixelWidth;

    public int CellHeight => Metrics.PixelHeight;

    public int UnderlineHeight => Metrics.UnderlineHeight;

    /// <summary>The bitmap grid's baseline row in the drawable cell, or null for a TrueType cell.</summary>
    public int? GridBaseline { get; }

    /// <summary>The text baseline row of the cell: the bitmap grid's when the cell is one, else the outline face's.</summary>
    public int TextBaseline => GridBaseline ?? CellGlyphs?.TextBaseline ?? CellHeight * 3 / 4;

    /// <summary>The outline face at its fitted size, or zero when there is none (a bitmap base without outline).</summary>
    public IntPtr Font { get; internal set; }

    public IntPtr SymbolFont { get; internal set; }

    public string? SymbolFontPath { get; internal set; }

    /// <summary>The point size the outline face was opened at (0 without one).</summary>
    public float RasterPointSize { get; internal set; }

    public int Ascent { get; internal set; }

    public SdlCellGlyphRasterizer? CellGlyphs { get; internal set; }

    public CellGlyphBitmapCache Generated { get; internal set; } = null!;

    public SdlTvfCellMasks? BaseCells { get; internal set; }

    public SdlClusterRasterizer? Clusters { get; internal set; }

    /// <summary>Glyph masks cached so far. Tests.</summary>
    internal int CachedGlyphs => _glyphCache.Count;

    /// <summary>True once <see cref="Dispose"/> ran. Tests.</summary>
    internal bool IsDisposed { get; private set; }

    /// <summary>The key a surface compares to decide whether this set fits its content.</summary>
    public bool Matches(float density, SdlBitmapGrid? themeGrid) =>
        Density == density && Nullable.Equals(ThemeGrid, themeGrid);

    // ── IGpuGlyphSource ─────────────────────────────────────────────────
    // TerminalGpuPipeline and TerminalAtlas go through this interface so they never need to know which characters are
    // phase-dependent — that knowledge stays here, with the generator.

    /// <summary>
    /// Builds the atlas/cache key, normalising the lattice phase away for every glyph that cannot depend on it — only
    /// the three shading characters vary with phase, so everything else keeps one atlas slot per codepoint.
    /// </summary>
    public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
        Generated.Generator.PhaseForCell(column, row);

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => KeyFor(Generated, ch, phase);

    /// <summary>Cell-sized alpha mask for <paramref name="key"/>, memoised.</summary>
    public byte[]? GetAlpha(GpuGlyphKey key) =>
        AlphaFor(_glyphCache, BaseCells, Generated, CellGlyphs, CellWidth, CellHeight, key);

    // The one key rule of base glyphs, for the screen (the renderer's fields) and for a preview's own set.
    internal static GpuGlyphKey KeyFor(CellGlyphBitmapCache generated, char ch, GlyphPhase phase)
    {
        if (!generated.Generator.RequiresPhase(ch))
            return GpuGlyphKey.PhaseIndependent(ch);

        GlyphPhase normalized = phase.Normalized();
        return new GpuGlyphKey((uint)ch, normalized.X, normalized.Y);
    }

    // The one source order of base glyphs: a bitmap base font first (its mapped glyphs and, by its policy, its
    // graphics), then the built-in graphics and the outline face, as for a TrueType base. Memoised in cache.
    internal static byte[]? AlphaFor(Dictionary<GpuGlyphKey, byte[]?> cache, SdlTvfCellMasks? baseCells,
        CellGlyphBitmapCache generated, SdlCellGlyphRasterizer? cellGlyphs, int cellWidth, int cellHeight, GpuGlyphKey key)
    {
        if (cache.TryGetValue(key, out byte[]? cached)) return cached;

        if (cache.Count >= MaxGlyphCacheSize) cache.Clear();

        char ch = key.Character;
        byte[]? alpha = baseCells != null && baseCells.TryGetMask(ch, out byte[]? bitmap)
            ? bitmap
            : GeneratedAlpha(generated, ch, key.Phase, cellWidth, cellHeight) ?? cellGlyphs?.Rasterize(ch);

        cache[key] = alpha;
        return alpha;
    }

    /// <summary>Generated CP437 B0-DF alpha, or <c>null</c> when the character is out of range.</summary>
    private static byte[]? GeneratedAlpha(CellGlyphBitmapCache generated, char ch, GlyphPhase phase, int cellWidth, int cellHeight)
    {
        if (!generated.TryGet(ch, phase, out AlphaBitmap bitmap))
            return null;

        GeneratedGlyphValidator.EnsureExpectedSize(bitmap, cellWidth, cellHeight, ch);
        return bitmap.Alpha;
    }

    /// <inheritdoc />
    public SdlClusterGlyph? GetCluster(ReadOnlySpan<char> cluster, int cells) => Clusters?.Get(cluster, cells);

    /// <summary>Forgets the cached masks (the CPU path's density changes, tests).</summary>
    public void ClearGlyphCache() => _glyphCache.Clear();

    /// <summary>Closes the fonts and rasterisers. SDL_ttf stays initialised.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _glyphCache.Clear();
        BaseCells = null;
        Clusters?.Dispose();
        Clusters = null;
        CellGlyphs?.Dispose();
        CellGlyphs = null;
        SdlNativeCalls.Record("TTF_CloseFont");
        if (Font != IntPtr.Zero)
        {
            SDL3.TTF.ClearFallbackFonts(Font);
            SDL3.TTF.CloseFont(Font);
            Font = IntPtr.Zero;
        }
        if (SymbolFont != IntPtr.Zero)
        {
            SDL3.TTF.CloseFont(SymbolFont);
            SymbolFont = IntPtr.Zero;
        }
        SymbolFontPath = null;
    }
}
