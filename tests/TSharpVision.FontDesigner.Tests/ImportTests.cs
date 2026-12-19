using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4a: the import profiles, on synthetic files.</summary>
public sealed class ImportTests
{
    private static TvfFont Import(string profile, byte[] bytes, ImportShape? shape = null)
    {
        ImportProfile p = ImportProfile.Find(profile)!;
        return BitmapImport.Import(p, bytes, shape ?? p.Shape, "source.fnt");
    }

    private static byte[] RowsOf(TvfFont font) => [.. font.Glyphs.Values.SelectMany(g => g.Rows.ToArray())];

    [Theory]
    [InlineData("atari8", 8, 8, 128, 7, "atari-screen")]
    [InlineData("capek21", 8, 8, 128, 7, "raw")]
    [InlineData("tos6x6", 6, 6, 256, 5, "atari-st")]
    [InlineData("tos8x8", 8, 8, 256, 7, "atari-st")]
    [InlineData("tos8x16", 8, 16, 256, 14, "atari-st")]
    public void A_profile_keeps_every_byte_through_save_and_reopen(
        string profile, int width, int height, int count, int baseline, string map)
    {
        byte[] source = Synthetic.Rows(width, height, count);
        TvfFont imported = Import(profile, source);
        TvfFont reopened = TvfReader.Read(TvfWriter.Write(imported));

        Assert.Equal((width, height, baseline, count), (reopened.Width, reopened.Height, reopened.Baseline, reopened.Glyphs.Count));
        Assert.Equal(source, RowsOf(reopened));
        Assert.Equal(Enumerable.Range(0, count), reopened.Glyphs.Keys);
        Assert.Empty(reopened.Unicode); // positions are not characters
        Assert.Equal([map], reopened.Maps.Keys);
        Assert.Equal(count, reopened.Maps[map].Entries.Count);
        Assert.All(reopened.Maps[map].Entries, entry => Assert.Equal(entry.Key, entry.Value));
    }

    [Fact]
    public void Atari_has_256_screen_codes_over_128_glyphs_and_Capek_assumes_nothing()
    {
        byte[] source = Synthetic.Rows(8, 8, 128);
        TvfFont atari = Import("atari8", source), capek = Import("capek21", source);

        TvfLegacyMap screen = atari.Maps["atari-screen"];
        for (int code = 0; code < 128; code++)
        {
            Assert.Equal(atari.Glyphs[code], atari.GlyphForCode(screen, code));
            Assert.Equal(atari.Glyphs[code].Inverted(), atari.GlyphForCode(screen, code + 128));
        }
        Assert.Equal(TvfInversePolicy.None, capek.Maps["raw"].Policy);
        Assert.Null(capek.GlyphForCode(capek.Maps["raw"], 0x80));
        Assert.DoesNotContain(ImportProfile.All, p => p.MapName == "atascii");
    }

    [Theory]
    [InlineData("atari8", 1023)]
    [InlineData("atari8", 1025)]
    [InlineData("atari8", 2048)]
    [InlineData("capek21", 0)]
    [InlineData("tos6x6", 1152)]   // the original form is not glyph rows
    [InlineData("tos8x16", 2048)]
    public void A_wrong_length_is_refused(string profile, int length) =>
        Assert.Contains("bytes", Assert.Throws<FontImportException>(() => Import(profile, new byte[length])).Message);

    [Fact]
    public void Ink_beyond_the_width_is_refused_and_never_cut()
    {
        byte[] rows = Synthetic.Rows(6, 6, 256);
        rows[40] |= 2;
        Assert.Contains("beyond 6", Assert.Throws<FontImportException>(() => Import("tos6x6", rows)).Message);
    }

    [Fact]
    public void Custom_rows_take_other_measures()
    {
        byte[] source = Synthetic.Rows(12, 20, 300);
        TvfFont font = Import("rows", source, new ImportShape(12, 20, 300, 16));
        Assert.Equal(source, RowsOf(font));
        Assert.Equal(256, font.Maps["raw"].Entries.Count); // a map has bytes, the font has more glyphs
    }

    [Theory]
    [InlineData(6, 6, 256)]
    [InlineData(8, 8, 256)]
    [InlineData(8, 16, 256)]
    [InlineData(6, 6, 3)]
    [InlineData(5, 7, 10)]
    public void A_GEM_form_is_read_scanline_by_scanline(int width, int height, int count)
    {
        TvfFont expected = Synthetic.Font(width, height, count);
        int line = (width * count + 15) / 16 * 2;
        var form = new byte[line * height];
        foreach ((int id, TvfGlyph glyph) in expected.Glyphs)
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    if (glyph[x, y]) form[y * line + (id * width + x) / 8] |= (byte)(0x80 >> ((id * width + x) % 8));

        TvfFont font = Import("gemform", form, new ImportShape(width, height, count, height));
        Assert.Equal(expected.Glyphs, font.Glyphs);
        Assert.Empty(font.Unicode);
    }

    [Fact]
    public void A_GEM_form_with_other_measures_is_refused()
    {
        var form = new byte[4096];
        Assert.Throws<FontImportException>(() => Import("gemform", form, new ImportShape(7, 16, 256, 14)));

        var padded = new byte[2];
        padded[1] = 1; // after the last glyph of a word-padded line
        Assert.Contains("after the last glyph",
            Assert.Throws<FontImportException>(() => Import("gemform", padded, new ImportShape(3, 1, 2, 1))).Message);
    }

    [Theory]
    [InlineData("rows", 0, 8, 1, 1)]
    [InlineData("rows", 65, 8, 1, 1)]
    [InlineData("rows", 8, 8, 0, 1)]
    [InlineData("rows", 8, 8, 1, 9)]
    [InlineData("rows", 8, 8, int.MaxValue, 7)]
    [InlineData("gemform", 64, 64, int.MaxValue, 60)]
    public void Measures_out_of_range_are_refused(string profile, int width, int height, int count, int baseline) =>
        Assert.Throws<FontImportException>(() => Import(profile, new byte[64], new ImportShape(width, height, count, baseline)));

    [Fact]
    public void An_outline_font_becomes_bitmaps_with_its_own_cmap()
    {
        string source = Synthetic.RepositoryFile("themes/atari-8/atarcc__.ttf");
        byte[] before = File.ReadAllBytes(source);
        var options = new OutlineOptions(new ImportShape(16, 16, 0, 14), 16, OutlineRendering.Crisp, "41-5A,20,1F600");

        OutlineResult result = OutlineImport.Import(source, options);

        Assert.Equal(27, result.Font.Glyphs.Count);
        Assert.Equal(1, result.Missing);
        Assert.True(result.Font.GlyphForScalar(' ')!.IsBlank);
        Assert.False(result.Font.GlyphForScalar('A')!.IsBlank);
        Assert.NotEqual(result.Font.GlyphForScalar('A'), result.Font.GlyphForScalar('B'));
        Assert.Empty(result.Font.Maps);
        Assert.Null(TvfWriter.Validate(result.Font));
        Assert.Equal(TvfWriter.Write(result.Font), TvfWriter.Write(OutlineImport.Import(source, options).Font));
        Assert.Equal(before, File.ReadAllBytes(source));
    }

    [Fact]
    public void An_automatic_size_fits_and_bad_outline_input_is_refused()
    {
        string source = Synthetic.RepositoryFile("themes/atari-8/atarcc__.ttf");
        var cell = new ImportShape(8, 16, 0, 13);
        OutlineResult fitted = OutlineImport.Import(source, new OutlineOptions(cell, 0, OutlineRendering.Threshold, "48,4D,67,6A,79"));
        Assert.Equal(0, fitted.Clipped);
        Assert.True(fitted.PointSize >= 4);

        using var work = new Workspace();
        string junk = work.File("junk.ttf", Synthetic.Noise(300));
        Assert.Throws<FontImportException>(() => OutlineImport.Import(junk, new OutlineOptions(cell, 0, OutlineRendering.Crisp, "41")));
        foreach (string ranges in new[] { "", "xyz", "5A-41", "0-10000", "D800", "110000", "7FFFFFFF" })
            Assert.Throws<FontImportException>(() => OutlineImport.ParseRanges(ranges));
        Assert.Equal([0x20, 0x41, 0x42, 0x10C], OutlineImport.ParseRanges("41-42, U+10C,20,41"));
    }

    [Fact]
    public void The_command_line_imports_inspects_and_never_overwrites()
    {
        using var work = new Workspace();
        byte[] source = Synthetic.Rows(8, 8, 128);
        string input = work.File("set.fnt", source), target = work.At("set.tvf");
        var output = new StringWriter();

        Assert.Equal(0, CommandLine.TryRun(["--import", "atari8", input, target], output, output));
        Assert.Equal(source, RowsOf(TvfReader.ReadFile(target)));
        Assert.Equal(0, CommandLine.TryRun(["--inspect", target], output, output));
        Assert.Contains("80-FF inverse", output.ToString());
        Assert.Equal(1, CommandLine.TryRun(["--import", "atari8", input, target], output, output));
        Assert.Equal(1, CommandLine.TryRun(["--import", "atari8", input, work.At("out.fnt")], output, output));
        Assert.Equal(1, CommandLine.TryRun(["--import", "atari8", input, work.At("b.tvf"), "--shape", "8x8x2"], output, output));
        Assert.Null(CommandLine.TryRun([], output, output));
        Assert.Null(CommandLine.TryRun([target], output, output));
        Assert.Equal(source, File.ReadAllBytes(input));
    }
}
