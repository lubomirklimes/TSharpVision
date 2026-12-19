using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.InteropServices;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

/// <summary>
/// The pixel-preserving TrueType export: structure (checked here independently of the writer), exact outline geometry,
/// the way back, FreeType through SDL_ttf at 1x, 2x and 3x, and the runtime's own pixel-face check.
/// </summary>
public sealed class TrueTypeTests
{
    // ── fonts ────────────────────────────────────────────────────────────────

    private static TvfFont FontOf(int width, int height, int baseline, params TvfGlyph[] glyphs)
    {
        TvfFont font = FontEdits.New(width, height, baseline, glyphs.Length, "Pixel Test");
        for (int id = 0; id < glyphs.Length; id++) font = FontEdits.SetGlyph(font, id, glyphs[id]);
        return font;
    }

    private static TvfFont Mapped(TvfFont font, params (int Scalar, int Id)[] entries)
    {
        foreach ((int scalar, int id) in entries) font = FontEdits.MapScalar(font, scalar, id);
        return font;
    }

    /// <summary>The shapes outlines are hard for: one pixel, islands, holes, nested islands, diagonal contacts, full and blank cells.</summary>
    internal static TvfGlyph[] Shapes(int width, int height)
    {
        bool In(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;
        return
        [
            TvfGlyph.Create(width, height, (x, y) => x == width / 2 && y == height / 2),                     // one pixel
            TvfGlyph.Create(width, height, (x, y) => (x == 0 && y == 0) || (x == width - 1 && y == height - 1)), // islands
            TvfGlyph.Create(width, height, (x, y) => x == 0 || y == 0 || x == width - 1 || y == height - 1),     // a ring: a hole
            TvfGlyph.Create(width, height, (x, y) => (x + y) % 2 == 0),                                        // checkerboard: diagonals
            TvfGlyph.Create(width, height, (x, y) => x == y || x == width - 1 - y),                            // an X: diagonal strokes
            TvfGlyph.Create(width, height, (_, _) => true),                                                    // full cell
            TvfGlyph.Blank(width, height),                                                                     // blank
            TvfGlyph.Create(width, height, (x, y) =>                                                           // ring with an island in its hole
            {
                int d = Math.Min(Math.Min(x, y), Math.Min(width - 1 - x, height - 1 - y));
                return d % 2 == 0;
            }),
            TvfGlyph.Create(width, height, (x, y) => In(x, y) && (x * 7 + y * 3) % 5 < 2),                     // concave noise
        ];
    }

    internal static TvfFont ShapesFont(int width, int height, int baseline)
    {
        TvfFont font = FontOf(width, height, baseline, Shapes(width, height));
        int scalar = 0x41;
        foreach (int id in font.Glyphs.Keys) font = FontEdits.MapScalar(font, scalar++, id);
        // The pixel-face check measures the advance of 0 H M W i m and space.
        return FontEdits.MapScalar(FontEdits.MapScalar(font, 0x20, 6), 0x30, 0);
    }

    private static byte[] Export(TvfFont font, TrueTypeOptions? options = null) =>
        FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType) { TrueType = options ?? new() }).Data;

    // ── structure ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(6, 6, 5)]
    [InlineData(8, 8, 7)]
    [InlineData(8, 10, 8)]
    [InlineData(8, 16, 13)]
    [InlineData(5, 7, 6)]
    [InlineData(3, 12, 9)]
    [InlineData(1, 1, 1)]
    [InlineData(64, 64, 52)]
    public void The_file_is_structurally_valid(int width, int height, int baseline)
    {
        byte[] file = Export(ShapesFont(width, height, baseline));
        Structure.Check(file);
        TrueTypeReader reader = TrueTypeReader.Open(file);
        Assert.Equal(height * TrueTypeExport.DefaultUnitsPerPixel, reader.UnitsPerEm);
        Assert.Equal(baseline * 128, reader.Ascender);
        Assert.Equal((height - baseline) * 128, reader.Descender);
        Assert.All(reader.Advances(), a => Assert.Equal(width * 128, a));
        Assert.Equal(["OS/2", "cmap", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "name", "post"], reader.Tables.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Checksums_and_the_adjustment_are_right()
    {
        byte[] file = Export(ShapesFont(8, 16, 13));
        Structure.Check(file);
        // One changed byte in a table breaks its checksum.
        int glyf = Structure.Offset(file, "glyf");
        file[glyf + 12] ^= 1;
        Assert.Contains("glyf checksum", Assert.Throws<Xunit.Sdk.XunitException>(() => Structure.Check(file)).Message);
    }

    [Fact]
    public void Output_is_deterministic()
    {
        TvfFont font = ShapesFont(8, 8, 7);
        Assert.Equal(Export(font), Export(font));
        Assert.Equal(Export(font), FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType)).Data);
    }

    // ── geometry ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(6, 6, 5)]
    [InlineData(8, 8, 7)]
    [InlineData(8, 10, 8)]
    [InlineData(8, 16, 13)]
    [InlineData(7, 9, 7)]
    [InlineData(12, 24, 19)]
    public void Outlines_are_exact_axis_aligned_and_oriented(int width, int height, int baseline)
    {
        TvfFont font = ShapesFont(width, height, baseline);
        TrueTypeReader reader = TrueTypeReader.Open(Export(font));
        const int upp = 128;
        Assert.Equal(font.Glyphs.Count + 1, reader.GlyphCount);
        int index = 1;
        foreach ((int id, TvfGlyph glyph) in font.Glyphs)
        {
            List<List<TtPoint>> contours = reader.Glyph(index++);
            List<IReadOnlyList<(int X, int Y)>> plain = [.. contours.Select(c => (IReadOnlyList<(int X, int Y)>)c.Select(p => (p.X, p.Y)).ToList())];
            long ink = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    bool inside = PixelOutline.Inside(plain, (x + 0.5) * upp, (baseline - y - 0.5) * upp);
                    Assert.True(inside == glyph[x, y], $"glyph {id} pixel {x},{y}");
                    if (glyph[x, y]) ink++;
                }
            foreach (List<TtPoint> c in contours)
            {
                Assert.All(c, p => Assert.True(p.OnCurve));
                Assert.All(c, p => Assert.True(p.X % upp == 0 && p.Y % upp == 0, "on the pixel grid"));
                for (int i = 0; i < c.Count; i++)
                {
                    TtPoint a = c[i], b = c[(i + 1) % c.Count], n = c[(i + 2) % c.Count];
                    Assert.True(a.X == b.X || a.Y == b.Y, "axis-aligned");
                    Assert.True((b.X - a.X) * (n.Y - b.Y) - (b.Y - a.Y) * (n.X - b.X) != 0, "no collinear points");
                }
            }
            // Outer contours clockwise, holes counter-clockwise: the signed areas sum to minus the ink.
            long area = plain.Sum(PixelOutline.TwiceArea);
            Assert.Equal(-2 * ink * upp * upp, area);
        }
    }

    [Fact]
    public void Diagonal_contacts_stay_separate_contours()
    {
        TvfGlyph glyph = Synthetic.Art("#.", ".#");
        List<List<(int X, int Y)>> contours = PixelOutline.Contours(glyph);
        Assert.Equal(2, contours.Count);
        Assert.All(contours, c => Assert.Equal(4, c.Count));
        Assert.All(contours, c => Assert.True(PixelOutline.TwiceArea(c.Select(p => (p.X, -p.Y)).ToList()) < 0));

        List<List<(int X, int Y)>> anti = PixelOutline.Contours(Synthetic.Art(".#", "#."));
        Assert.Equal(2, anti.Count);
    }

    [Fact]
    public void A_ring_is_an_outer_contour_and_a_hole()
    {
        List<List<(int X, int Y)>> contours = PixelOutline.Contours(Synthetic.Art("###", "#.#", "###"));
        Assert.Equal(2, contours.Count);
        long[] areas = [.. contours.Select(c => PixelOutline.TwiceArea(c.Select(p => (p.X, -p.Y)).ToList())).Order()];
        Assert.Equal(-18, areas[0]); // outer 3x3, clockwise in y-up
        Assert.Equal(2, areas[1]);   // hole 1x1, counter-clockwise
    }

    // ── mapping, naming, limits ──────────────────────────────────────────────

    [Fact]
    public void Aliases_and_supplementary_scalars_reach_the_right_glyph()
    {
        TvfFont font = Mapped(FontOf(8, 8, 7, Shapes(8, 8)), (0x41, 0), (0x391, 0), (0x42, 1), (0x1F600, 2), (0x10FFFD, 3), (0x20, 6));
        TrueTypeReader reader = TrueTypeReader.Open(Export(font));
        SortedDictionary<int, int> cmap = reader.CharacterMap();
        Assert.Equal(font.Unicode.Count, cmap.Count);
        Assert.Equal(cmap[0x41], cmap[0x391]);
        Assert.Equal(3, cmap[0x1F600]); // .notdef, glyph 0, glyph 1, glyph 2
        string[] names = reader.GlyphNames()!;
        Assert.Equal(".notdef", names[0]);
        Assert.Equal("gid0", names[1]);
        // Both a format 4 (BMP) and a format 12 subtable.
        byte[] table = reader.TableBytes("cmap");
        Assert.Equal(4, BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(2)));
    }

    [Fact]
    public void Notdef_is_a_box_or_blank_and_unmapped_glyphs_are_kept_or_dropped()
    {
        TvfFont font = Mapped(FontOf(8, 8, 7, Shapes(8, 8)), (0x41, 0), (0x20, 6));
        TrueTypeReader boxed = TrueTypeReader.Open(Export(font));
        Assert.NotEmpty(boxed.Glyph(0));
        Assert.Equal(font.Glyphs.Count + 1, boxed.GlyphCount);
        TrueTypeReader blank = TrueTypeReader.Open(Export(font, new TrueTypeOptions(BlankNotdef: true, DropUnmapped: true)));
        Assert.Empty(blank.Glyph(0));
        Assert.Equal(3, blank.GlyphCount);

        ExportResult kept = FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType));
        Assert.Contains(kept.Report.Items, i => i.Code == "unmapped-glyphs" && i.Category == ConversionCategory.Exact);
        ExportResult dropped = FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType) { TrueType = new(DropUnmapped: true) });
        Assert.Contains(dropped.Report.Items, i => i.Code == "unmapped-glyphs" && i.Category == ConversionCategory.Lost);
        Assert.Throws<ConversionRefusedException>(() =>
            FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType, Strict: true) { TrueType = new(DropUnmapped: true) }));
    }

    [Fact]
    public void Names_are_configurable_and_validated()
    {
        TvfFont font = FontEdits.SetMetadata(ShapesFont(8, 8, 7), new TvfMetadata("Pixel Test", "A test font.", "made here", "Public domain test"));
        TrueTypeReader reader = TrueTypeReader.Open(Export(font, new TrueTypeOptions(Family: "My Pixels", Style: "Bold", Version: "Version 2.500")));
        Assert.Equal("My Pixels", reader.Name(1));
        Assert.Equal("Bold", reader.Name(2));
        Assert.Equal("My Pixels Bold", reader.Name(4));
        Assert.Equal("Version 2.500", reader.Name(5));
        Assert.Equal("MyPixels-Bold", reader.Name(6));
        Assert.Equal("Public domain test", reader.Name(0));
        Assert.Equal("A test font.", reader.Name(10));
        Assert.Equal(0x00028000u, BinaryPrimitives.ReadUInt32BigEndian(reader.TableBytes("head").AsSpan(4)));

        Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(PostScriptName: "Has Space")));
        Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(Version: "2.0")));
        Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(Family: "  ")));
        Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(Family: new string('x', 300))));

        ExportResult result = FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType));
        Assert.Contains(result.Report.Items, i => i.Code == "source" && i.Category == ConversionCategory.Unsupported);
    }

    [Fact]
    public void Units_per_pixel_are_checked()
    {
        TvfFont font = ShapesFont(8, 8, 7);
        Assert.Equal(8 * 64, TrueTypeReader.Open(Export(font, new TrueTypeOptions(UnitsPerPixel: 64))).UnitsPerEm);
        Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(UnitsPerPixel: 1)));     // 8 units per em
        Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(UnitsPerPixel: 4096)));  // too large
    }

    [Fact]
    public void More_glyphs_than_TrueType_holds_are_refused_not_truncated()
    {
        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        TvfGlyph blank = TvfGlyph.Blank(1, 1);
        for (int id = 0; id < TrueTypeExport.MaxGlyphs; id++) glyphs.Add(id, blank);
        TvfFont font = FontBuilding.Create(1, 1, 1, new TvfMetadata("Many"), glyphs);
        var refused = Assert.Throws<ConversionRefusedException>(() => Export(font, new TrueTypeOptions(UnitsPerPixel: 256)));
        Assert.Contains("65535", refused.Message);
    }

    [Fact]
    public void Legacy_maps_are_reported_unsupported_and_strict_refuses_them()
    {
        TvfFont font = FontEdits.MapCode(FontEdits.AddMap(ShapesFont(8, 8, 7), "raw"), "raw", 0, 0);
        ExportResult result = FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType));
        Assert.Contains(result.Report.Items, i => i.Code == "legacy-maps" && i.Category == ConversionCategory.Unsupported);
        Assert.False(result.Report.Lossless);
        Assert.Throws<ConversionRefusedException>(() => FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType, Strict: true)));
        Assert.True(FontInterchange.Export(ShapesFont(8, 8, 7), new ExportRequest(FontFormat.TrueType, Strict: true)).Report.Lossless);
    }

    // ── the way back ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(6, 6, 5)]
    [InlineData(8, 16, 13)]
    [InlineData(5, 7, 6)]
    public void A_pixel_TrueType_imports_back_exactly(int width, int height, int baseline)
    {
        TvfFont font = Mapped(ShapesFont(width, height, baseline), (0x391, 0), (0x1F600, 3));
        font = FontEdits.SetMetadata(font, new TvfMetadata("Round Trip", "Described.", "", "Mine"));
        // Sparse IDs survive through the glyph names.
        font = font.Edit(b => b.SetGlyph(9000, Shapes(width, height)[2]));
        font = FontEdits.MapScalar(font, 0x2603, 9000);
        byte[] file = Export(font);
        InterchangeResult back = FontInterchange.Import(file, "round.ttf", new InterchangeRequest(FontFormat.TrueType));
        TvfFont result = back.Font;
        Assert.Equal((width, height, baseline), (result.Width, result.Height, result.Baseline));
        Assert.Equal(font.Glyphs.Keys, result.Glyphs.Keys);
        Assert.All(font.Glyphs, g => Assert.Equal(g.Value, result.Glyphs[g.Key]));
        Assert.Equal(font.Unicode, result.Unicode);
        Assert.Equal("Round Trip", result.Metadata.Family);
        Assert.Equal("Described.", result.Metadata.Description);
        Assert.Equal("Mine", result.Metadata.Attribution);
    }

    [Fact]
    public void A_font_with_curves_is_no_pixel_font()
    {
        byte[] file = Export(ShapesFont(8, 8, 7));
        // Clear the on-curve bit of the first point of glyph 1 (the one pixel).
        TrueTypeReader reader = TrueTypeReader.Open(file);
        int glyf = Structure.Offset(file, "glyf");
        int loca = Structure.Offset(file, "loca");
        bool shortLoca = BinaryPrimitives.ReadInt16BigEndian(reader.TableBytes("head").AsSpan(50)) == 0;
        int start = shortLoca ? 2 * BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(loca + 2)) : (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(loca + 4));
        int contours = BinaryPrimitives.ReadInt16BigEndian(file.AsSpan(glyf + start));
        int flags = glyf + start + 10 + 2 * contours + 2;
        file[flags] &= 0xFE;
        var refused = Assert.Throws<ConversionRefusedException>(() =>
            FontInterchange.Import(file, "curvy.ttf", new InterchangeRequest(FontFormat.TrueType)));
        Assert.Contains("--import outline", refused.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(100)]
    public void Damaged_files_are_refused(int cut)
    {
        byte[] file = Export(ShapesFont(8, 8, 7));
        byte[] shorter = file[..cut];
        Assert.Throws<ConversionRefusedException>(() => FontInterchange.Import(shorter, "cut.ttf", new InterchangeRequest(FontFormat.TrueType)));
        byte[] junk = Synthetic.Noise(4000);
        Assert.Throws<ConversionRefusedException>(() => FontInterchange.Import(junk, "junk.ttf", new InterchangeRequest(FontFormat.TrueType)));
    }

    // ── FreeType through SDL_ttf, and the runtime's pixel-face check ─────────

    [Theory]
    [InlineData(6, 6, 5)]
    [InlineData(8, 8, 7)]
    [InlineData(8, 10, 8)]
    [InlineData(8, 16, 13)]
    public void SDL_ttf_draws_the_source_pixels_at_1x_2x_and_3x(int width, int height, int baseline)
    {
        TvfFont font = ShapesFont(width, height, baseline);
        byte[] file = Export(font);
        foreach (int scale in new[] { 1, 2, 3 })
        {
            foreach ((int scalar, int id) in font.Unicode)
            {
                (byte[] alpha, int w, int h, int ascent) = SdlRender.Glyph(file, height * scale, scalar);
                TvfGlyph glyph = font.Glyphs[id];
                int top = ascent - baseline * scale;
                Assert.True(top >= 0 && top + height * scale <= h || glyph.IsBlank, $"U+{scalar:X4} at {scale}x: the cell lies outside the surface");
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int cx = x / scale, cy = y - top < 0 ? -1 : (y - top) / scale;
                        bool want = cx < width && cy >= 0 && cy < height && glyph[cx, cy];
                        Assert.True(alpha[y * w + x] == (want ? 255 : 0), $"U+{scalar:X4} at {scale}x, pixel {x},{y}: alpha {alpha[y * w + x]}");
                    }
            }
        }
    }

    [Theory]
    [InlineData(6, 6, 5)]
    [InlineData(8, 8, 7)]
    [InlineData(8, 10, 8)]
    [InlineData(8, 16, 13)]
    public void The_runtime_accepts_the_export_as_a_pixel_face(int width, int height, int baseline)
    {
        TvfFont font = ShapesFont(width, height, baseline);
        // Printable ASCII must lie on the grid: map more of it.
        TvfGlyph[] shapes = Shapes(width, height);
        for (int c = 0x21; c <= 0x7E; c++)
            if (!font.Unicode.ContainsKey(c))
                font = FontEdits.MapScalar(font, c, c % shapes.Length);
        byte[] file = Export(font);
        (int faceBaseline, string? problem, Func<int, TvfGlyph?> glyph) = PixelFace.Open(file, width, height);
        Assert.Null(problem);
        Assert.Equal(baseline, faceBaseline);
        foreach ((int scalar, int id) in font.Unicode.Where(e => e.Key <= 0x7E))
            Assert.Equal(font.Glyphs[id], glyph(scalar));
        PixelFace.Close();
    }
}

/// <summary>An independent check of the sfnt structure: directory, alignment, checksums, adjustment, table sizes.</summary>
internal static class Structure
{
    public static int Offset(byte[] file, string tag)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4));
        for (int i = 0; i < count; i++)
            if (System.Text.Encoding.ASCII.GetString(file, 12 + 16 * i, 4) == tag)
                return (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(12 + 16 * i + 8));
        throw new KeyNotFoundException(tag);
    }

    public static void Check(byte[] file)
    {
        Assert.Equal(0x00010000u, BinaryPrimitives.ReadUInt32BigEndian(file));
        int count = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4));
        int log = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(8));
        Assert.Equal(1 << log, BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(6)) / 16);
        Assert.True(1 << log <= count && 2 << log > count);
        string previous = "";
        long end = 12 + 16 * count;
        uint headAdjustment = 0;
        for (int i = 0; i < count; i++)
        {
            int at = 12 + 16 * i;
            string tag = System.Text.Encoding.ASCII.GetString(file, at, 4);
            Assert.True(string.CompareOrdinal(previous, tag) < 0, "tags sorted");
            previous = tag;
            uint sum = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 4));
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 8)), length = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 12));
            Assert.True(offset % 4 == 0, $"{tag} aligned");
            Assert.True(offset >= end, $"{tag} after the previous table");
            end = offset + ((length + 3) & ~3);
            Assert.True(end <= file.Length, $"{tag} inside the file");
            byte[] data = file.AsSpan(offset, length).ToArray();
            if (tag == "head")
            {
                headAdjustment = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
                data.AsSpan(8, 4).Clear();
                Assert.Equal(0x5F0F3CF5u, BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12)));
            }
            if (Sum(data) != sum) throw new Xunit.Sdk.XunitException($"{tag} checksum is wrong");
        }
        Assert.Equal(file.Length, end);
        byte[] whole = (byte[])file.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(whole.AsSpan(Offset(file, "head") + 8), 0);
        Assert.Equal(unchecked(0xB1B0AFBA - Sum(whole)), headAdjustment);

        // maxp, hhea, hmtx and loca agree.
        int glyphs = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(Offset(file, "maxp") + 4));
        int metrics = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(Offset(file, "hhea") + 34));
        Assert.Equal(glyphs, metrics);
        Assert.Equal(4 * glyphs, Length(file, "hmtx"));
        bool shortLoca = BinaryPrimitives.ReadInt16BigEndian(file.AsSpan(Offset(file, "head") + 50)) == 0;
        Assert.Equal((glyphs + 1) * (shortLoca ? 2 : 4), Length(file, "loca"));
        Assert.Equal(96, Length(file, "OS/2")); // version 4
    }

    private static int Length(byte[] file, string tag)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4));
        for (int i = 0; i < count; i++)
            if (System.Text.Encoding.ASCII.GetString(file, 12 + 16 * i, 4) == tag)
                return (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(12 + 16 * i + 12));
        throw new KeyNotFoundException(tag);
    }

    private static uint Sum(byte[] data)
    {
        uint sum = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            uint word = 0;
            for (int k = 0; k < 4; k++) word = (word << 8) | (i + k < data.Length ? data[i + k] : 0u);
            sum = unchecked(sum + word);
        }
        return sum;
    }
}

/// <summary>FreeType through SDL_ttf, as SdlThemeCellGlyphs uses it: no hinting, blended (anti-aliased) glyphs.</summary>
internal static class SdlRender
{
    private static readonly SDL3.SDL.Color s_white = new() { R = 255, G = 255, B = 255, A = 255 };

    public static (byte[] Alpha, int Width, int Height, int Ascent) Glyph(byte[] file, float size, int scalar)
    {
        _ = SDL3.SDL.GetVersion();
        Assert.True(SDL3.TTF.Init(), SDL3.SDL.GetError());
        IntPtr memory = Marshal.AllocHGlobal(file.Length);
        IntPtr font = IntPtr.Zero;
        try
        {
            Marshal.Copy(file, 0, memory, file.Length);
            font = SDL3.TTF.OpenFontIO(SDL3.SDL.IOFromConstMem(memory, (UIntPtr)file.Length), true, size);
            Assert.True(font != IntPtr.Zero, SDL3.SDL.GetError());
            SDL3.TTF.SetFontHinting(font, SDL3.TTF.HintingFlags.None);
            int ascent = SDL3.TTF.GetFontAscent(font);
            IntPtr surface = SDL3.TTF.RenderGlyphBlended(font, (uint)scalar, s_white);
            if (surface == IntPtr.Zero) return ([], 0, 0, ascent);
            IntPtr argb = SDL3.SDL.ConvertSurface(surface, SDL3.SDL.PixelFormat.ARGB8888);
            SDL3.SDL.DestroySurface(surface);
            try
            {
                SDL3.SDL.Surface s = Marshal.PtrToStructure<SDL3.SDL.Surface>(argb);
                var raw = new byte[s.Pitch * s.Height];
                Marshal.Copy(s.Pixels, raw, 0, raw.Length);
                var alpha = new byte[s.Width * s.Height];
                for (int y = 0; y < s.Height; y++)
                    for (int x = 0; x < s.Width; x++)
                        alpha[y * s.Width + x] = raw[y * s.Pitch + x * 4 + 3];
                return (alpha, s.Width, s.Height, ascent);
            }
            finally { SDL3.SDL.DestroySurface(argb); }
        }
        finally
        {
            if (font != IntPtr.Zero) SDL3.TTF.CloseFont(font);
            Marshal.FreeHGlobal(memory);
            SDL3.TTF.Quit();
        }
    }
}

/// <summary>
/// The runtime's own TrueType pixel-face check (SdlTtfPixelFace.TryOpen, internal to the SDL driver), reached by
/// reflection so that the tool's tests use the code the runtime runs, unchanged.
/// </summary>
internal static class PixelFace
{
    private static object? s_face;
    private static bool s_ttf;

    public static (int Baseline, string? Problem, Func<int, TvfGlyph?> Glyph) Open(byte[] file, int width, int height)
    {
        Close();
        Type type = typeof(TSharpVision.Drivers.SDL.SdlClipboardService).Assembly
            .GetType("TSharpVision.Drivers.SDL.Rendering.Fonts.SdlTtfPixelFace", throwOnError: true)!;
        _ = SDL3.SDL.GetVersion();
        Assert.True(SDL3.TTF.Init(), SDL3.SDL.GetError());
        s_ttf = true;
        object?[] args = [file, width, height, null];
        object? face = type.GetMethod("TryOpen", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args);
        s_face = face;
        if (face == null) return (0, (string?)args[3] ?? "no face", _ => null);
        int baseline = (int)type.GetProperty("Baseline")!.GetValue(face)!;
        MethodInfo glyph = type.GetMethod("Glyph")!;
        // The runtime's glyph type is the same linked TVF source, compiled into the driver: compare by rows.
        return (baseline, null, scalar =>
        {
            object? drawn = glyph.Invoke(face, [scalar]);
            if (drawn == null) return null;
            Type t = drawn.GetType();
            int w = (int)t.GetProperty("Width")!.GetValue(drawn)!, h = (int)t.GetProperty("Height")!.GetValue(drawn)!;
            return TvfGlyph.Create(w, h, (x, y) => (bool)t.GetProperty("Item")!.GetValue(drawn, [x, y])!);
        });
    }

    public static void Close()
    {
        (s_face as IDisposable)?.Dispose();
        s_face = null;
        if (s_ttf) SDL3.TTF.Quit();
        s_ttf = false;
    }
}
