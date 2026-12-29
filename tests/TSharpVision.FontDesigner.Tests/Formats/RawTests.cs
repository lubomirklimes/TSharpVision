using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

public sealed class RawTests
{
    public static TheoryData<int, bool, bool, bool> Layouts()
    {
        var data = new TheoryData<int, bool, bool, bool>();
        foreach (int width in new[] { 5, 6, 8, 12 })
            foreach ((bool scanline, bool word) in new[] { (false, false), (true, false), (true, true) })
                foreach (bool lsb in new[] { false, true })
                    data.Add(width, scanline, word, lsb);
        return data;
    }

    private static InterchangeRequest Plain(int width, int height, int count, int baseline, RawLayout layout) =>
        new(FontFormat.Raw) { Width = width, Height = height, Count = count, Baseline = baseline, Raw = layout };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void RawToTvfToRawIsByteIdentical(int width, bool scanline, bool word, bool lsb)
    {
        var layout = new RawLayout(scanline, lsb, word);
        TvfFont source = Synthetic.Font(width, 7, 13, baseline: 5);
        byte[] raw = RawCodec.Export(source, GlyphOrderSpec.Ids, layout, false).Data;

        InterchangeResult import = RawCodec.Import(raw, "font.bin", Plain(width, 7, 13, 5, layout));
        Assert.Equal(source.Glyphs.Values, import.Font.Glyphs.Values);
        Assert.Equal(raw, RawCodec.Export(import.Font, GlyphOrderSpec.Ids, layout, false).Data);
        Assert.Contains(import.Report.Items, i => i is { Category: ConversionCategory.Normalized, Code: "legacy-map-raw" });
        Assert.Contains(import.Report.Items, i => i is { Category: ConversionCategory.Unresolved, Code: "unicode" });
        Assert.True(import.Font.LegacyMaps.ContainsKey(BitmapImport.RawMap));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void TvfToRawWithSidecarToTvfIsExact(int width, bool scanline, bool word, bool lsb)
    {
        var layout = new RawLayout(scanline, lsb, word);
        TvfFont font = InterchangeFonts.Sparse(width, 10);
        ExportResult export = RawCodec.Export(font, GlyphOrderSpec.Ids, layout, true);
        Assert.True(export.Report.Lossless, string.Join("; ", export.Report.Text()));
        InterchangeResult import = RawCodec.Import(export.Data, "font.bin",
            new InterchangeRequest(FontFormat.Raw) { Metadata = export.Metadata, MetadataName = "font.json" });
        InterchangeFonts.AssertSame(font, import.Font);
        Assert.True(import.Report.Lossless);
    }

    [Fact]
    public void ArbitraryRowsSurviveByteForByte()
    {
        foreach (int width in new[] { 5, 8, 12 })
        {
            byte[] rows = Synthetic.Rows(width, 9, 21);
            InterchangeResult import = RawCodec.Import(rows, "rows.bin", Plain(width, 9, 0, 7, new RawLayout()));
            Assert.Equal(21, import.Font.Glyphs.Count);
            Assert.Equal(rows, RawCodec.Export(import.Font, GlyphOrderSpec.Ids, new RawLayout(), false).Data);

            byte[] reversed = [.. rows.Select(Reverse)];
            InterchangeResult lsb = RawCodec.Import(reversed, "rows.bin", Plain(width, 9, 0, 7, new RawLayout(LeastSignificantFirst: true)));
            Assert.Equal(import.Font.Glyphs.Values, lsb.Font.Glyphs.Values);
            Assert.Equal(reversed, RawCodec.Export(lsb.Font, GlyphOrderSpec.Ids, new RawLayout(LeastSignificantFirst: true), false).Data);
        }

        static byte Reverse(byte b)
        {
            int r = 0;
            for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) r |= 0x80 >> i;
            return (byte)r;
        }
    }

    [Fact]
    public void ScanlineLayoutPutsGlyphsSideBySide()
    {
        TvfFont font = Synthetic.Font(5, 2, 3, baseline: 2);
        font = FontEdits.SetGlyph(font, 0, Synthetic.Art("#...#", "....."));
        font = FontEdits.SetGlyph(font, 1, Synthetic.Art(".....", "#####"));
        font = FontEdits.SetGlyph(font, 2, Synthetic.Art("....#", "#...."));
        // 15 bits a scanline: row 0 = 10001 00000 00001, row 1 = 00000 11111 10000
        Assert.Equal(new byte[] { 0b1000_1000, 0b0000_0010, 0b0000_0111, 0b1110_0000 },
            RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Scanline: true), false).Data);
        Assert.Equal(new byte[] { 0b1000_1000, 0b0000_0010, 0b0000_0111, 0b1110_0000 },
            RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Scanline: true, WordPadded: true), false).Data);
        TvfFont four = FontEdits.Add(font, Synthetic.Art("#....", "....#")).Font;
        // 20 bits: 3 bytes padded to a byte, 4 bytes padded to a word.
        Assert.Equal(6, RawCodec.Export(four, GlyphOrderSpec.Ids, new RawLayout(Scanline: true), false).Data.Length);
        Assert.Equal(8, RawCodec.Export(four, GlyphOrderSpec.Ids, new RawLayout(Scanline: true, WordPadded: true), false).Data.Length);
        Assert.Equal(new byte[] { 0b0001_0001, 0b0100_0000, 0b1110_0000, 0b0000_0111 },
            RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Scanline: true, LeastSignificantFirst: true), false).Data);
    }

    [Fact]
    public void DefaultExportIsWhatTheRowsProfileReads()
    {
        TvfFont font = Synthetic.Font(6, 8, 10, baseline: 7);
        ExportResult export = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(), false);
        Assert.Contains(export.Report.Items, i => i.Code == "import-hint" && i.Message.Contains("--shape 6x8x10 --baseline 7", StringComparison.Ordinal));
        TvfFont back = BitmapImport.Import(ImportProfile.Find("rows")!, export.Data, new ImportShape(6, 8, 10, 7), "x.bin");
        Assert.Equal(font.Glyphs.Values, back.Glyphs.Values);
    }

    [Fact]
    public void LegacyMapOrderNeedsBlankFillersForEmptyCodes()
    {
        TvfFont font = InterchangeFonts.Sparse(8, 4);
        var order = new GlyphOrderSpec(GlyphOrderKind.LegacyMap, "inv");
        var ex = Assert.Throws<ConversionRefusedException>(() => RawCodec.Export(font, order, new RawLayout(), false));
        Assert.Contains("--missing blank", ex.Message);

        ExportResult export = RawCodec.Export(font, order with { BlankMissing = true }, new RawLayout(), false);
        Assert.Equal(128 * 4, export.Data.Length);
        Assert.Equal(font.Glyphs[0].Rows.ToArray(), export.Data[..4]);
        Assert.Equal(font.Glyphs[5].Rows.ToArray(), export.Data[4..8]);
        Assert.All(export.Data[8..(127 * 4)], b => Assert.Equal(0, b));
        Assert.Equal(font.Glyphs[70000].Rows.ToArray(), export.Data[(127 * 4)..]);
        Assert.Contains(export.Report.Items, i => i is { Category: ConversionCategory.Transformed, Code: "blank-fillers" });
        Assert.Contains(export.Report.Items, i => i is { Category: ConversionCategory.Lost, Code: "omitted-glyphs" });
        Assert.Throws<ConversionRefusedException>(() => RawCodec.Export(font, new GlyphOrderSpec(GlyphOrderKind.LegacyMap, "none"), new RawLayout(), false));
    }

    [Fact]
    public void UnicodeOrderWithRepertoire()
    {
        TvfFont font = InterchangeFonts.Sparse(8, 4);
        var order = new GlyphOrderSpec(GlyphOrderKind.Unicode, Scalars: [0x42, 0x43, 0x391, 0x41]);
        Assert.Contains("U+0043", Assert.Throws<ConversionRefusedException>(() => RawCodec.Export(font, order, new RawLayout(), false)).Message);
        ExportResult export = RawCodec.Export(font, order with { BlankMissing = true }, new RawLayout(), false);
        byte[] expected = [.. font.Glyphs[5].Rows, .. new byte[4], .. font.Glyphs[0].Rows, .. font.Glyphs[0].Rows];
        Assert.Equal(expected, export.Data);
        Assert.Contains(export.Report.Items, i => i.Code == "duplicated-glyphs");

        ExportResult all = RawCodec.Export(font, new GlyphOrderSpec(GlyphOrderKind.Unicode), new RawLayout(), false);
        Assert.Equal(font.Unicode.Count * 4, all.Data.Length);
    }

    [Fact]
    public void OmittedGlyphsAreLostAndRefusedUnderStrictAndWithASidecar()
    {
        TvfFont font = InterchangeFonts.Sparse(8, 4);
        var order = new GlyphOrderSpec(GlyphOrderKind.Unicode, Scalars: [0x41]);
        ExportResult export = RawCodec.Export(font, order, new RawLayout(), false);
        Assert.Contains(export.Report.Items, i => i is { Category: ConversionCategory.Lost, Code: "omitted-glyphs" });
        Assert.Throws<ConversionRefusedException>(() => FontInterchange.Export(font, new ExportRequest(FontFormat.Raw, Strict: true) { Order = order }));
        var ex = Assert.Throws<ConversionRefusedException>(() => RawCodec.Export(font, order, new RawLayout(), true));
        Assert.Contains("in no slot", ex.Message);
        Assert.True(FontInterchange.Export(font, new ExportRequest(FontFormat.Raw, Strict: true, Metadata: true)).Report.Lossless);
    }

    [Fact]
    public void RefusesInvalidRequests()
    {
        TvfFont font = Synthetic.Font(8, 8, 4);
        Assert.Contains("offset", Assert.Throws<ConversionRefusedException>(() => RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Offset: 4), false)).Message);
        Assert.Throws<ConversionRefusedException>(() => RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(WordPadded: true), false));

        byte[] raw = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(), false).Data;
        Assert.Contains("--baseline", Assert.Throws<ConversionRefusedException>(() =>
            RawCodec.Import(raw, "a.bin", new InterchangeRequest(FontFormat.Raw) { Width = 8, Height = 8 })).Message);
        Assert.Contains("width and height", Assert.Throws<ConversionRefusedException>(() =>
            RawCodec.Import(raw, "a.bin", new InterchangeRequest(FontFormat.Raw) { Baseline = 7 })).Message);
        Assert.StartsWith("RAW:", Assert.Throws<ConversionRefusedException>(() => RawCodec.Import(raw, "a.bin", Plain(8, 8, 5, 7, new RawLayout()))).Message);
        Assert.StartsWith("RAW:", Assert.Throws<ConversionRefusedException>(() => RawCodec.Import(raw, "a.bin", Plain(5, 8, 4, 7, new RawLayout()))).Message);
    }

    [Fact]
    public void SidecarMustBelongToTheData()
    {
        TvfFont font = InterchangeFonts.Sparse(8, 4);
        ExportResult export = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Scanline: true), true);
        byte[] changed = (byte[])export.Data.Clone();
        changed[0] ^= 1;
        var request = new InterchangeRequest(FontFormat.Raw) { Metadata = export.Metadata, MetadataName = "font.json" };
        Assert.Contains("do not belong together", Assert.Throws<ConversionRefusedException>(() => RawCodec.Import(changed, "a.bin", request)).Message);

        ExportResult atlas = AtlasCodec.Export(font, GlyphOrderSpec.Ids, new AtlasLayout(4, 8, 4), true);
        Assert.Contains("an atlas", Assert.Throws<ConversionRefusedException>(() =>
            RawCodec.Import(export.Data, "a.bin", request with { Metadata = atlas.Metadata })).Message);
    }

    [Fact]
    public void TailBytesAreReportedAndOffsetHonored()
    {
        TvfFont font = Synthetic.Font(8, 8, 3);
        byte[] raw = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(), false).Data;
        byte[] padded = [1, 2, 3, .. raw, 9, 9];
        InterchangeResult import = RawCodec.Import(padded, "p.bin", Plain(8, 8, 3, 7, new RawLayout(Offset: 3)));
        Assert.Equal(font.Glyphs.Values, import.Font.Glyphs.Values);
        Assert.Contains(import.Report.Items, i => i is { Category: ConversionCategory.Lost, Code: "unread-bytes" } && i.Message.StartsWith("2 bytes", StringComparison.Ordinal));
    }

    [Fact]
    public void ExportIsDeterministic()
    {
        TvfFont font = InterchangeFonts.Sparse(12, 10);
        ExportResult a = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Scanline: true, WordPadded: true), true);
        ExportResult b = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(Scanline: true, WordPadded: true), true);
        Assert.Equal(a.Data, b.Data);
        Assert.Equal(a.Metadata, b.Metadata);
    }
}
