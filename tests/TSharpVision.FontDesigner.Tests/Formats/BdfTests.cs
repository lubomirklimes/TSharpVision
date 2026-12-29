using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

/// <summary>TV20-R1e.5: BDF export and import, on synthetic fonts and hand-written files only.</summary>
public sealed class BdfTests
{
    // ── Fixtures ──

    private static ExportResult Export(TvfFont font, bool tight = true, bool strict = false) =>
        FontInterchange.Export(font, new ExportRequest(FontFormat.Bdf, strict) { TightBoxes = tight });

    private static InterchangeResult Import(byte[] data, bool strict = false) =>
        FontInterchange.Import(data, "fixture.bdf", new InterchangeRequest(FontFormat.Bdf, strict));

    private static InterchangeResult Import(params string[] lines) => Import(Text(lines));

    private static byte[] Text(string[] lines) => Encoding.ASCII.GetBytes(string.Join("\n", lines) + "\n");

    private static bool Has(ConversionReport report, ConversionCategory category, string code) =>
        report.Items.Any(i => i.Category == category && i.Code == code);

    private static string Refusal(params string[] lines) =>
        Assert.Throws<ConversionRefusedException>(() => Import(lines)).Message;

    /// <summary>A 5x8 cell, ascent 6, descent 2.</summary>
    private static string[] Header(int chars, string registry = "ISO10646", string encoding = "1",
        string ascent = "FONT_ASCENT 6", string descent = "FONT_DESCENT 2", string box = "5 8 0 -2") =>
    [
        "STARTFONT 2.1", "COMMENT synthetic fixture", "FONT -Fixture-Test-Medium-R-Normal--8-80-75-75-C-50-ISO10646-1",
        "SIZE 8 75 75", $"FONTBOUNDINGBOX {box}", "STARTPROPERTIES 4", ascent, descent,
        $"CHARSET_REGISTRY \"{registry}\"", $"CHARSET_ENCODING \"{encoding}\"", "ENDPROPERTIES", $"CHARS {chars}",
    ];

    private static string[] Char(string name, int encoding, string bbx, params string[] rows) =>
        [$"STARTCHAR {name}", $"ENCODING {encoding}", "SWIDTH 600 0", "DWIDTH 5 0", $"BBX {bbx}", "BITMAP", .. rows, "ENDCHAR"];

    private static TvfFont RoundTripFont()
    {
        TvfFont font = Synthetic.Font(8, 10, 5, baseline: 8);
        font = FontEdits.MapScalar(font, 'A', 0);
        font = FontEdits.MapScalar(font, 0x391, 0);
        font = FontEdits.MapScalar(font, 'B', 1);
        font = FontEdits.MapScalar(font, 'C', 2);
        font = FontEdits.MapScalar(font, 0x1F600, 3);
        return FontEdits.SetMetadata(font, new TvfMetadata("Test \"Pixel\" Čeština",
                Description: "Line one\nLine two with a \\ backslash and \"quotes\"",
                Source: "Drawn by hand\nfor tests",
                Attribution: "Public domain\nNo rights reserved"));
    }

    // ── Import ──

    [Fact]
    public void A_fixed_cell_font_imports_with_its_baseline()
    {
        InterchangeResult result = Import(
        [
            .. Header(2),
            .. Char("A", 'A', "5 6 0 0", "20", "50", "88", "F8", "88", "88"),
            .. Char("g", 'g', "5 8 0 -2", "00", "00", "78", "88", "88", "78", "08", "70"),
            "ENDFONT",
        ]);
        TvfFont font = result.Font;
        Assert.Equal((5, 8, 6), (font.Width, font.Height, font.Baseline));
        Assert.Equal(["..#..", ".#.#.", "#...#", "#####", "#...#", "#...#", ".....", "....."], Synthetic.Art(font.Glyphs[0]));
        Assert.Equal([".....", ".....", ".####", "#...#", "#...#", ".####", "....#", ".###."], Synthetic.Art(font.Glyphs[1]));
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0, ['g'] = 1 }, font.Unicode);
        Assert.Equal("Test", font.Metadata.Family);
        Assert.True(Has(result.Report, ConversionCategory.Exact, "baseline"));
        Assert.True(Has(result.Report, ConversionCategory.Lost, "glyph-names"));
        Assert.True(Has(result.Report, ConversionCategory.Unsupported, "font-name"));
        Assert.True(Has(result.Report, ConversionCategory.Unsupported, "comments"));
        Assert.True(Has(result.Report, ConversionCategory.Normalized, "swidth"));
    }

    [Fact]
    public void Boxes_smaller_than_the_cell_with_positive_and_negative_offsets_are_placed()
    {
        InterchangeResult result = Import(
        [
            .. Header(3),
            .. Char("uni002E", '.', "1 1 2 0", "80"),
            .. Char("uni0027", '\'', "2 2 3 4", "40", "C0"),
            .. Char("uni005F", '_', "3 1 -1 -2", "60"),
            "ENDFONT",
        ]);
        string[][] art = [.. result.Font.Glyphs.Values.Select(Synthetic.Art)];
        Assert.Equal([".....", ".....", ".....", ".....", ".....", "..#..", ".....", "....."], art[0]);
        Assert.Equal(["....#", "...##", ".....", ".....", ".....", ".....", ".....", "....."], art[1]);
        Assert.Equal([".....", ".....", ".....", ".....", ".....", ".....", ".....", "##..."], art[2]);
        Assert.True(Has(result.Report, ConversionCategory.Normalized, "glyph-names"));
    }

    [Fact]
    public void Rows_are_padded_to_whole_bytes()
    {
        TvfFont narrow = Import([.. Header(1), .. Char("x", 'x', "5 1 0 0", "A8"), "ENDFONT"]).Font;
        Assert.Equal("#.#.#", Synthetic.Art(narrow.Glyphs[0])[5]);
        // Longer rows are accepted when the extra bytes are zero.
        Assert.Equal(narrow.Glyphs, Import([.. Header(1), .. Char("x", 'x', "5 1 0 0", "A80000"), "ENDFONT"]).Font.Glyphs);

        string[] wide = ["STARTFONT 2.1", "FONTBOUNDINGBOX 12 2 0 0", "STARTPROPERTIES 2", "FONT_ASCENT 2", "FONT_DESCENT 0",
            "ENDPROPERTIES", "CHARS 1", "STARTCHAR w", "ENCODING 119", "DWIDTH 12 0", "BBX 12 2 0 0", "BITMAP", "FFF0", "8010",
            "ENDCHAR", "ENDFONT"];
        TvfFont font = Import(wide).Font;
        Assert.Equal(["############", "#..........#"], Synthetic.Art(font.Glyphs[0]));
        Assert.True(Has(Import(wide).Report, ConversionCategory.Defaulted, "glyph-ids"));
    }

    [Fact]
    public void Unencoded_and_duplicate_glyphs_are_kept_unmapped()
    {
        InterchangeResult result = Import(
        [
            .. Header(4),
            .. Char("A", 'A', "1 1 0 0", "80"),
            .. Char("extra", -1, "1 1 1 0", "80"),
            .. Char("A.alt", 'A', "1 1 2 0", "80"),
            "STARTCHAR other", "ENCODING -1 300", "DWIDTH 5 0", "BBX 1 1 3 0", "BITMAP", "80", "ENDCHAR",
            "ENDFONT",
        ]);
        Assert.Equal(4, result.Font.Glyphs.Count);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0 }, result.Font.Unicode);
        Assert.True(Has(result.Report, ConversionCategory.Exact, "unencoded-glyphs"));
        Assert.True(Has(result.Report, ConversionCategory.Unresolved, "duplicate-encoding"));
        Assert.True(Has(result.Report, ConversionCategory.Unsupported, "alternate-encodings"));
    }

    [Fact]
    public void Identical_bitmaps_of_two_characters_share_one_glyph()
    {
        InterchangeResult result = Import(
        [
            .. Header(3),
            .. Char("uni0041", 'A', "1 1 0 0", "80"),
            .. Char("uni0042", 'B', "1 1 1 0", "80"),
            .. Char("uni0391", 0x391, "1 1 0 0", "80"),
            "ENDFONT",
        ]);
        Assert.Equal(2, result.Font.Glyphs.Count);
        Assert.Equal(new Dictionary<int, int> { ['A'] = 0, ['B'] = 1, [0x391] = 0 }, result.Font.Unicode);
        Assert.True(Has(result.Report, ConversionCategory.Normalized, "aliases-merged"));
    }

    [Fact]
    public void A_non_unicode_registry_becomes_a_legacy_map()
    {
        InterchangeResult result = Import(
        [
            .. Header(3, registry: "ISO8859", encoding: "2"),
            .. Char("Ccaron", 0xC8, "1 1 0 0", "80"),
            .. Char("space", 0x20, "0 0 0 0"),
            .. Char("big", 300, "1 1 4 0", "80"),
            "ENDFONT",
        ]);
        TvfFont font = result.Font;
        Assert.Empty(font.Unicode);
        TvfLegacyMap map = Assert.Single(font.LegacyMaps.Values);
        Assert.Equal("iso8859-2", map.Name);
        Assert.Equal(new Dictionary<int, int> { [0x20] = 1, [0xC8] = 0 }, map.Entries);
        Assert.Equal(3, font.Glyphs.Count);
        Assert.True(Has(result.Report, ConversionCategory.Unresolved, "unicode"));
        Assert.True(Has(result.Report, ConversionCategory.Unresolved, "codes"));
    }

    [Fact]
    public void Metrics_fall_back_to_the_font_bounding_box()
    {
        InterchangeResult result = Import(
        [
            "STARTFONT 2.1", "FONT -Fixture-Box-Medium-R-Normal--8-80-75-75-C-50-ISO10646-1", "FONTBOUNDINGBOX 4 7 0 -1",
            "CHARS 1", "STARTCHAR one", "ENCODING 49", "BBX 1 7 3 -1", "BITMAP", "80", "80", "80", "80", "80", "80", "80", "ENDCHAR",
            "ENDFONT",
        ]);
        Assert.Equal((4, 7, 6), (result.Font.Width, result.Font.Height, result.Font.Baseline));
        Assert.Equal("Box", result.Font.Metadata.Family);
        Assert.True(Has(result.Report, ConversionCategory.Defaulted, "baseline"));
        Assert.True(Has(result.Report, ConversionCategory.Defaulted, "advance"));
    }

    [Fact]
    public void A_proportional_font_is_refused_with_its_advances()
    {
        string message = Refusal(
        [
            .. Header(2),
            .. Char("A", 'A', "1 1 0 0", "80"),
            "STARTCHAR i", "ENCODING 105", "DWIDTH 3 0", "BBX 1 1 0 0", "BITMAP", "80", "ENDCHAR",
            "ENDFONT",
        ]);
        Assert.Contains("proportional", message);
        Assert.Contains("3, 5", message);
    }

    [Fact]
    public void Ink_outside_the_cell_is_refused()
    {
        Assert.Contains("outside the 5x8 cell", Refusal([.. Header(1), .. Char("wide", 'w', "6 1 0 0", "FC"), "ENDFONT"]));
        Assert.Contains("'high'", Refusal([.. Header(1), .. Char("high", 'h', "1 1 0 6", "80"), "ENDFONT"]));
        Assert.Contains("(-1, ", Refusal([.. Header(1), .. Char("left", 'l', "1 1 -1 0", "80"), "ENDFONT"]));
        // Blank parts of a box may lie outside the cell.
        Assert.True(Import([.. Header(1), .. Char("pad", 'p', "2 1 -1 0", "40"), "ENDFONT"]).Font.Glyphs[0][0, 5]);
    }

    [Fact]
    public void Invalid_records_are_refused_with_line_numbers()
    {
        string[] ok = Char("A", 'A', "1 1 0 0", "80");
        Assert.Contains("has no ENDCHAR", Refusal([.. Header(2), .. ok[..^1], .. ok, "ENDFONT"]));
        Assert.Contains("has 1 bitmap rows", Refusal([.. Header(1), .. Char("A", 'A', "1 2 0 0", "80"), "ENDFONT"]));
        Assert.Contains("more bitmap rows", Refusal([.. Header(1), .. Char("A", 'A', "1 1 0 0", "80", "80"), "ENDFONT"]));
        Assert.Contains("not hexadecimal", Refusal([.. Header(1), .. Char("A", 'A', "1 1 0 0", "GZ"), "ENDFONT"]));
        Assert.Contains("odd number", Refusal([.. Header(1), .. Char("A", 'A', "1 1 0 0", "800"), "ENDFONT"]));
        Assert.Contains("needs 4", Refusal([.. Header(1), .. Char("A", 'A', "12 1 0 0", "FF"), "ENDFONT"]));
        Assert.Contains("beyond its BBX width 5", Refusal([.. Header(1), .. Char("A", 'A', "5 1 0 0", "FC"), "ENDFONT"]));
        Assert.Contains("beyond its BBX width 5", Refusal([.. Header(1), .. Char("A", 'A', "5 1 0 0", "F801"), "ENDFONT"]));
        Assert.Contains("CHARS 70000", Refusal([.. Header(70000), .. ok, "ENDFONT"]));
        Assert.Contains("'x' after BBX", Refusal([.. Header(1), .. Char("A", 'A', "1 x 0 0", "80"), "ENDFONT"]));
        Assert.Contains("32-bit", Refusal([.. Header(1), .. Char("A", 'A', "1 99999999999 0 0", "80"), "ENDFONT"]));
        Assert.Contains("without ENDFONT", Refusal([.. Header(1), .. ok]));
        Assert.Contains("STARTFONT appears again", Refusal([.. Header(1), "STARTFONT 2.1", .. ok, "ENDFONT"]));
        Assert.Contains("CHARS says 2", Refusal([.. Header(2), .. ok, "ENDFONT"]));
        Assert.Contains("after ENDFONT", Refusal([.. Header(1), .. ok, "ENDFONT", "STARTCHAR B"]));
        Assert.Contains("starts with STARTFONT", Refusal(["CHARS 0"]));
        Assert.Contains("version", Refusal(["STARTFONT 3.0"]));
        Assert.Contains("no ENCODING", Refusal([.. Header(1), "STARTCHAR A", "BBX 1 1 0 0", "BITMAP", "80", "ENDCHAR", "ENDFONT"]));
        Assert.Contains("no closing quote", Refusal(["STARTFONT 2.1", "STARTPROPERTIES 1", "FAMILY_NAME \"Open", "ENDPROPERTIES"]));
        Assert.Contains("must be a number", Refusal([.. Header(1, ascent: "FONT_ASCENT \"6\""), .. ok, "ENDFONT"]));
        Assert.Contains("Line 15:", Refusal([.. Header(1), "STARTCHAR A", "ENCODING 65", "BOGUS 1", "ENDCHAR", "ENDFONT"]));
        Assert.Contains("1-64", Refusal([.. Header(1, ascent: "FONT_ASCENT 60", descent: "FONT_DESCENT 5"), .. ok, "ENDFONT"]));
    }

    [Fact]
    public void Oversized_files_and_control_characters_are_refused()
    {
        Assert.Contains("limit", Assert.Throws<ConversionRefusedException>(() => Import(new byte[16 * 1024 * 1024 + 1])).Message);
        Assert.Contains("control character", Assert.Throws<ConversionRefusedException>(() =>
            Import(Encoding.ASCII.GetBytes("STARTFONT 2.1\n\u0001\n"))).Message);
    }

    // ── Export and round trips ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tvf_to_bdf_to_tvf_keeps_everything_but_the_legacy_maps(bool tight)
    {
        TvfFont font = RoundTripFont();
        ExportResult export = Export(font, tight);
        Assert.True(Has(export.Report, ConversionCategory.Transformed, "aliases"));
        Assert.True(Has(export.Report, ConversionCategory.Exact, "unmapped-glyphs"));
        Assert.True(Has(export.Report, ConversionCategory.Normalized, "glyph-ids"));

        InterchangeResult back = Import(export.Data);
        Assert.True(back.Report.Lossless, string.Join("; ", back.Report.Text()));
        Assert.Equal(font.Glyphs, back.Font.Glyphs);
        Assert.Equal(font.Unicode, back.Font.Unicode);
        Assert.Equal((font.Width, font.Height, font.Baseline), (back.Font.Width, back.Font.Height, back.Font.Baseline));
        Assert.Equal(font.Metadata, back.Font.Metadata);
        Assert.Empty(back.Font.LegacyMaps);
        Assert.True(Has(back.Report, ConversionCategory.Normalized, "aliases-merged"));
    }

    [Fact]
    public void The_export_is_deterministic_and_uses_line_feeds_only()
    {
        TvfFont font = RoundTripFont();
        byte[] first = Export(font).Data, second = Export(font).Data;
        Assert.Equal(first, second);
        Assert.DoesNotContain((byte)'\r', first);
        Assert.Equal(first, Export(Import(first).Font).Data);
    }

    [Fact]
    public void The_export_writes_the_expected_header_and_records()
    {
        TvfFont font = FontEdits.SetGlyph(FontEdits.New(8, 16, 13, 2, "Grid-Test*"), 1,
            TvfGlyph.Create(8, 16, (x, y) => x is >= 2 and <= 4 && y is >= 3 and <= 12));
        font = FontEdits.MapScalar(FontEdits.MapScalar(font, ' ', 0), 0x10000, 1);
        string tight = Encoding.UTF8.GetString(Export(font).Data);
        string[] lines = tight.Split('\n');
        Assert.Equal("STARTFONT 2.1", lines[0]);
        Assert.Contains("FONT -TSharpVision-GridTest-Medium-R-Normal--16-160-75-75-C-80-ISO10646-1", lines);
        Assert.Contains("FONTBOUNDINGBOX 8 16 0 -3", lines);
        Assert.Contains("FAMILY_NAME \"Grid-Test*\"", lines);
        Assert.Contains("FONT_ASCENT 13", lines);
        Assert.Contains("FONT_DESCENT 3", lines);
        Assert.Contains("CHARS 2", lines);
        Assert.Contains("SWIDTH 480 0", lines);
        Assert.Contains("STARTCHAR u10000", lines);
        Assert.Contains("BBX 0 0 0 0", lines);
        Assert.Contains("BBX 3 10 2 0", lines);
        Assert.Contains("E0", lines);
        Assert.EndsWith("ENDFONT\n", tight);

        string cell = Encoding.UTF8.GetString(Export(font, tight: false).Data);
        Assert.Contains("BBX 8 16 0 -3\nBITMAP\n00\n", cell);
        Assert.Equal(font.Glyphs, Import(Encoding.UTF8.GetBytes(cell)).Font.Glyphs);
    }

    [Fact]
    public void Renumbered_or_merged_glyphs_and_legacy_maps_are_reported()
    {
        TvfFont font = Synthetic.Font(8, 8, 4);
        font = FontEdits.MapScalar(FontEdits.MapScalar(font, 'B', 0), 'A', 1);
        font = FontEdits.AddMap(font, "atari");
        ExportResult export = Export(font);
        Assert.True(Has(export.Report, ConversionCategory.Lost, "glyph-ids"));
        Assert.True(Has(export.Report, ConversionCategory.Unsupported, "legacy-maps"));
        Assert.Throws<ConversionRefusedException>(() => Export(font, strict: true));

        TvfFont blanks = FontEdits.MapScalar(FontEdits.MapScalar(FontEdits.New(8, 8, 7, 2, "Blank"), ' ', 0), 0xA0, 1);
        ConversionItem merged = Assert.Single(Export(blanks).Report.Items, i => i.Code == "glyph-ids");
        Assert.Equal(ConversionCategory.Lost, merged.Category);
        Assert.Contains("1 into 0", merged.Message);
        Assert.Single(Import(Export(blanks).Data).Font.Glyphs);
    }

    [Fact]
    public void A_plain_font_exports_and_imports_strictly()
    {
        TvfFont font = FontEdits.MapScalar(FontEdits.MapScalar(Synthetic.Font(6, 9, 2, baseline: 7), 'a', 0), 'b', 1);
        ExportResult export = Export(font, strict: true);
        InterchangeResult back = Import(export.Data, strict: true);
        Assert.Equal(font.Glyphs, back.Font.Glyphs);
        Assert.Equal(font.Unicode, back.Font.Unicode);
    }

    [Fact]
    public void Refusals_write_negative_numbers_with_an_ascii_minus_in_every_culture()
    {
        // R1f.2: sv-SE writes -5 with U+2212 MINUS SIGN; a diagnostic must not.
        string[] negativeEncoding = [.. Header(1), .. Char("A", -5, "1 1 0 0", "80"), "ENDFONT"]; // made before the culture changes
        string[] negativeDescent = [.. Header(1, descent: "FONT_DESCENT -9"), .. Char("A", 65, "1 1 0 0", "80"), "ENDFONT"];
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("sv-SE");
        try
        {
            string encoding = Refusal(negativeEncoding);
            Assert.Contains("ENCODING -5 is neither", encoding);
            string cell = Refusal(negativeDescent);
            Assert.Contains("descent -9) is -3", cell);
            Assert.DoesNotContain('\u2212', encoding + cell);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
