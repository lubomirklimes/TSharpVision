using System.Buffers.Binary;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4a: TVF version 1, byte for byte, and what a reader refuses.</summary>
public sealed class TvfFormatTests
{
    // docs/tvf-format.md, "Example".
    private const string DocumentedExample =
        "5456461A010030005B0000002E42F9EB08000800070000000100000001000000010000000B000000000000000000000" +
        "00300426F7800000000000007000000FF818181818181FFA1250000070000000372617700010001" + "07000000";

    private static TvfFont Example()
    {
        var font = new TvfFontBuilder(8, 8, 7, new TvfMetadata("Box"));
        font.SetGlyph(7, TvfGlyph.FromRows(8, 8, [0xFF, 0x81, 0x81, 0x81, 0x81, 0x81, 0x81, 0xFF]));
        font.MapUnicode(0x25A1, 7);
        font.SetLegacyMap(Map("raw", TvfInversePolicy.None, (1, 7)));
        return font.Build();
    }

    private static TvfLegacyMap Map(string name, TvfInversePolicy policy, params (int Code, int Glyph)[] entries) =>
        new(name, policy, entries.Select(e => KeyValuePair.Create(e.Code, e.Glyph)));

    // The header as the document describes it; the library keeps its own to itself.
    private const int HeaderSize = 48, CrcOffset = 12;

    // CRC-32 of zlib and PNG, bit by bit, with its own field as zero.
    private static uint Crc(byte[] file)
    {
        uint crc = 0xFFFFFFFF;
        for (int at = 0; at < file.Length; at++)
        {
            crc ^= at is >= CrcOffset and < CrcOffset + 4 ? 0u : file[at];
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static int BeforeGlyphs(byte[] file) =>
        HeaderSize + BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(36));

    private static byte[] Sealed(byte[] file)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(CrcOffset), Crc(file));
        return file;
    }

    private static string Refusal(byte[] file) => Assert.Throws<TvfException>(() => TvfFont.Load(file)).Message;

    private static string RefusalOf(Action<byte[]> change)
    {
        byte[] file = Example().ToArray();
        change(file);
        return Refusal(Sealed(file));
    }

    [Fact]
    public void The_documented_example_is_the_encoding()
    {
        byte[] written = Example().ToArray();
        Assert.Equal(91, written.Length);
        Assert.Equal(DocumentedExample, Convert.ToHexString(written));

        string document = File.ReadAllText(Synthetic.RepositoryFile("docs/tvf-format.md"));
        string table = document[document.IndexOf("```text", StringComparison.Ordinal)..document.IndexOf("A reader in Python", StringComparison.Ordinal)];
        string printed = string.Concat(table.Split('\n').Where(line => line.Length > 4 && line.StartsWith("00", StringComparison.Ordinal))
            .SelectMany(line => line[6..Math.Min(line.Length, 54)].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(part => part.Length == 2));
        Assert.Equal(DocumentedExample, printed);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(6, 6, 256)]
    [InlineData(8, 8, 128)]
    [InlineData(8, 16, 256)]
    [InlineData(7, 11, 3)]
    [InlineData(12, 24, 300)]
    [InlineData(16, 16, 1000)]
    [InlineData(64, 64, 2)]
    public void Every_size_round_trips_to_the_same_bytes_and_rows(int width, int height, int count)
    {
        TvfFont font = Synthetic.Font(width, height, count);
        byte[] first = font.ToArray();
        TvfFont read = TvfFont.Load(first);

        Assert.Equal((width, height, font.Baseline, count), (read.Width, read.Height, read.Baseline, read.Glyphs.Count));
        Assert.All(font.Glyphs, g => Assert.Equal(g.Value.Rows.ToArray(), read.Glyphs[g.Key].Rows.ToArray()));
        Assert.Equal(first, read.ToArray());
    }

    [Fact]
    public void Save_load_save_is_identical_with_everything_in_the_font()
    {
        TvfFont font = Synthetic.Font(count: 5);
        TvfGlyph blank = TvfGlyph.Blank(8, 8);
        font = font.Edit(b =>
        {
            b.SetSourceSize(6, 6);
            b.Metadata = new TvfMetadata("Písmo 字", "first line\nsecond line", "made here", "nobody");
            b.SetGlyph(1000, blank);
            b.SetGlyph(TvfFormat.MaxGlyphId, blank);
            foreach ((int scalar, int id) in new[] { (0, 1), ('A', 2), (0x391, 2), (0x1F600, 3), (0x10FFFF, TvfFormat.MaxGlyphId) })
                b.MapUnicode(scalar, id);
            b.SetLegacyMap(Map("atari-screen", TvfInversePolicy.HighBitInverse, (0, 0), (127, 1)));
            b.SetLegacyMap(Map("cp437", TvfInversePolicy.None, (255, 4)));
            b.SetLegacyMap(new TvfLegacyMap("atascii"));
        });

        byte[] first = font.ToArray();
        TvfFont read = TvfFont.Load(first);

        Assert.Equal(first, read.ToArray());
        Assert.Equal(font.Metadata, read.Metadata);
        Assert.Equal((6, 6), (read.SourceWidth, read.SourceHeight));
        Assert.Equal(font.Unicode, read.Unicode);
        Assert.Equal(["atari-screen", "atascii", "cp437"], read.LegacyMaps.Keys);
        Assert.Equal(TvfInversePolicy.HighBitInverse, read.LegacyMaps["atari-screen"].InversePolicy);
        Assert.Equal(4, read.LegacyMaps["cp437"].Entries[255]);
    }

    [Fact]
    public void The_encoding_does_not_depend_on_the_order_of_building()
    {
        TvfFont font = Synthetic.Font(count: 8);
        TvfFont forwards = font, backwards = font;
        for (int i = 0; i < 8; i++)
        {
            forwards = FontEdits.MapScalar(forwards, 'a' + i, i);
            backwards = FontEdits.MapScalar(backwards, 'a' + 7 - i, 7 - i);
        }
        Assert.Equal(forwards.ToArray(), backwards.ToArray());
    }

    [Fact]
    public void Unmapped_and_blank_are_different_and_aliases_share_a_glyph()
    {
        TvfFont font = Synthetic.Font();
        font = font.Edit(b =>
        {
            b.SetGlyph(9, TvfGlyph.Blank(8, 8));
            foreach ((int scalar, int id) in new[] { (' ', 9), ('K', 1), (0x212A, 1), (0x1F600, 2) }) b.MapUnicode(scalar, id);
        });
        TvfFont read = TvfFont.Load(font.ToArray());

        Assert.True(read.GetGlyph(' ')!.IsBlank);
        Assert.Null(read.GetGlyph('Q'));
        Assert.Same(read.GetGlyph('K'), read.GetGlyph(0x212A));
        Assert.Equal(font.Glyphs[2], read.GetGlyph(0x1F600));
        Assert.Null(read.GetGlyph(1)); // a glyph ID is no character
    }

    [Fact]
    public void Maps_are_independent_and_inverse_belongs_to_one_map()
    {
        TvfFont font = Synthetic.Font();
        font = font.Edit(b =>
        {
            b.SetLegacyMap(Map("atari-screen", TvfInversePolicy.HighBitInverse, (0x21, 1)));
            b.SetLegacyMap(Map("atascii", TvfInversePolicy.None, (0x41, 1), (0xA1, 2)));
        });
        font = TvfFont.Load(font.ToArray());
        (TvfLegacyMap screen, TvfLegacyMap atascii) = (font.LegacyMaps["atari-screen"], font.LegacyMaps["atascii"]);

        Assert.Equal(font.Glyphs[1], font.GetLegacyGlyph(screen.Name, 0x21));
        Assert.Equal(font.Glyphs[1].Inverted(), font.GetLegacyGlyph(screen.Name, 0xA1));
        Assert.Equal(font.Glyphs[2], font.GetLegacyGlyph(atascii.Name, 0xA1));
        Assert.Null(font.GetLegacyGlyph(screen.Name, 0x41));
        Assert.Null(font.GetLegacyGlyph(atascii.Name, 0x21));
        Assert.Null(font.GetGlyph(0x21)); // no map reaches text
    }

    [Fact]
    public void Bad_signature_and_versions_are_named()
    {
        Assert.Contains("signature", Refusal([]));
        Assert.Contains("signature", Refusal("TVF1 is not the magic"u8.ToArray()));
        Assert.Contains("newer", RefusalOf(file => file[4] = 2));
        Assert.Contains("unsupported", RefusalOf(file => file[4] = 0));
        Assert.Contains("header size", RefusalOf(file => file[6] = 52));
    }

    [Fact]
    public void Every_truncation_and_every_addition_is_refused()
    {
        byte[] file = Example().ToArray();
        for (int length = 4; length < file.Length; length++) Assert.Contains("truncated", Refusal(file[..length]));
        Assert.Contains("after its end", Refusal([.. file, 0]));

        byte[] longer = [.. file, 0];
        BinaryPrimitives.WriteInt32LittleEndian(longer.AsSpan(8), longer.Length);
        Assert.Contains("after its last map", Refusal(Sealed(longer)));
    }

    [Fact]
    public void Every_changed_byte_is_noticed()
    {
        byte[] file = Example().ToArray();
        for (int at = 0; at < file.Length; at++)
        {
            byte[] changed = (byte[])file.Clone();
            changed[at] ^= 1;
            Refusal(changed);
        }
    }

    [Theory]
    [InlineData(16, 0, "glyph size")]
    [InlineData(16, 65, "glyph size")]
    [InlineData(18, 0, "glyph size")]
    [InlineData(18, 65, "glyph size")]
    [InlineData(20, 0, "baseline")]
    [InlineData(20, 9, "baseline")]
    [InlineData(22, 1, "reserved")]
    [InlineData(34, 1, "reserved")]
    [InlineData(44, 1, "reserved")]
    [InlineData(32, 17, "too many")]
    public void Header_fields_out_of_range_are_refused(int offset, int value, string expected) =>
        Assert.Contains(expected, RefusalOf(file => BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(offset), (ushort)value)));

    [Theory]
    [InlineData(24, 0u)]
    [InlineData(24, 65536u)]
    [InlineData(24, 65537u)]
    [InlineData(24, 0x80000000u)]
    [InlineData(24, uint.MaxValue)]
    [InlineData(28, 131072u)]
    [InlineData(28, 131073u)]
    [InlineData(28, 0x20000000u)] // times eight is 2^32
    [InlineData(28, uint.MaxValue)]
    [InlineData(36, 0x7FFFFFFFu)]
    [InlineData(36, uint.MaxValue)]
    public void Huge_counts_are_refused_before_anything_is_allocated_for_them(int offset, uint value)
    {
        byte[] file = Example().ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset), value);
        Sealed(file);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Refusal(file);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256 * 1024);
    }

    [Fact]
    public void An_oversized_file_is_refused()
    {
        var file = new byte[TvfFormat.MaxFileBytes + 1];
        "TVF\x1A"u8.CopyTo(file);
        file[4] = 1;
        Assert.Contains("larger", Refusal(file));
    }

    [Fact]
    public void Bad_metadata_is_refused()
    {
        Assert.Contains("UTF-8", RefusalOf(file => file[HeaderSize + 2] = 0xFF));
        Assert.Contains("control", RefusalOf(file => file[HeaderSize + 2] = 0x0A));
        Assert.Contains("does not fit", RefusalOf(file => file[HeaderSize] = 0x40));
    }

    [Fact]
    public void Duplicate_and_unsorted_glyphs_and_padding_ink_are_refused()
    {
        byte[] file = Synthetic.Font(6, 6, 3).ToArray();
        int glyphs = BeforeGlyphs(file), record = 4 + 6;

        byte[] twice = (byte[])file.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(twice.AsSpan(glyphs + record), 0);
        Assert.Contains("twice", Refusal(Sealed(twice)));

        byte[] unsorted = (byte[])file.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(unsorted.AsSpan(glyphs), 5);
        Assert.Contains("not sorted", Refusal(Sealed(unsorted)));

        byte[] padding = (byte[])file.Clone();
        padding[glyphs + 4] |= 1;
        Assert.Contains("padding", Refusal(Sealed(padding)));

        byte[] range = (byte[])file.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(range.AsSpan(glyphs + 2 * record), 0x1000000);
        Assert.Contains("out of range", Refusal(Sealed(range)));
    }

    [Theory]
    [InlineData(0xD800u)]
    [InlineData(0xDFFFu)]
    [InlineData(0x110000u)]
    [InlineData(0xFFFFFFFFu)]
    public void Invalid_Unicode_is_refused(uint scalar) =>
        Assert.Contains("scalar", RefusalOf(file => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x47), scalar)));

    [Fact]
    public void Duplicate_and_dangling_mappings_are_refused()
    {
        TvfFont font = Synthetic.Font();
        font = font.Edit(b =>
        {
            b.MapUnicode('A', 0);
            b.MapUnicode('B', 1);
            b.SetLegacyMap(Map("a", TvfInversePolicy.None, (1, 0), (2, 1)));
            b.SetLegacyMap(new TvfLegacyMap("b"));
        });
        byte[] file = font.ToArray();
        int unicode = BeforeGlyphs(file) + 4 * 12, maps = unicode + 16;

        byte[] scalarTwice = (byte[])file.Clone();
        scalarTwice[unicode + 8] = (byte)'A';
        Assert.Contains("mapped twice", Refusal(Sealed(scalarTwice)));

        byte[] dangling = (byte[])file.Clone();
        dangling[unicode + 4] = 99;
        Assert.Contains("does not exist", Refusal(Sealed(dangling)));

        byte[] codeTwice = (byte[])file.Clone();
        codeTwice[maps + 10] = 1;
        Assert.Contains("twice", Refusal(Sealed(codeTwice)));

        byte[] nameTwice = (byte[])file.Clone();
        nameTwice[^4] = (byte)'a';
        Assert.Contains("occurs twice", Refusal(Sealed(nameTwice)));

        Assert.Contains("inverse policy", RefusalOf(bytes => bytes[0x53] = 2));
        Assert.Contains("may not store", RefusalOf(bytes =>
        {
            bytes[0x53] = 1;
            bytes[0x56] = 0x80;
        }));
    }

    [Fact]
    public void Mutated_files_with_a_right_CRC_are_refused_or_canonical()
    {
        byte[] file = Example().ToArray();
        var random = new Random(84);
        for (int i = 0; i < 20000; i++)
        {
            byte[] changed = (byte[])file.Clone();
            for (int n = random.Next(1, 5); n > 0; n--) changed[random.Next(16, changed.Length)] = (byte)random.Next(256);
            Sealed(changed);
            try { Assert.Equal(changed, TvfFont.Load(changed).ToArray()); }
            catch (TvfException) { }
        }
    }

    [Fact]
    public void The_writer_refuses_what_the_reader_would()
    {
        TvfFont font = Example();
        Assert.Contains("scalar", Refused(b => b.MapUnicode(0xD800, 7)));
        Assert.Contains("does not exist", Refused(b => b.MapUnicode('x', 8)));
        Assert.Contains("not 8x8", Refused(b => b.SetGlyph(1, TvfGlyph.Blank(9, 8))));
        Assert.Contains("empty", Refused(b => b.Metadata = new TvfMetadata("")));
        Assert.Contains("byte order mark", Refused(b => b.Metadata = new TvfMetadata("\uFEFFBox")));
        Assert.Contains("map name", Refused(b => b.SetLegacyMap(new TvfLegacyMap("No Good"))));
        Assert.Contains("baseline", Refused(b => b.Baseline = 9));

        string Refused(Action<TvfFontBuilder> change) => Assert.Throws<TvfException>(() => font.Edit(change)).Message;
    }
}
