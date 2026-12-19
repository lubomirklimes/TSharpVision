using System.Buffers.Binary;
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
        var font = new TvfFont { Width = 8, Height = 8, Baseline = 7, Metadata = new TvfMetadata("Box") };
        TvfLegacyMap raw = TvfLegacyMap.Empty("raw");
        return font with
        {
            Glyphs = font.Glyphs.Add(7, TvfGlyph.FromRows(8, 8, [0xFF, 0x81, 0x81, 0x81, 0x81, 0x81, 0x81, 0xFF])),
            Unicode = font.Unicode.Add(0x25A1, 7),
            Maps = font.Maps.Add("raw", raw with { Entries = raw.Entries.Add(1, 7) }),
        };
    }

    private static int BeforeGlyphs(byte[] file) =>
        TvfFormat.HeaderSize + BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(36));

    private static byte[] Sealed(byte[] file)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(TvfFormat.CrcOffset), TvfFormat.Crc(file));
        return file;
    }

    private static string Refusal(byte[] file) => Assert.Throws<TvfException>(() => TvfReader.Read(file)).Message;

    private static string RefusalOf(Action<byte[]> change)
    {
        byte[] file = TvfWriter.Write(Example());
        change(file);
        return Refusal(Sealed(file));
    }

    [Fact]
    public void The_documented_example_is_the_encoding()
    {
        byte[] written = TvfWriter.Write(Example());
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
        byte[] first = TvfWriter.Write(font);
        TvfFont read = TvfReader.Read(first);

        Assert.Equal((width, height, font.Baseline, count), (read.Width, read.Height, read.Baseline, read.Glyphs.Count));
        Assert.All(font.Glyphs, g => Assert.Equal(g.Value.Rows.ToArray(), read.Glyphs[g.Key].Rows.ToArray()));
        Assert.Equal(first, TvfWriter.Write(read));
    }

    [Fact]
    public void Save_load_save_is_identical_with_everything_in_the_font()
    {
        TvfFont font = Synthetic.Font(count: 5);
        TvfGlyph blank = TvfGlyph.Blank(8, 8);
        font = font with
        {
            SourceWidth = 6, SourceHeight = 6,
            Metadata = new TvfMetadata("Písmo 字", "first line\nsecond line", "made here", "nobody"),
            Glyphs = font.Glyphs.Add(1000, blank).Add(TvfFormat.MaxGlyphId, blank),
            Unicode = font.Unicode.Add(0, 1).Add('A', 2).Add(0x391, 2).Add(0x1F600, 3).Add(0x10FFFF, TvfFormat.MaxGlyphId),
        };
        TvfLegacyMap screen = TvfLegacyMap.Empty("atari-screen", TvfInversePolicy.HighBitInverse);
        TvfLegacyMap cp437 = TvfLegacyMap.Empty("cp437");
        font = font with
        {
            Maps = font.Maps
                .Add(screen.Name, screen with { Entries = screen.Entries.Add(0, 0).Add(127, 1) })
                .Add(cp437.Name, cp437 with { Entries = cp437.Entries.Add(255, 4) })
                .Add("atascii", TvfLegacyMap.Empty("atascii")),
        };

        byte[] first = TvfWriter.Write(font);
        TvfFont read = TvfReader.Read(first);

        Assert.Equal(first, TvfWriter.Write(read));
        Assert.Equal(font.Metadata, read.Metadata);
        Assert.Equal((6, 6), (read.SourceWidth, read.SourceHeight));
        Assert.Equal(font.Unicode, read.Unicode);
        Assert.Equal(["atari-screen", "atascii", "cp437"], read.Maps.Keys);
        Assert.Equal(TvfInversePolicy.HighBitInverse, read.Maps["atari-screen"].Policy);
        Assert.Equal(4, read.Maps["cp437"].Entries[255]);
    }

    [Fact]
    public void The_encoding_does_not_depend_on_the_order_of_building()
    {
        TvfFont font = Synthetic.Font(count: 8);
        TvfFont forwards = font, backwards = font;
        for (int i = 0; i < 8; i++)
        {
            forwards = forwards with { Unicode = forwards.Unicode.Add('a' + i, i) };
            backwards = backwards with { Unicode = backwards.Unicode.Add('a' + 7 - i, 7 - i) };
        }
        Assert.Equal(TvfWriter.Write(forwards), TvfWriter.Write(backwards));
    }

    [Fact]
    public void Unmapped_and_blank_are_different_and_aliases_share_a_glyph()
    {
        TvfFont font = Synthetic.Font();
        font = font with { Glyphs = font.Glyphs.Add(9, TvfGlyph.Blank(8, 8)) };
        font = font with { Unicode = font.Unicode.Add(' ', 9).Add('K', 1).Add(0x212A, 1).Add(0x1F600, 2) };
        TvfFont read = TvfReader.Read(TvfWriter.Write(font));

        Assert.True(read.GlyphForScalar(' ')!.IsBlank);
        Assert.Null(read.GlyphForScalar('Q'));
        Assert.Same(read.GlyphForScalar('K'), read.GlyphForScalar(0x212A));
        Assert.Equal(font.Glyphs[2], read.GlyphForScalar(0x1F600));
        Assert.Null(read.GlyphForScalar(1)); // a glyph ID is no character
    }

    [Fact]
    public void Maps_are_independent_and_inverse_belongs_to_one_map()
    {
        TvfFont font = Synthetic.Font();
        TvfLegacyMap screen = TvfLegacyMap.Empty("atari-screen", TvfInversePolicy.HighBitInverse);
        TvfLegacyMap atascii = TvfLegacyMap.Empty("atascii");
        screen = screen with { Entries = screen.Entries.Add(0x21, 1) };
        atascii = atascii with { Entries = atascii.Entries.Add(0x41, 1).Add(0xA1, 2) };
        font = TvfReader.Read(TvfWriter.Write(font with { Maps = font.Maps.Add(screen.Name, screen).Add(atascii.Name, atascii) }));
        (screen, atascii) = (font.Maps["atari-screen"], font.Maps["atascii"]);

        Assert.Equal(font.Glyphs[1], font.GlyphForCode(screen, 0x21));
        Assert.Equal(font.Glyphs[1].Inverted(), font.GlyphForCode(screen, 0xA1));
        Assert.Equal(font.Glyphs[2], font.GlyphForCode(atascii, 0xA1));
        Assert.Null(font.GlyphForCode(screen, 0x41));
        Assert.Null(font.GlyphForCode(atascii, 0x21));
        Assert.Null(font.GlyphForScalar(0x21)); // no map reaches text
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
        byte[] file = TvfWriter.Write(Example());
        for (int length = 4; length < file.Length; length++) Assert.Contains("truncated", Refusal(file[..length]));
        Assert.Contains("after its end", Refusal([.. file, 0]));

        byte[] longer = [.. file, 0];
        BinaryPrimitives.WriteInt32LittleEndian(longer.AsSpan(8), longer.Length);
        Assert.Contains("after its last map", Refusal(Sealed(longer)));
    }

    [Fact]
    public void Every_changed_byte_is_noticed()
    {
        byte[] file = TvfWriter.Write(Example());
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
        byte[] file = TvfWriter.Write(Example());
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
        TvfFormat.Magic.CopyTo(file);
        file[4] = 1;
        Assert.Contains("larger", Refusal(file));
    }

    [Fact]
    public void Bad_metadata_is_refused()
    {
        Assert.Contains("UTF-8", RefusalOf(file => file[TvfFormat.HeaderSize + 2] = 0xFF));
        Assert.Contains("control", RefusalOf(file => file[TvfFormat.HeaderSize + 2] = 0x0A));
        Assert.Contains("does not fit", RefusalOf(file => file[TvfFormat.HeaderSize] = 0x40));
    }

    [Fact]
    public void Duplicate_and_unsorted_glyphs_and_padding_ink_are_refused()
    {
        byte[] file = TvfWriter.Write(Synthetic.Font(6, 6, 3));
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
        TvfLegacyMap a = TvfLegacyMap.Empty("a"), b = TvfLegacyMap.Empty("b");
        font = font with
        {
            Unicode = font.Unicode.Add('A', 0).Add('B', 1),
            Maps = font.Maps.Add("a", a with { Entries = a.Entries.Add(1, 0).Add(2, 1) }).Add("b", b),
        };
        byte[] file = TvfWriter.Write(font);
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
        byte[] file = TvfWriter.Write(Example());
        var random = new Random(84);
        for (int i = 0; i < 20000; i++)
        {
            byte[] changed = (byte[])file.Clone();
            for (int n = random.Next(1, 5); n > 0; n--) changed[random.Next(16, changed.Length)] = (byte)random.Next(256);
            Sealed(changed);
            try { Assert.Equal(changed, TvfWriter.Write(TvfReader.Read(changed))); }
            catch (TvfException) { }
        }
    }

    [Fact]
    public void The_writer_refuses_what_the_reader_would()
    {
        TvfFont font = Example();
        Assert.Contains("scalar", TvfWriter.Validate(font with { Unicode = font.Unicode.Add(0xD800, 7) }));
        Assert.Contains("does not exist", TvfWriter.Validate(font with { Unicode = font.Unicode.Add('x', 8) }));
        Assert.Contains("not 9x8", TvfWriter.Validate(font with { Width = 9 }));
        Assert.Contains("empty", TvfWriter.Validate(font with { Metadata = new TvfMetadata("") }));
        Assert.Contains("byte order mark", TvfWriter.Validate(font with { Metadata = new TvfMetadata("\uFEFFBox") }));
        Assert.Contains("map name", TvfWriter.Validate(font with { Maps = font.Maps.Add("No Good", TvfLegacyMap.Empty("No Good")) }));
        Assert.Throws<TvfException>(() => TvfWriter.Write(font with { Baseline = 9 }));
    }
}
