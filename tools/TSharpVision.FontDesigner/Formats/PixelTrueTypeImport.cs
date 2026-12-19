using System.Collections.Immutable;
using System.Globalization;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// The lossless way back from a pixel TrueType font (such as <see cref="TrueTypeExport"/> writes): every outline must
/// consist of on-curve points joined by horizontal and vertical lines on one grid, so the bitmap is the outline's fill
/// sampled at pixel centers. This is not a rasterization: a font with curves, diagonals, composite glyphs or
/// proportional advances is refused, and <c>--import outline</c> converts such fonts at a chosen size instead.
/// <para>
/// The grid is the one the exporter declares (<c>head.lowestRecPPEM</c> is the cell height, so the grid is the em
/// height divided by it) when every coordinate lies on it; otherwise the greatest common divisor of the advance,
/// ascender, descender and every coordinate, which is reported as inferred. Unicode comes
/// from the font's own cmap, aliases included; glyph IDs come from <c>gidN</c> glyph names when every glyph has one,
/// else from the glyph order. Glyph 0 (.notdef) is not imported.
/// </para>
/// </summary>
internal static class PixelTrueTypeImport
{
    /// <summary>The most outline points of all glyphs together: a TVF of the largest cells needs far fewer.</summary>
    public const long MaxPoints = 4L * 1024 * 1024;

    /// <exception cref="ConversionRefusedException">Not a pixel TrueType font of a TVF cell.</exception>
    public static InterchangeResult Import(ReadOnlySpan<byte> data, string sourceName)
    {
        var report = new ConversionReport("import", FontFormat.TrueType);
        TrueTypeReader font = TrueTypeReader.Open(data);
        int[] advances = font.Advances();
        if (font.GlyphCount - 1 > TvfFormat.MaxGlyphs) throw new ConversionRefusedException($"TrueType: more than {TvfFormat.MaxGlyphs} glyphs.");
        if (font.GlyphCount < 2) throw new ConversionRefusedException("TrueType: the font has no glyph besides .notdef.");

        // One advance for every glyph that is not .notdef (a .notdef of another width is tolerated).
        int[] distinct = [.. advances.Skip(1).Distinct().Order()];
        if (distinct.Length != 1 || distinct[0] <= 0)
            throw new ConversionRefusedException($"TrueType: the glyphs have {distinct.Length} different advances "
                + $"({string.Join(", ", distinct.Take(5))}); TVF holds one fixed cell. Use --import outline to rasterize a proportional font.");
        int advance = distinct[0];
        if (font.Ascender <= 0 || font.Descender < 0)
            throw new ConversionRefusedException("TrueType: the ascender must be above and the descender at or below the baseline.");

        int grid = Gcd(Gcd(advance, font.Ascender), font.Descender);
        var outlines = new List<List<TtPoint>>[font.GlyphCount];
        long points = 0;
        for (int g = 0; g < outlines.Length; g++)
        {
            outlines[g] = font.Glyph(g);
            foreach (List<TtPoint> contour in outlines[g]) points += contour.Count;
            if (points > MaxPoints)
                throw new ConversionRefusedException($"TrueType: the outlines have more than {MaxPoints} points; no pixel font of a TVF cell needs that many.");
            foreach (List<TtPoint> contour in outlines[g])
            {
                for (int i = 0; i < contour.Count; i++)
                {
                    TtPoint p = contour[i], next = contour[(i + 1) % contour.Count];
                    if (!p.OnCurve)
                        throw new ConversionRefusedException($"TrueType: glyph {g} has curves; it is not a pixel font. "
                            + "Use --import outline to rasterize it.");
                    if (p.X != next.X && p.Y != next.Y)
                        throw new ConversionRefusedException($"TrueType: glyph {g} has a diagonal line; it is not a pixel font. "
                            + "Use --import outline to rasterize it.");
                    grid = Gcd(Gcd(grid, p.X), p.Y);
                }
            }
        }
        if (grid == 0) throw new ConversionRefusedException("TrueType: no pixel grid can be found.");
        // The grid the exporter declares: the em height (ascender + descender) over the cell height in lowestRecPPEM.
        // Without it, ink that happens to lie on every second pixel would make a smaller cell.
        int em = font.Ascender + font.Descender;
        bool declared = font.LowestRecPpem > 0 && em % font.LowestRecPpem == 0 && em / font.LowestRecPpem is int unit
            && unit > 0 && grid % unit == 0;
        if (declared) grid = em / font.LowestRecPpem;
        int width = advance / grid, baseline = font.Ascender / grid, height = (font.Ascender + font.Descender) / grid;
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new ConversionRefusedException($"TrueType: the outlines lie on a grid of {grid} units, which makes a {width}x{height} cell; "
                + $"TVF holds 1-{TvfFormat.MaxSide}. The font is not a pixel font of a TVF cell.");

        // Glyph IDs: gidN names when every imported glyph has a distinct one, else the glyph order.
        string[]? names = font.GlyphNames();
        int[] ids = [.. Enumerable.Range(1, font.GlyphCount - 1).Select(g => g - 1)];
        bool named = false;
        if (names != null && font.GlyphCount > 1)
        {
            var parsed = new int[font.GlyphCount - 1];
            bool all = true;
            for (int g = 1; g < font.GlyphCount && all; g++)
                all = names[g].StartsWith("gid", StringComparison.Ordinal)
                    && int.TryParse(names[g].AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out parsed[g - 1])
                    && parsed[g - 1] <= TvfFormat.MaxGlyphId;
            if (all && parsed.Distinct().Count() == parsed.Length)
            {
                ids = parsed;
                named = true;
            }
        }
        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        for (int g = 1; g < font.GlyphCount; g++)
        {
            List<IReadOnlyList<(int X, int Y)>> contours = [.. outlines[g].Select(c => (IReadOnlyList<(int X, int Y)>)c.Select(p => (p.X, p.Y)).ToList())];
            foreach ((int x, int y) in contours.SelectMany(c => c))
                if (x < 0 || x > advance || y > font.Ascender || y < -font.Descender)
                    throw new ConversionRefusedException($"TrueType: glyph {g} has ink outside its {width}x{height} cell; nothing was cut off.");
            bool[,] fill = PixelOutline.Fill(contours, width, height, grid, font.Ascender);
            glyphs.Add(ids[g - 1], TvfGlyph.Create(width, height, (x, y) => fill[x, y]));
        }

        var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
        int skipped = 0;
        foreach ((int scalar, int glyph) in font.CharacterMap())
        {
            if (glyph == 0) continue;
            if (unicode.Count >= TvfFormat.MaxUnicodeEntries) { skipped++; continue; }
            unicode.Add(scalar, ids[glyph - 1]);
        }

        string family = Clean(font.Name(1)) is { Length: > 0 } f ? f : FontInterchange.FamilyFrom(sourceName);
        var metadata = new TvfMetadata(family, Clean(font.Name(10)) ?? "",
            $"Imported from {BitmapImport.Printable(sourceName)} as a pixel TrueType font", Clean(font.Name(0)) ?? "");
        if (metadata.Validate() is { } invalid)
        {
            // Names that TVF does not allow are dropped rather than failing the import.
            metadata = new TvfMetadata(FontInterchange.FamilyFrom(sourceName), Source: metadata.Source);
            report.Lost("names", $"The font's names are not valid TVF metadata ({invalid}) and were replaced.");
        }
        TvfFont result = FontBuilding.Create(width, height, baseline, metadata, glyphs, unicode, sourceWidth: width, sourceHeight: height);

        report.Exact("bitmaps", $"{glyphs.Count} glyphs of {width}x{height} from outlines on a grid of {grid} units, sampled at pixel centers.");
        report.Exact("metrics", $"Baseline {baseline} from the ascender; the cell from the advance and the ascender and descender.");
        if (!declared)
            report.Defaulted("grid", $"The font does not declare its pixel size (head.lowestRecPPEM), so {grid} units, the largest grid "
                + "every coordinate lies on, were taken as one pixel. If the cell looks too small, the ink happens to lie on whole multiples of a pixel.");
        report.Exact("unicode", $"{unicode.Count} Unicode entries from the cmap, aliases included.");
        if (skipped > 0) report.Lost("unicode-limit", $"{skipped} cmap entries beyond the TVF limit of {TvfFormat.MaxUnicodeEntries}.");
        if (named) report.Exact("glyph-ids", "Glyph IDs from the gidN glyph names.");
        else report.Defaulted("glyph-ids", "Glyph IDs are the glyph order from 0 (no gidN names).");
        report.Normalized("notdef", "Glyph 0 (.notdef) is not imported.");
        if (font.Name(1) != null) report.Exact("family", "Family, description and attribution from name records 1, 10 and 0.");
        return new InterchangeResult(result, report);
    }

    private static string? Clean(string? text) => text?.Trim();

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
}
