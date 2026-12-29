using System.Buffers.Binary;
using TSharpVision.Tests.Infrastructure;
using TSharpVision.Tvf;
using Xunit;

namespace TSharpVision.Tests.Graphics;

/// <summary>
/// The public TVF types as a program outside the repository uses them. TvfFormatTests of the Font Designer checks the
/// format itself byte for byte. All fonts here are synthetic.
/// </summary>
public sealed class TvfFontTests
{
    // docs/tvf-format.md, "Example": written down, not made by this library.
    private static readonly byte[] DocumentedFile = Convert.FromHexString(
        "5456461A010030005B0000002E42F9EB08000800070000000100000001000000010000000B000000000000000000000" +
        "00300426F7800000000000007000000FF818181818181FFA125000007000000037261770001000107000000");

    private static readonly TvfGlyph Box = TvfGlyph.FromRows(8, 8, [0xFF, 0x81, 0x81, 0x81, 0x81, 0x81, 0x81, 0xFF]);

    private static TvfFontBuilder Builder(int width = 8, int height = 8, int baseline = 7) =>
        new(width, height, baseline, new TvfMetadata("Box"));

    private static string Refused(Action action) => Assert.Throws<TvfException>(action).Message;

    [Fact]
    public void An_existing_file_is_read_and_the_same_font_gives_the_same_file()
    {
        TvfFont font = TvfFont.Load(DocumentedFile);

        Assert.Equal((8, 8, 7), (font.Width, font.Height, font.Baseline));
        Assert.Equal(new TvfMetadata("Box"), font.Metadata);
        Assert.Equal((0, 0), (font.SourceWidth, font.SourceHeight));
        Assert.Equal([7], font.Glyphs.Keys);
        Assert.Equal(Box, font.GetGlyph('\u25A1'));
        Assert.Equal(Box, font.GetLegacyGlyph("raw", 1));

        TvfFontBuilder builder = Builder();
        builder.SetGlyph(7, Box);
        builder.MapUnicode('\u25A1', 7);
        builder.SetLegacyMap(new TvfLegacyMap("raw", entries: [new(1, 7)]));
        Assert.Equal(DocumentedFile, builder.Build().ToArray());
        Assert.Equal(DocumentedFile, font.ToArray());
        Assert.Equal(DocumentedFile, font.ToBuilder().Build().ToArray());
    }

    [Fact]
    public void Path_stream_and_bytes_give_the_same_font()
    {
        using var folder = new TempDirectory();
        string path = Path.Combine(folder.Path, "font.tvf");
        TvfFont font = TvfFont.Load(DocumentedFile);

        File.WriteAllBytes(path, new byte[500]); // a longer file is replaced as a whole
        font.Save(path);
        Assert.Equal(DocumentedFile, File.ReadAllBytes(path));
        Assert.Equal(DocumentedFile, TvfFont.Load(path).ToArray());

        var stream = new MemoryStream();
        stream.WriteByte(1);
        font.Save(stream);
        stream.Position = 1; // from where the stream is
        Assert.Equal(DocumentedFile, TvfFont.Load(stream).ToArray());
        Assert.True(stream.CanRead);

        using var slow = new Drip(DocumentedFile);
        Assert.Equal(DocumentedFile, TvfFont.Load(slow).ToArray());

        Assert.Throws<FileNotFoundException>(() => TvfFont.Load(Path.Combine(folder.Path, "missing.tvf")));
        Assert.Throws<ArgumentNullException>(() => TvfFont.Load((Stream)null!));
        Assert.Throws<ArgumentNullException>(() => font.Save((Stream)null!));
    }

    [Fact]
    public void A_stream_is_read_to_the_limit_of_the_format_only()
    {
        var endless = new Drip(null);
        Assert.Contains("larger", Refused(() => TvfFont.Load(endless)));
        Assert.InRange(endless.Given, TvfFormat.MaxFileBytes, TvfFormat.MaxFileBytes + 64 * 1024);

        using var folder = new TempDirectory();
        string path = Path.Combine(folder.Path, "large.tvf");
        using (FileStream file = File.Create(path)) file.SetLength(TvfFormat.MaxFileBytes + 1);
        Assert.Contains("larger", Refused(() => TvfFont.Load(path)));
    }

    [Fact]
    public void Damaged_and_foreign_input_is_refused()
    {
        Assert.Contains("signature", Refused(() => TvfFont.Load(ReadOnlySpan<byte>.Empty)));
        for (int length = 4; length < DocumentedFile.Length; length++) Refused(() => TvfFont.Load(DocumentedFile.AsSpan(0, length)));
        for (int at = 0; at < DocumentedFile.Length; at++)
        {
            byte[] changed = [.. DocumentedFile];
            changed[at] ^= 0x10;
            Refused(() => TvfFont.Load(changed));
        }
        byte[] newer = [.. DocumentedFile];
        newer[4] = 2;
        Assert.Contains("newer", Refused(() => TvfFont.Load(newer)));
        Assert.True(TvfFormat.HasSignature(newer));
        Assert.False(TvfFormat.HasSignature("TVF"u8));

        byte[] hungry = [.. DocumentedFile];
        BinaryPrimitives.WriteUInt32LittleEndian(hungry.AsSpan(24), 65536);
        BinaryPrimitives.WriteUInt32LittleEndian(hungry.AsSpan(12), TvfFormat.Crc(hungry)); // so the count is what is wrong
        long before = GC.GetAllocatedBytesForCurrentThread();
        string reason = Refused(() => TvfFont.Load(hungry));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256 * 1024);
        Assert.DoesNotContain("CRC", reason);
    }

    [Fact]
    public void Blank_is_drawn_and_missing_is_null()
    {
        TvfFontBuilder builder = Builder();
        int box = builder.AddGlyph(Box), blank = builder.AddGlyph(TvfGlyph.Blank(8, 8));
        builder.MapUnicode('K', box);
        builder.MapUnicode(0x212A, box); // the Kelvin sign, an alias
        builder.MapUnicode(0x1F600, box);
        builder.MapUnicode(' ', blank);
        TvfFont font = TvfFont.Load(builder.Build().ToArray());

        Assert.True(font.GetGlyph(' ')!.IsBlank);
        Assert.False(font.GetGlyph('K')!.IsBlank);
        Assert.Same(font.GetGlyph('K'), font.GetGlyph(0x212A));
        Assert.Equal(Box, font.GetGlyph(0x1F600));
        Assert.Null(font.GetGlyph('X'));
        Assert.Null(font.GetGlyph(0)); // a glyph ID is no character
        Assert.Null(font.GetGlyph(-1));
        Assert.Null(font.GetGlyph(int.MaxValue));
    }

    [Fact]
    public void A_legacy_map_has_its_own_codes_and_its_own_inverse()
    {
        TvfFontBuilder builder = Builder();
        int box = builder.AddGlyph(Box);
        builder.SetLegacyMap(new TvfLegacyMap("screen", TvfInversePolicy.HighBitInverse, [new(5, box)]));
        builder.SetLegacyMap(new TvfLegacyMap("bytes", entries: [new(0x85, box)]));
        TvfFont font = TvfFont.Load(builder.Build().ToArray());

        Assert.Equal(["bytes", "screen"], font.LegacyMaps.Keys);
        Assert.Equal(TvfInversePolicy.HighBitInverse, font.LegacyMaps["screen"].InversePolicy);
        Assert.Equal(Box, font.GetLegacyGlyph("screen", 5));
        Assert.Equal(Box.Inverted(), font.GetLegacyGlyph("screen", 0x85));
        Assert.Equal(Box, font.GetLegacyGlyph("bytes", 0x85));
        Assert.Null(font.GetLegacyGlyph("bytes", 5));
        Assert.Null(font.GetLegacyGlyph("screen", 0x105));
        Assert.True(font.LegacyMaps["screen"].TryResolve(0x85, out int id, out bool inverse));
        Assert.Equal((box, true), (id, inverse));
        Assert.Null(font.GetGlyph(5));
    }

    [Fact]
    public void Metadata_and_source_size_are_kept()
    {
        TvfFontBuilder builder = Builder(5, 9, 6);
        builder.AddGlyph(TvfGlyph.Create(5, 9, (x, y) => x == 4 && y == 8));
        builder.Metadata = new TvfMetadata("Písmo 字", "one\ntwo", "drawn", "nobody");
        builder.SetSourceSize(320, 200);
        TvfFont font = TvfFont.Load(builder.Build().ToArray());

        Assert.Equal((5, 9, 6), (font.Width, font.Height, font.Baseline));
        Assert.Equal(new TvfMetadata("Písmo 字", "one\ntwo", "drawn", "nobody"), font.Metadata);
        Assert.Equal((320, 200), (font.SourceWidth, font.SourceHeight));
        Assert.True(font.Glyphs[0][4, 8]);
        Assert.False(font.Glyphs[0][3, 8]);
    }

    [Theory]
    [InlineData(0, 8, 1)]
    [InlineData(65, 8, 1)]
    [InlineData(8, 0, 0)]
    [InlineData(8, 65, 1)]
    [InlineData(8, 8, 0)]
    [InlineData(8, 8, 9)]
    public void A_cell_outside_the_format_is_refused(int width, int height, int baseline) =>
        Refused(() => Builder(width, height, baseline));

    [Fact]
    public void A_malformed_bitmap_is_refused()
    {
        Assert.Throws<ArgumentException>(() => TvfGlyph.FromRows(8, 8, new byte[7]));
        Assert.Throws<ArgumentException>(() => TvfGlyph.FromRows(8, 8, new byte[9]));
        Assert.Throws<ArgumentException>(() => TvfGlyph.FromRows(6, 1, [0b1111_1110])); // ink in the unused bits
        Assert.Throws<ArgumentOutOfRangeException>(() => TvfGlyph.Blank(0, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => TvfGlyph.Blank(8, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TvfGlyph.Blank(int.MaxValue, int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => TvfGlyph.GetRowBytes(-1));
        Assert.Equal([0, 1, 1, 2, 268435456], new[] { 0, 1, 8, 9, int.MaxValue }.Select(TvfGlyph.GetRowBytes));
        Assert.Throws<ArgumentNullException>(() => TvfGlyph.Create(8, 8, null!));
        Assert.Contains("not 8x8", Refused(() => Builder().AddGlyph(TvfGlyph.Blank(8, 9))));
    }

    [Fact]
    public void A_glyph_does_not_change_with_its_source_or_its_copies()
    {
        byte[] rows = [0x80, 0x01];
        TvfGlyph glyph = TvfGlyph.FromRows(8, 2, rows);
        rows[0] = 0;
        Assert.True(glyph[0, 0]);
        TvfGlyph other = glyph.WithPixel(1, 0, true);
        Assert.False(glyph[1, 0]);
        Assert.True(other[1, 0]);
        Assert.Equal(glyph, other.WithPixel(1, 0, false));
        Assert.Equal(glyph.GetHashCode(), other.WithPixel(1, 0, false).GetHashCode());
        Assert.Equal(glyph, glyph.Inverted().Inverted());
        Assert.False(glyph[-1, 0] || glyph[8, 0] || glyph[0, 2]);
    }

    [Fact]
    public void Wrong_mappings_are_refused_and_leave_the_builder_as_it_was()
    {
        TvfFontBuilder builder = Builder();
        int box = builder.AddGlyph(Box);
        builder.MapUnicode('A', box);
        byte[] before = builder.Build().ToArray();

        Assert.Contains("scalar", Refused(() => builder.MapUnicode(0xD800, box)));
        Assert.Contains("scalar", Refused(() => builder.MapUnicode(0x110000, box)));
        Assert.Contains("scalar", Refused(() => builder.MapUnicode(-1, box)));
        Assert.Contains("does not exist", Refused(() => builder.MapUnicode('A', 9)));
        Assert.Contains("does not exist", Refused(() => builder.SetLegacyMap(new TvfLegacyMap("raw", entries: [new(0, 9)]))));
        Assert.Contains("out of range", Refused(() => builder.SetGlyph(TvfFormat.MaxGlyphId + 1, Box)));
        Assert.Contains("baseline", Refused(() => builder.Baseline = 9));
        TvfFontBuilder last = Builder();
        last.SetGlyph(TvfFormat.MaxGlyphId, Box);
        Assert.Contains("is free", Refused(() => last.AddGlyph(Box)));
        Assert.Contains("empty", Refused(() => builder.Metadata = new TvfMetadata("")));
        Refused(() => builder.SetSourceSize(-1, 0));

        Assert.Contains("map name", Refused(() => new TvfLegacyMap("Not Valid")));
        Assert.Contains("cannot store", Refused(() => new TvfLegacyMap("a", TvfInversePolicy.HighBitInverse, [new(128, 0)])));
        Assert.Contains("cannot store", Refused(() => new TvfLegacyMap("a", entries: [new(256, 0)])));
        Assert.Contains("twice", Refused(() => new TvfLegacyMap("a", entries: [new(1, 0), new(1, 1)])));

        Assert.Equal(before, builder.Build().ToArray());
    }

    [Fact]
    public void Removing_a_glyph_removes_what_names_it_and_built_fonts_stay()
    {
        TvfFontBuilder builder = Builder();
        int box = builder.AddGlyph(Box), blank = builder.AddGlyph(TvfGlyph.Blank(8, 8));
        builder.MapUnicode('A', box);
        builder.MapUnicode(' ', blank);
        builder.SetLegacyMap(new TvfLegacyMap("raw", entries: [new(0, box), new(1, blank)]));
        TvfFont whole = builder.Build();

        Assert.True(builder.RemoveGlyph(blank));
        Assert.False(builder.RemoveGlyph(blank));
        TvfFont part = builder.Build();
        Assert.Equal(['A'], part.Unicode.Keys.Select(scalar => (char)scalar));
        Assert.Equal([0], part.LegacyMaps["raw"].Entries.Keys);
        Assert.Equal(2, whole.Glyphs.Count);
        Assert.True(whole.GetGlyph(' ')!.IsBlank);

        Assert.Equal(blank, builder.AddGlyph(Box)); // the ID after the largest
        Assert.True(builder.UnmapUnicode('A'));
        Assert.True(builder.RemoveLegacyMap("raw"));
        Assert.Contains("glyph count", Refused(() => Builder().Build()));
    }

    [Fact]
    public void The_limits_of_the_format_hold()
    {
        TvfFontBuilder builder = Builder(1, 1, 1);
        TvfGlyph dot = TvfGlyph.Create(1, 1, (_, _) => true);
        for (int i = 0; i < TvfFormat.MaxGlyphs; i++) builder.AddGlyph(dot);
        Assert.Contains("at most 65536 glyphs", Refused(() => builder.AddGlyph(dot)));
        for (int i = 0; i < TvfFormat.MaxLegacyMaps; i++) builder.SetLegacyMap(new TvfLegacyMap($"map-{i}"));
        Assert.Contains("at most 16", Refused(() => builder.SetLegacyMap(new TvfLegacyMap("one-more"))));
        int mapped = 0;
        for (int scalar = 0x10000; mapped < TvfFormat.MaxUnicodeEntries; scalar++, mapped++) builder.MapUnicode(scalar, 0);
        Assert.Contains("too many", Refused(() => builder.MapUnicode('A', 0)));
        byte[] file = builder.Build().ToArray();
        Assert.Equal(file, TvfFont.Load(file).ToArray());

        TvfFontBuilder large = Builder(64, 64, 64);
        TvfGlyph blank = TvfGlyph.Blank(64, 64);
        for (int i = 0; i < 40000; i++) large.AddGlyph(blank);
        Assert.Contains("limit", Refused(() => large.Build()));
    }

    // Gives a few bytes at a time and cannot seek; without data it never ends.
    private sealed class Drip(byte[]? data) : Stream
    {
        public long Given { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (data == null)
            {
                "TVF\x1A"u8.CopyTo(buffer.AsSpan(offset));
                Given += count;
                return count;
            }
            int now = (int)Math.Min(Math.Min(count, 7), data.Length - Given);
            data.AsSpan((int)Given, now).CopyTo(buffer.AsSpan(offset));
            Given += now;
            return now;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
