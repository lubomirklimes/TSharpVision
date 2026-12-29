using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The glyph source of a <c>.tvf</c> cell font, over the built-in source, in the slot and atlas that
/// Made for a theme's cell font. The cell and its baseline are the built-in font's.
/// <para>
/// Only the font's Unicode map selects a glyph, and a mapped glyph is drawn as it is, blank ones included: no
/// classification as for TrueType faces is needed, because a TVF says what each glyph means. Legacy maps are never
/// consulted. Cell graphics (<see cref="CellGlyphRepertoire.IsGraphic"/>) follow the theme's
/// <see cref="StyledGraphicGlyphs"/>: built-in by default, which makes borders, blocks and shades join at cell edges;
/// a graphic of the font is stretched to the whole cell, so that it joins too; at whole-pixel scaling it is drawn like
/// text and its margin is filled instead (<see cref="SdlPixelFitting.DrawGraphic"/>). Grapheme clusters and characters beyond
/// the BMP take the cluster path, as with every cell font. The masks themselves are <see cref="SdlTvfCellMasks"/>,
/// which a bitmap base font shares.
/// </para>
/// Not thread-safe: one rendering thread. It holds no file and no native resource.
/// </summary>
internal sealed class SdlTvfCellGlyphs : IGpuGlyphSource
{
    private readonly IGpuGlyphSource _builtIn;
    private readonly SdlTvfCellMasks _masks;

    /// <param name="font">The validated font.</param>
    /// <param name="builtIn">What draws every character that the font does not map.</param>
    /// <param name="cellWidth">The built-in cell's width.</param>
    /// <param name="cellHeight">The built-in cell's height.</param>
    /// <param name="baseline">The built-in text baseline in the cell.</param>
    /// <param name="graphics">Where cell graphics come from.</param>
    /// <param name="pixels">The theme's pixel scaling (a TVF has its own grid and ignores the declared one).</param>
    public SdlTvfCellGlyphs(TvfFont font, IGpuGlyphSource builtIn, int cellWidth, int cellHeight, int baseline,
        StyledGraphicGlyphs graphics = StyledGraphicGlyphs.BuiltIn, SdlPixelPolicy pixels = default)
    {
        _builtIn = builtIn;
        _masks = new SdlTvfCellMasks(font, cellWidth, cellHeight, baseline, graphics, pixels);
    }

    /// <summary>The size of a glyph in device pixels.</summary>
    public SdlTvfScale Scale => _masks.Scale;

    /// <summary>How the glyph box was fitted into the cell, with the scaling asked for and used.</summary>
    public SdlPixelFit PixelFit => _masks.PixelFit;

    /// <summary>The theme's pixel scaling.</summary>
    public SdlPixelPolicy Pixels => _masks.Pixels;

    /// <summary>Where cell graphics come from.</summary>
    public StyledGraphicGlyphs Graphics => _masks.Graphics;

    /// <summary>True when this font, not the built-in one, draws <paramref name="ch"/> in a cell.</summary>
    public bool Supplies(char ch) => _masks.Supplies(ch);

    /// <summary>True when the font maps the graphic <paramref name="ch"/> (a blank glyph included).</summary>
    public bool HasGraphic(char ch) => CellGlyphRepertoire.IsGraphic(ch) && _masks.Font.Unicode.ContainsKey(ch);

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => _builtIn.CreateKey(ch, phase);

    public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
        _builtIn.PhaseForCell(column, row, cellWidth, cellHeight);

    public byte[]? GetAlpha(GpuGlyphKey key) => _masks.TryGetMask(key.Character, out byte[]? mask) ? mask : _builtIn.GetAlpha(key);
}

/// <summary>
/// The cell masks of a <c>.tvf</c> in a cell of a given size: the glyph selection and drawing rules of a bitmap cell
/// font, shared by a theme's cell font (<see cref="SdlTvfCellGlyphs"/>) and by a bitmap base font (the renderers'
/// base glyph overlay). <see cref="TryGetMask"/> answers false for a character that something else must draw.
/// <para>
/// Only the Unicode map selects a glyph; a mapped blank glyph is a mask (it takes no fallback). Graphics
/// (U+2500-259F) follow <see cref="StyledGraphicGlyphs"/>: <see cref="StyledGraphicGlyphs.BuiltIn"/> leaves them to
/// the built-in source, <see cref="StyledGraphicGlyphs.FontPreferred"/> takes the font's when it maps them,
/// <see cref="StyledGraphicGlyphs.FontOnly"/> never leaves them (the font's, else its replacement glyph U+FFFD, else
/// blank).
/// </para>
/// Not thread-safe: one rendering thread. It holds no file and no native resource.
/// </summary>
internal sealed class SdlTvfCellMasks
{
    private const int MostMasks = 4096;

    private readonly int _cellWidth, _cellHeight;
    private readonly int _left, _top;
    private readonly TvfFont _font;
    private readonly SdlTvfScale _graphicScale;
    private readonly Dictionary<char, byte[]> _masks = new();

    public SdlTvfCellMasks(TvfFont font, int cellWidth, int cellHeight, int baseline,
        StyledGraphicGlyphs graphics = StyledGraphicGlyphs.BuiltIn, SdlPixelPolicy pixels = default)
    {
        _font = font;
        _cellWidth = cellWidth;
        _cellHeight = cellHeight;
        Graphics = graphics;
        Pixels = pixels;
        PixelFit = SdlPixelFitting.Cell(pixels.Scaling, font.Width, font.Height, font.Baseline, cellWidth, cellHeight, baseline);
        Scale = PixelFit.Scale;
        _left = PixelFit.Left;
        _top = PixelFit.Top;
        // Fit: the whole glyph box over the whole cell, so that a line that touches the box's edge touches the cell's.
        // Whole factors: drawn as text is, the margin filled (SdlPixelFitting.DrawGraphic).
        _graphicScale = new SdlTvfScale(cellWidth, cellHeight, Scale.Baseline);
    }

    /// <summary>The font.</summary>
    public TvfFont Font => _font;

    /// <summary>The size of a glyph in device pixels.</summary>
    public SdlTvfScale Scale { get; }

    /// <summary>How the glyph box was fitted into the cell, with the scaling asked for and used.</summary>
    public SdlPixelFit PixelFit { get; }

    /// <summary>The pixel scaling.</summary>
    public SdlPixelPolicy Pixels { get; }

    /// <summary>Where cell graphics come from.</summary>
    public StyledGraphicGlyphs Graphics { get; }

    /// <summary>Masks built so far (tests and diagnostics).</summary>
    public int MaskCount => _masks.Count;

    /// <summary>True when this font, not the built-in source, draws <paramref name="ch"/> in a cell.</summary>
    public bool Supplies(char ch) => CellGlyphRepertoire.IsGraphic(ch)
        ? Graphics switch
        {
            StyledGraphicGlyphs.BuiltIn => false,
            StyledGraphicGlyphs.FontPreferred => _font.Unicode.ContainsKey(ch),
            // Font only: a graphic the font lacks is its replacement glyph, or blank; never the built-in one.
            _ => true,
        }
        : _font.Unicode.ContainsKey(ch);

    /// <summary>The cell mask of <paramref name="ch"/>, or false when the built-in source draws it.</summary>
    public bool TryGetMask(char ch, out byte[]? mask)
    {
        if (_masks.TryGetValue(ch, out mask)) return true;
        mask = null;
        if (!Supplies(ch)) return false;
        bool graphic = CellGlyphRepertoire.IsGraphic(ch);
        TvfGlyph? glyph = _font.GetGlyph(ch);
        if (glyph == null && graphic && Graphics == StyledGraphicGlyphs.FontOnly)
            glyph = _font.GetGlyph(CellGlyphRepertoire.Replacement); // drawn in the text box: it is no graphic
        else if (glyph == null) return false;
        if (_masks.Count >= MostMasks) _masks.Clear();
        mask = new byte[_cellWidth * _cellHeight];
        if (glyph == null) { }                                  // font only, nothing to show: blank
        else if (graphic && _font.Unicode.ContainsKey(ch) && PixelFit.IsPixel)
            SdlPixelFitting.DrawGraphic(PixelFit, glyph, mask, _cellWidth, _cellHeight, CellGlyphRepertoire.IsShade(ch));
        else if (graphic && _font.Unicode.ContainsKey(ch)) _graphicScale.Draw(glyph, mask, _cellWidth, pixelBytes: 1, 0, 0);
        else Scale.Draw(glyph, mask, _cellWidth, pixelBytes: 1, _left, _top);
        _masks[ch] = mask; // a blank glyph is a mask too, so it takes no fallback
        return true;
    }
}
