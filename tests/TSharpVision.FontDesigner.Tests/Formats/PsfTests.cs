using System.Buffers.Binary;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

/// <summary>TV20-R1e.5: PSF1 and PSF2 export and import, on synthetic fonts and hand-made files only.</summary>
public sealed class PsfTests
{
    // ── Fixtures ──

    private static ExportResult Export(TvfFont font, FontFormat format, bool fillCount = false, bool unicodeTable = true) =>
        FontInterchange.Export(font, new ExportRequest(format) { FillCount = fillCount, UnicodeTable = unicodeTable });

    private static InterchangeResult Import(byte[] data, int? baseline = null, bool strict = false) =>
        FontInterchange.Import(data, "fixture.psf", new InterchangeRequest(FontFormat.Psf2, strict) { Baseline = baseline });

    private static bool Has(ConversionReport report, ConversionCategory category, string code) =>
        report.Items.Any(i => i.Category == category && i.Code == code);

    private static TvfFont WithScalars(TvfFont font, params (int Scalar, int Id)[] entries)
    {
        foreach ((int scalar, int id) in entries) font = FontEdits.MapScalar(font, scalar, id);
        return font;
    }

    private static byte[] Psf2Header(uint count, uint width, uint height, uint flags = 0, uint version = 0,
        uint headerSize = 32, uint? bytesPerGlyph = null)
    {
        var header = new byte[32];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x864AB572);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), version);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), count);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), bytesPerGlyph ?? height * ((width + 7) / 8));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), height);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), width);
        return header;
    }

    private static string Refusal(Func<object> action) => Assert.Throws<ConversionRefusedException>(action).Message;

    // ── PSF1 ──

    [Fact]
    public void Psf1_with_256_glyphs_and_no_table_imports_as_the_raw_map()
    {
        TvfFont font = Synthetic.Font(8, 16, 256);
        ExportResult export = Export(font, FontFormat.Psf1);
        Assert.Equal(new byte[] { 0x36, 0x04, 0x00, 16 }, export.Data[..4]);
        Assert.Equal(4 + 256 * 16, export.Data.Length);
        Assert.True(Has(export.Report, ConversionCategory.Unsupported, "baseline"));

        InterchangeResult back = Import(export.Data);
        Assert.Equal(font.Glyphs, back.Font.Glyphs);
        Assert.Empty(back.Font.Unicode);
        TvfLegacyMap raw = back.Font.LegacyMaps["raw"];
        Assert.Equal(256, raw.Entries.Count);
        Assert.All(raw.Entries, e => Assert.Equal(e.Key, e.Value));
        Assert.Equal(14, back.Font.Baseline);
        Assert.Equal(FontFormat.Psf1, back.Report.Format);
        Assert.True(Has(back.Report, ConversionCategory.Unresolved, "unicode"));
        Assert.True(Has(back.Report, ConversionCategory.Defaulted, "baseline"));
        Assert.Equal("fixture", back.Font.Metadata.Family);
        Assert.Equal("Imported from fixture.psf as PSF1", back.Font.Metadata.Source);
    }

    [Fact]
    public void Psf1_with_512_glyphs_and_a_table_keeps_aliases()
    {
        TvfFont font = Synthetic.Font(8, 8, 512);
        font = WithScalars(font, [.. Enumerable.Range(0, 300).Select(i => (0x100 + i, i)), ('A', 0), ('B', 0), (0x2500, 511)]);
        ExportResult export = Export(font, FontFormat.Psf1);
        Assert.Equal(0x03, export.Data[2]);

        InterchangeResult back = Import(export.Data, baseline: 7);
        Assert.Equal(font.Glyphs, back.Font.Glyphs);
        Assert.Equal(font.Unicode, back.Font.Unicode);
        Assert.Empty(back.Font.LegacyMaps);
        Assert.Equal(7, back.Font.Baseline);
    }

    [Fact]
    public void Psf1_with_512_glyphs_without_a_table_maps_the_first_256()
    {
        TvfFont font = Synthetic.Font(8, 8, 512);
        ExportResult export = Export(font, FontFormat.Psf1);
        Assert.Equal(0x01, export.Data[2]);
        InterchangeResult back = Import(export.Data);
        Assert.Equal(512, back.Font.Glyphs.Count);
        Assert.Equal(256, back.Font.LegacyMaps["raw"].Entries.Count);
    }

    [Fact]
    public void Psf1_refuses_a_width_other_than_8()
    {
        string message = Refusal(() => Export(Synthetic.Font(6, 8, 256), FontFormat.Psf1));
        Assert.Contains("psf2", message);
    }

    [Fact]
    public void Psf1_refuses_a_glyph_count_other_than_256_or_512_unless_filled()
    {
        TvfFont font = WithScalars(Synthetic.Font(8, 8, 100), ('A', 1));
        Assert.Contains("--fill-count", Refusal(() => Export(font, FontFormat.Psf1)));

        ExportResult filled = Export(font, FontFormat.Psf1, fillCount: true);
        Assert.True(Has(filled.Report, ConversionCategory.Transformed, "glyph-count"));
        Assert.Equal(4 + 256 * 8, filled.Data.Length - 256 * 2 - 2);
        InterchangeResult back = Import(filled.Data, baseline: 7);
        Assert.Equal(256, back.Font.Glyphs.Count);
        Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(font.Glyphs[i], back.Font.Glyphs[i]));
        Assert.All(Enumerable.Range(100, 156), i => Assert.True(back.Font.Glyphs[i].IsBlank));
        Assert.Equal(font.Unicode, back.Font.Unicode);

        Assert.Equal(0x01, Export(Synthetic.Font(8, 8, 300), FontFormat.Psf1, fillCount: true).Data[2]);
        Assert.Contains("512", Refusal(() => Export(Synthetic.Font(8, 8, 600), FontFormat.Psf1, fillCount: true)));
    }

    [Fact]
    public void Psf1_leaves_out_supplementary_scalars_and_strict_refuses()
    {
        TvfFont font = WithScalars(Synthetic.Font(8, 8, 256), ('A', 1), (0x1F600, 1), (0xFFFF, 2));
        ExportResult export = Export(font, FontFormat.Psf1);
        ConversionItem item = Assert.Single(export.Report.Items, i => i.Code == "supplementary-scalars");
        Assert.Equal(ConversionCategory.Unsupported, item.Category);
        Assert.Contains("U+1F600", item.Message);

        InterchangeResult back = Import(export.Data, baseline: 7);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 1 }, back.Font.Unicode);

        var refused = Assert.Throws<ConversionRefusedException>(() =>
            FontInterchange.Export(font, new ExportRequest(FontFormat.Psf1, Strict: true)));
        Assert.Contains(refused.Report!.Losses, l => l.Code == "supplementary-scalars");
    }

    [Fact]
    public void Psf1_table_sequences_are_unresolved_and_not_mapped()
    {
        var file = new List<byte> { 0x36, 0x04, 0x06, 1 };
        file.AddRange(new byte[256]);
        // Glyph 0: 'A', then the sequence A + U+0301; glyph 1: nothing; the others: nothing.
        file.AddRange([0x41, 0x00, 0xFE, 0xFF, 0x41, 0x00, 0x01, 0x03, 0xFF, 0xFF]);
        for (int i = 1; i < 256; i++) file.AddRange([0xFF, 0xFF]);
        InterchangeResult result = Import([.. file], baseline: 1);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0 }, result.Font.Unicode);
        Assert.True(Has(result.Report, ConversionCategory.Unresolved, "unicode-sequences"));
    }

    [Fact]
    public void Psf1_table_with_a_surrogate_is_refused()
    {
        var file = new List<byte> { 0x36, 0x04, 0x02, 1 };
        file.AddRange(new byte[256]);
        file.AddRange([0x00, 0xD8, 0xFF, 0xFF]);
        for (int i = 1; i < 256; i++) file.AddRange([0xFF, 0xFF]);
        Assert.Contains("surrogate", Refusal(() => Import([.. file])));
    }

    // ── PSF2 ──

    [Theory]
    [InlineData(6, 8)]
    [InlineData(6, 16)]
    [InlineData(8, 8)]
    [InlineData(8, 16)]
    [InlineData(12, 8)]
    [InlineData(12, 16)]
    [InlineData(1, 1)]
    public void Psf2_round_trip_keeps_bitmaps_cell_and_unicode(int width, int height)
    {
        TvfFont font = WithScalars(Synthetic.Font(width, height, 10, baseline: height),
            ('A', 0), (0x391, 0), (0x410, 0), ('b', 3), (0x1F600, 9), (0x10FFFD, 5));
        ExportResult export = Export(font, FontFormat.Psf2);
        ReadOnlySpan<byte> h = export.Data;
        Assert.Equal(0x864AB572u, BinaryPrimitives.ReadUInt32LittleEndian(h));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(h[4..]));
        Assert.Equal(32u, BinaryPrimitives.ReadUInt32LittleEndian(h[8..]));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(h[12..]));
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32LittleEndian(h[16..]));
        Assert.Equal((uint)(height * ((width + 7) / 8)), BinaryPrimitives.ReadUInt32LittleEndian(h[20..]));
        Assert.Equal((uint)height, BinaryPrimitives.ReadUInt32LittleEndian(h[24..]));
        Assert.Equal((uint)width, BinaryPrimitives.ReadUInt32LittleEndian(h[28..]));
        Assert.True(Has(export.Report, ConversionCategory.Exact, "glyph-ids"));

        InterchangeResult back = Import(export.Data, baseline: height);
        Assert.Equal(font.Glyphs, back.Font.Glyphs);
        Assert.Equal(font.Unicode, back.Font.Unicode);
        Assert.Equal((width, height, height), (back.Font.Width, back.Font.Height, back.Font.Baseline));
        Assert.Equal((width, height), (back.Font.SourceWidth, back.Font.SourceHeight));
        Assert.Empty(back.Font.LegacyMaps);
        Assert.True(Has(back.Report, ConversionCategory.Exact, "unmapped-glyphs"));
    }

    [Fact]
    public void Psf2_table_lists_aliases_in_one_entry_in_scalar_order()
    {
        TvfFont font = WithScalars(Synthetic.Font(8, 8, 2), (0x410, 0), ('A', 0), (0x391, 0));
        byte[] data = Export(font, FontFormat.Psf2).Data;
        byte[] table = data[(32 + 2 * 8)..];
        Assert.Equal(new byte[] { 0x41, 0xCE, 0x91, 0xD0, 0x90, 0xFF, 0xFF }, table);
    }

    [Fact]
    public void Psf2_without_a_table_imports_as_the_raw_map()
    {
        TvfFont font = Synthetic.Font(12, 16, 300);
        ExportResult export = Export(font, FontFormat.Psf2);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(export.Data.AsSpan(12)));
        InterchangeResult back = Import(export.Data);
        Assert.Equal(font.Glyphs, back.Font.Glyphs);
        Assert.Equal(256, back.Font.LegacyMaps["raw"].Entries.Count);
        Assert.Equal(14, back.Font.Baseline);
    }

    [Fact]
    public void Psf2_turning_the_table_off_is_reported_lost()
    {
        TvfFont font = WithScalars(Synthetic.Font(8, 8, 2), ('A', 0));
        ExportResult export = Export(font, FontFormat.Psf2, unicodeTable: false);
        Assert.True(Has(export.Report, ConversionCategory.Lost, "unicode"));
        Assert.Equal(32 + 16, export.Data.Length);
    }

    [Fact]
    public void Psf2_sequences_are_unresolved_and_their_members_are_not_mapped()
    {
        var file = new List<byte>(Psf2Header(2, 8, 1, flags: 1));
        file.AddRange([0x18, 0x3C]);
        file.AddRange([0x41, 0xFE, 0x45, 0xCC, 0x81, 0xFE, 0x4F, 0xCC, 0x88, 0xFF]); // 'A', then E+U+0301 and O+U+0308
        file.AddRange([0xFF]);
        InterchangeResult result = Import([.. file]);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0 }, result.Font.Unicode);
        ConversionItem item = Assert.Single(result.Report.Items, i => i.Code == "unicode-sequences");
        Assert.Equal(ConversionCategory.Unresolved, item.Category);
        Assert.Contains("2 sequences", item.Message);
        Assert.Contains("U+0045 U+0301", item.Message);
        Assert.Throws<ConversionRefusedException>(() => Import([.. file], strict: true));
    }

    [Fact]
    public void Psf2_duplicate_scalars_stay_with_the_first_glyph()
    {
        var file = new List<byte>(Psf2Header(2, 8, 1, flags: 1));
        file.AddRange([0x18, 0x3C, 0x41, 0x42, 0xFF, 0x41, 0xFF]);
        InterchangeResult result = Import([.. file]);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0, ['B'] = 0 }, result.Font.Unicode);
        Assert.True(Has(result.Report, ConversionCategory.Unresolved, "duplicate-scalar"));
    }

    [Fact]
    public void Psf2_a_scalar_repeated_for_the_same_glyph_is_not_called_a_conflict()
    {
        // R1f.2 (R1e.5 L5): glyph 0 lists A twice; glyph 1 lists B and A, which is a real duplicate.
        var file = new List<byte>(Psf2Header(2, 8, 1, flags: 1));
        file.AddRange([0x18, 0x3C, 0x41, 0x41, 0xFF, 0x42, 0x41, 0xFF]);
        InterchangeResult result = Import([.. file]);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0, ['B'] = 1 }, result.Font.Unicode);
        ConversionItem repeated = Assert.Single(result.Report.Items, i => i.Code == "repeated-scalar");
        Assert.Equal(ConversionCategory.Normalized, repeated.Category);
        Assert.Contains("1 characters are listed more than once for the same glyph", repeated.Message);
        ConversionItem duplicate = Assert.Single(result.Report.Items, i => i.Code == "duplicate-scalar");
        Assert.Contains("1 characters are listed for more than one glyph", duplicate.Message);

        // Only a repetition within one glyph loses nothing: a strict import accepts it.
        var same = new List<byte>(Psf2Header(1, 8, 1, flags: 1));
        same.AddRange([0x18, 0x41, 0x41, 0xFF]);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0 }, Import([.. same], strict: true).Font.Unicode);
    }

    [Fact]
    public void Sparse_glyph_ids_are_renumbered_and_reported_lost()
    {
        TvfFont font = Synthetic.Font(8, 8, 10);
        foreach (int id in new[] { 1, 2, 3, 4, 6, 7, 8 }) font = FontEdits.Delete(font, id);
        font = WithScalars(font, ('A', 5), ('B', 9));
        ExportResult export = Export(font, FontFormat.Psf2);
        Assert.True(Has(export.Report, ConversionCategory.Lost, "glyph-ids"));

        InterchangeResult back = Import(export.Data, baseline: 7);
        Assert.Equal(new[] { 0, 1, 2 }, back.Font.Glyphs.Keys);
        Assert.Equal(font.Glyphs[0], back.Font.Glyphs[0]);
        Assert.Equal(font.Glyphs[5], back.Font.Glyphs[1]);
        Assert.Equal(font.Glyphs[9], back.Font.Glyphs[2]);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 1, ['B'] = 2 }, back.Font.Unicode);
    }

    [Fact]
    public void Exports_are_deterministic()
    {
        TvfFont font = WithScalars(Synthetic.Font(8, 16, 256), ('A', 0), (0x391, 0), ('z', 200));
        foreach (FontFormat format in new[] { FontFormat.Psf1, FontFormat.Psf2 })
            Assert.Equal(Export(font, format).Data, Export(font, format).Data);
    }

    [Fact]
    public void Font_metadata_baseline_and_maps_are_reported_unsupported()
    {
        TvfFont font = FontEdits.AddMap(Synthetic.Font(8, 8, 2), "atari");
        font = FontEdits.SetMetadata(font, new TvfMetadata("Synthetic", Description: "A test.", Attribution: "Nobody"));
        ExportResult export = Export(font, FontFormat.Psf2);
        Assert.True(Has(export.Report, ConversionCategory.Unsupported, "baseline"));
        Assert.True(Has(export.Report, ConversionCategory.Unsupported, "legacy-maps"));
        ConversionItem meta = Assert.Single(export.Report.Items, i => i.Code == "metadata");
        Assert.Contains("description", meta.Message);
        Assert.Contains("attribution", meta.Message);
        Assert.DoesNotContain("source", meta.Message);
    }

    // ── Invalid files ──

    [Fact]
    public void Invalid_headers_are_refused()
    {
        byte[] glyphs = new byte[8];
        Assert.Contains("magic", Refusal(() => Import([0x37, 0x04, 0x00, 0x08, .. new byte[2048]])));
        Assert.Contains("magic", Refusal(() => Import([])));
        Assert.Contains("version 1", Refusal(() => Import([.. Psf2Header(1, 8, 8, version: 1), .. glyphs])));
        Assert.Contains("header size 16", Refusal(() => Import([.. Psf2Header(1, 8, 8, headerSize: 16), .. glyphs])));
        Assert.Contains("header size 999", Refusal(() => Import([.. Psf2Header(1, 8, 8, headerSize: 999), .. glyphs])));
        Assert.Contains("9 bytes per glyph", Refusal(() => Import([.. Psf2Header(1, 8, 8, bytesPerGlyph: 9), .. glyphs])));
        Assert.Contains("0x8", Refusal(() => Import([.. Psf2Header(1, 0, 8, bytesPerGlyph: 0), .. glyphs])));
        Assert.Contains("65x8", Refusal(() => Import([.. Psf2Header(1, 65, 8), .. new byte[72]])));
        Assert.Contains("glyph count 0", Refusal(() => Import([.. Psf2Header(0, 8, 8), .. glyphs])));
        Assert.Contains("glyph count 65537", Refusal(() => Import([.. Psf2Header(65537, 8, 8), .. glyphs])));
        Assert.Contains("PSF2 header is 32 bytes", Refusal(() => Import(Psf2Header(1, 8, 8)[..20])));
        Assert.Contains("height is 0", Refusal(() => Import([0x36, 0x04, 0x00, 0x00])));
        Assert.Contains("unknown bits", Refusal(() => Import([0x36, 0x04, 0x08, 0x08, .. new byte[2048]])));
    }

    [Fact]
    public void Truncated_glyph_data_is_refused_with_offsets()
    {
        string message = Refusal(() => Import([.. Psf2Header(3, 8, 8), .. new byte[20]]));
        Assert.Contains("truncated", message);
        Assert.Contains("byte 56", message);
        Assert.Contains("52 bytes", message);
        Assert.Contains("truncated", Refusal(() => Import([0x36, 0x04, 0x00, 0x08, .. new byte[100]])));
    }

    [Fact]
    public void Truncated_or_invalid_unicode_tables_are_refused()
    {
        byte[] head = [.. Psf2Header(2, 8, 1, flags: 1), 0x18, 0x3C];
        Assert.Contains("truncated", Refusal(() => Import([.. head, 0x41, 0xFF])));
        Assert.Contains("truncated", Refusal(() => Import([.. head, 0x41, 0xFF, 0xE2, 0x94])));
        Assert.Contains("not UTF-8", Refusal(() => Import([.. head, 0xC0, 0x80, 0xFF, 0xFF])));
        Assert.Contains("not UTF-8", Refusal(() => Import([.. head, 0x80, 0xFF, 0xFF])));
        Assert.Contains("not UTF-8", Refusal(() => Import([.. head, 0xED, 0xA0, 0x80, 0xFF, 0xFF])));
        Assert.Contains("not UTF-8", Refusal(() => Import([.. head, 0xF4, 0x90, 0x80, 0x80, 0xFF, 0xFF])));
        Assert.Contains("truncated", Refusal(() => Import([0x36, 0x04, 0x02, 0x01, .. new byte[256], 0x41, 0x00, 0xFF, 0xFF])));
    }

    [Fact]
    public void Ink_in_the_padding_bits_is_refused()
    {
        string message = Refusal(() => Import([.. Psf2Header(2, 6, 1), 0xFC, 0x03]));
        Assert.Contains("Glyph 1", message);
        Assert.Contains("beyond 6 pixels", message);
    }

    [Fact]
    public void A_baseline_outside_the_cell_is_refused()
    {
        byte[] data = Export(Synthetic.Font(8, 8, 2), FontFormat.Psf2).Data;
        Assert.Contains("1-8", Refusal(() => Import(data, baseline: 9)));
        Assert.Contains("1-8", Refusal(() => Import(data, baseline: 0)));
    }
}
