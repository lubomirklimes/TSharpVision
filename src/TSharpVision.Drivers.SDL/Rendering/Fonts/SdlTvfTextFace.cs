using System.Text;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// A pixel font as a face of <see cref="SdlUiTextRasterizer"/>: a TVF, or a TrueType face with a declared grid under
/// whole-pixel scaling (<see cref="ISdlPixelGlyphs"/>). The rasterizer keeps clusters, segments, fallback, ellipsis
/// and hotkey ranges; this only measures and draws a run of mapped characters at one fixed advance. The text atlas and
/// the projection see an ordinary raster.
/// </summary>
internal sealed class SdlTvfTextFace
{
    private readonly ISdlPixelGlyphs _font;

    /// <param name="font">The validated font.</param>
    /// <param name="cellWidth">The built-in cell's width, which an advance never exceeds.</param>
    /// <param name="cellHeight">The built-in cell's height.</param>
    /// <param name="sizeScale">The theme's size scale, for titles times the title's.</param>
    /// <param name="scaling">The theme's pixel scaling.</param>
    public SdlTvfTextFace(TvfFont font, int cellWidth, int cellHeight, float sizeScale,
        StyledPixelScaling scaling = StyledPixelScaling.Fit)
        : this(new SdlTvfPixelGlyphs(font), cellWidth, cellHeight, sizeScale, scaling)
    {
    }

    public SdlTvfTextFace(ISdlPixelGlyphs font, int cellWidth, int cellHeight, float sizeScale, StyledPixelScaling scaling)
    {
        _font = font;
        Fit = SdlPixelFitting.Text(scaling, font.Width, font.Height, font.Baseline, cellWidth, cellHeight, sizeScale);
        Scale = Fit.Scale;
    }

    /// <summary>How the native box was fitted (diagnostics).</summary>
    public SdlPixelFit Fit { get; }

    /// <summary>The source of the bitmaps.</summary>
    public ISdlPixelGlyphs Glyphs => _font;

    public SdlTvfScale Scale { get; }

    public int Advance => Scale.Width;

    /// <summary>Joiners and variation selectors are no glyphs of their own.</summary>
    public static bool IsInvisible(int scalar) =>
        scalar is 0x200C or 0x200D or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    /// <summary>
    /// Whether the font draws the whole cluster: one mapped character. A base with combining marks is not stacked in
    /// a fixed cell, so it takes the fallback.
    /// </summary>
    public bool Covers(ReadOnlySpan<char> cluster)
    {
        int characters = 0;
        foreach (Rune rune in cluster.EnumerateRunes())
        {
            if (IsInvisible(rune.Value)) continue;
            if (++characters > 1 || !_font.Maps(rune.Value)) return false;
        }
        return characters == 1;
    }

    public int Measure(ReadOnlySpan<char> text)
    {
        int characters = 0;
        foreach (Rune rune in text.EnumerateRunes())
            if (!IsInvisible(rune.Value)) characters++;
        return characters * Advance;
    }

    /// <summary>White coverage as straight-alpha RGBA, as tall as the scaled cell, or null for no width.</summary>
    public (byte[] Rgba, int Width, int Height)? Render(ReadOnlySpan<char> text)
    {
        int width = Measure(text), height = Scale.Height;
        if (width <= 0) return null;
        var rgba = new byte[width * height * 4];
        int pen = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (IsInvisible(rune.Value)) continue;
            if (_font.Glyph(rune.Value) is { } glyph) Scale.Draw(glyph, rgba, width * 4, pixelBytes: 4, pen, 0);
            pen += Advance;
        }
        return (rgba, width, height);
    }
}
