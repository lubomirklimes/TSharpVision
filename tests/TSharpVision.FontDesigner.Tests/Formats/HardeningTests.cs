using System.Buffers.Binary;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

/// <summary>Hostile inputs and edge cases found by the independent review of the interchange formats.</summary>
public sealed class HardeningTests
{
    private static byte[] Ttf(TvfFont font, TrueTypeOptions? options = null) =>
        FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType) { TrueType = options ?? new() }).Data;

    private static InterchangeResult ImportTtf(byte[] file) =>
        FontInterchange.Import(file, "font.ttf", new InterchangeRequest(FontFormat.TrueType));

    /// <summary>Ink only on even pixels: every coordinate is a multiple of two pixels.</summary>
    private static TvfFont EvenFont()
    {
        TvfFont font = FontEdits.New(8, 8, 6, 2, "Even");
        font = FontEdits.SetGlyph(font, 0, TvfGlyph.Create(8, 8, (x, y) => x is >= 2 and < 4 && y is >= 2 and < 6));
        font = FontEdits.SetGlyph(font, 1, TvfGlyph.Create(8, 8, (x, y) => x < 4 && y < 2));
        return FontEdits.MapScalar(FontEdits.MapScalar(font, 0x41, 0), 0x42, 1);
    }

    [Fact]
    public void A_pixel_ttf_import_keeps_the_declared_cell_when_the_ink_lies_on_a_coarser_grid()
    {
        TvfFont font = EvenFont();
        InterchangeResult back = ImportTtf(Ttf(font, new TrueTypeOptions { BlankNotdef = true }));
        Assert.Equal((8, 8, 6), (back.Font.Width, back.Font.Height, back.Font.Baseline));
        foreach ((int id, TvfGlyph glyph) in font.Glyphs) Assert.Equal(glyph, back.Font.Glyphs[id]);
        Assert.DoesNotContain(back.Report.Items, i => i.Code == "grid");
    }

    [Fact]
    public void Without_a_declared_pixel_size_the_inferred_grid_is_reported()
    {
        byte[] file = Ttf(EvenFont(), new TrueTypeOptions { BlankNotdef = true });
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(Structure.Offset(file, "head") + 46), 0); // lowestRecPPEM
        InterchangeResult back = ImportTtf(file);
        Assert.Equal(4, back.Font.Width);
        Assert.Contains(back.Report.Items, i => i.Code == "grid" && i.Category == ConversionCategory.Defaulted);
    }

    [Fact]
    public void Cmap_groups_that_span_too_many_codes_are_refused_quickly()
    {
        TvfFont font = FontEdits.New(4, 4, 3, 6, "Groups");
        for (int i = 0; i < 6; i++) font = FontEdits.MapScalar(font, 0x10000 + 2 * i, i); // six format-12 groups
        byte[] file = Ttf(font);
        ReadOnlySpan<byte> cmap = file.AsSpan(Structure.Offset(file, "cmap"));
        int subtables = BinaryPrimitives.ReadUInt16BigEndian(cmap[2..]), twelve = -1;
        for (int i = 0; i < subtables; i++)
        {
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap[(8 + 8 * i)..]);
            if (BinaryPrimitives.ReadUInt16BigEndian(cmap[offset..]) == 12) twelve = Structure.Offset(file, "cmap") + offset;
        }
        Assert.True(twelve > 0);
        int groups = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(twelve + 12));
        Assert.True(groups >= 5);
        for (int g = 0; g < groups; g++)
        {
            Span<byte> group = file.AsSpan(twelve + 16 + 12 * g, 12);
            BinaryPrimitives.WriteUInt32BigEndian(group, 0);
            BinaryPrimitives.WriteUInt32BigEndian(group[4..], 0x10FFFF);
            BinaryPrimitives.WriteUInt32BigEndian(group[8..], 60000); // beyond the glyphs: nothing is mapped
        }
        Assert.Contains("too many characters", Assert.Throws<ConversionRefusedException>(() => ImportTtf(file)).Message);
    }

    [Fact]
    public void U_FFFF_is_written_in_cmap_format_12_and_read_back()
    {
        TvfFont font = FontEdits.MapScalar(FontEdits.MapScalar(FontEdits.New(4, 4, 3, 2, "FFFF"), 0x41, 0), 0xFFFF, 1);
        InterchangeResult back = ImportTtf(Ttf(font));
        Assert.Equal(font.Unicode, back.Font.Unicode);
    }

    [Fact]
    public void More_glyphs_than_post_format_2_can_name_get_post_format_3_and_a_lost_item()
    {
        const int count = TrueTypeExport.MaxNamedGlyphs + 1;
        TvfFont font = FontEdits.MapScalar(FontEdits.New(2, 2, 1, count, "Many"), 0x41, 0);
        ExportResult export = FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType));
        Structure.Check(export.Data);
        Assert.Equal(0x00030000u, BinaryPrimitives.ReadUInt32BigEndian(export.Data.AsSpan(Structure.Offset(export.Data, "post"))));
        Assert.Contains(export.Report.Items, i => i.Code == "glyph-ids" && i.Category == ConversionCategory.Lost);
        Assert.Equal(count, ImportTtf(export.Data).Font.Glyphs.Count);
    }

    [Fact]
    public void A_BDF_box_taller_than_any_cell_is_refused_before_anything_is_allocated()
    {
        string bdf = string.Join("\n",
            "STARTFONT 2.1", "FONT -x-y-medium-r-normal--8-80-75-75-c-80-iso10646-1", "SIZE 8 75 75", "FONTBOUNDINGBOX 8 8 0 -2",
            "STARTPROPERTIES 2", "FONT_ASCENT 6", "FONT_DESCENT 2", "ENDPROPERTIES", "CHARS 1",
            "STARTCHAR A", "ENCODING 65", "SWIDTH 600 0", "DWIDTH 8 0", "BBX 8 2147483647 0 0", "BITMAP", "00", "ENDCHAR", "ENDFONT", "");
        string message = Assert.Throws<ConversionRefusedException>(() =>
            FontInterchange.Import(Encoding.ASCII.GetBytes(bdf), "big.bdf", new InterchangeRequest(FontFormat.Bdf))).Message;
        Assert.Contains("BBX", message);
    }

    [Fact]
    public void A_sidecar_with_a_lone_surrogate_is_refused()
    {
        TvfFont font = FontEdits.MapScalar(FontEdits.New(4, 4, 3, 1, "Plain"), 0x41, 0);
        ExportResult export = FontInterchange.Export(font, new ExportRequest(FontFormat.Raw, Metadata: true));
        string json = Encoding.UTF8.GetString(export.Metadata!).Replace("\"Plain\"", "\"\\ud800\"", StringComparison.Ordinal);
        Assert.Contains("\\ud800", json);
        var request = new InterchangeRequest(FontFormat.Raw) { Metadata = Encoding.UTF8.GetBytes(json), MetadataName = "font.json" };
        Assert.Contains("surrogate", Assert.Throws<ConversionRefusedException>(() =>
            FontInterchange.Import(export.Data, "font.bin", request)).Message);
    }
}
