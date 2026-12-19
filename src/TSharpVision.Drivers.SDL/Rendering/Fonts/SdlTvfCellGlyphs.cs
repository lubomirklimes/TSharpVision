using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The glyph source of a <c>.tvf</c> cell font, over the built-in source, in the slot and atlas that
/// Made for a theme's cell font. The cell and its baseline are the built-in font's.
/// <para>
/// Only the font's Unicode map selects a glyph, and a mapped glyph is drawn as it is, blank ones included: no
/// classification as for TrueType faces is needed, because a TVF says what each glyph means. Legacy maps are never
/// consulted. U+2500-259F always comes from the built-in source, which makes borders, blocks and shades join at cell
/// edges. Grapheme clusters and characters beyond the BMP take the cluster path, as with every cell font.
/// </para>
/// Not thread-safe: one rendering thread. It holds no file and no native resource.
/// </summary>
internal sealed class SdlTvfCellGlyphs : IGpuGlyphSource
{
    private const char FirstGenerated = '─', LastGenerated = '▟';
    private const int MostMasks = 4096;

    private readonly IGpuGlyphSource _builtIn;
    private readonly int _cellWidth, _cellHeight;
    private readonly int _left, _top;
    private readonly TvfFont _font;
    private readonly Dictionary<char, byte[]> _masks = new();

    /// <param name="font">The validated font.</param>
    /// <param name="builtIn">What draws every character that the font does not map.</param>
    /// <param name="cellWidth">The built-in cell's width.</param>
    /// <param name="cellHeight">The built-in cell's height.</param>
    /// <param name="baseline">The built-in text baseline in the cell.</param>
    public SdlTvfCellGlyphs(TvfFont font, IGpuGlyphSource builtIn, int cellWidth, int cellHeight, int baseline)
    {
        _font = font;
        _builtIn = builtIn;
        _cellWidth = cellWidth;
        _cellHeight = cellHeight;
        Scale = SdlTvfScale.Fit(font, cellWidth, cellHeight);
        _left = (cellWidth - Scale.Width) / 2;
        _top = Math.Clamp(baseline - Scale.Baseline, 0, cellHeight - Scale.Height);
    }

    /// <summary>The size of a glyph in device pixels.</summary>
    public SdlTvfScale Scale { get; }

    /// <summary>True when this font, not the built-in one, draws <paramref name="ch"/> in a cell.</summary>
    public bool Supplies(char ch) => ch is not (>= FirstGenerated and <= LastGenerated) && _font.Unicode.ContainsKey(ch);

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => _builtIn.CreateKey(ch, phase);

    public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
        _builtIn.PhaseForCell(column, row, cellWidth, cellHeight);

    public byte[]? GetAlpha(GpuGlyphKey key)
    {
        char ch = key.Character;
        if (_masks.TryGetValue(ch, out byte[]? mask)) return mask;
        if (!Supplies(ch) || _font.GlyphForScalar(ch) is not { } glyph) return _builtIn.GetAlpha(key);
        if (_masks.Count >= MostMasks) _masks.Clear();
        mask = new byte[_cellWidth * _cellHeight];
        Scale.Draw(glyph, mask, _cellWidth, pixelBytes: 1, _left, _top);
        _masks[ch] = mask; // a blank glyph is a mask too, so it takes no fallback
        return mask;
    }
}
