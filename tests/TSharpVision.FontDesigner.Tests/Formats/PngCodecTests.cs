using System.Buffers.Binary;
using System.IO.Compression;
using TSharpVision.FontDesigner.Formats;

namespace TSharpVision.FontDesigner.Tests.Formats;

public sealed class PngCodecTests
{
    private static uint[] Pixels(int count, bool alpha, int seed = 3)
    {
        var random = new Random(seed);
        var pixels = new uint[count];
        for (int i = 0; i < count; i++)
        {
            uint p = (uint)random.Next() ^ (uint)random.Next() << 16;
            pixels[i] = alpha ? p : p | 0xFF000000u;
        }
        return pixels;
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(17, 5, false)]
    [InlineData(17, 5, true)]
    [InlineData(300, 7, true)]
    public void EncodeDecodeRoundTrip(int width, int height, bool alpha)
    {
        uint[] pixels = Pixels(width * height, alpha);
        byte[] png = PngCodec.Encode(width, height, pixels, alpha);
        PngImage image = PngCodec.Decode(png);
        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        Assert.Equal(pixels, image.Argb);
        Assert.Equal(alpha ? 6 : 2, png[8 + 8 + 9]); // IHDR color type
    }

    [Fact]
    public void EncodeIsDeterministicAndHasOnlyCriticalChunks()
    {
        uint[] pixels = Pixels(64 * 64, true);
        byte[] a = PngCodec.Encode(64, 64, pixels, true), b = PngCodec.Encode(64, 64, pixels, true);
        Assert.Equal(a, b);
        var types = new List<string>();
        for (int pos = 8; pos < a.Length;)
        {
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(a.AsSpan(pos));
            types.Add(System.Text.Encoding.ASCII.GetString(a, pos + 4, 4));
            pos += 12 + length;
        }
        Assert.Equal("IHDR", types[0]);
        Assert.Equal("IEND", types[^1]);
        Assert.All(types, t => Assert.Contains(t, new[] { "IHDR", "IDAT", "IEND" }));
    }

    [Fact]
    public void DecodesOneBitGrey()
    {
        // 10 pixels: 1011001110 then 0000000001
        byte[] png = PngBuilder.Png(PngBuilder.Ihdr(10, 2, 1, 0), PngBuilder.Unfiltered([0b1011_0011, 0b1000_0000], [0, 0b0100_0000]));
        PngImage image = PngCodec.Decode(png);
        string bits = string.Concat(image.Argb.Select(p => p == 0xFFFFFFFFu ? '1' : p == 0xFF000000u ? '0' : '?'));
        Assert.Equal("1011001110" + "0000000001", bits);
    }

    [Fact]
    public void DecodesFourBitGreyWithTransparentKey()
    {
        byte[] trns = [0, 5];
        byte[] png = PngBuilder.Png(PngBuilder.Ihdr(3, 1, 4, 0), PngBuilder.Unfiltered([0xF5, 0x00]), PngBuilder.Chunk("tRNS", trns));
        PngImage image = PngCodec.Decode(png);
        Assert.Equal([0xFFFFFFFFu, 0x00555555u, 0xFF000000u], image.Argb);
    }

    [Fact]
    public void DecodesTwoBitPaletteWithTransparency()
    {
        byte[] palette = [0x10, 0x20, 0x30, 0xAA, 0xBB, 0xCC, 0xFF, 0x00, 0x00];
        byte[] trns = [0x00, 0x80];
        // indices 0 1 2 1 2 0 -> 00 01 10 01 | 10 00 xx xx
        byte[] png = PngBuilder.Png(PngBuilder.Ihdr(6, 1, 2, 3), PngBuilder.Unfiltered([0b00_01_10_01, 0b10_00_00_00]),
            PngBuilder.Chunk("PLTE", palette), PngBuilder.Chunk("tRNS", trns));
        PngImage image = PngCodec.Decode(png);
        Assert.Equal([0x00102030u, 0x80AABBCCu, 0xFFFF0000u, 0x80AABBCCu, 0xFFFF0000u, 0x00102030u], image.Argb);
    }

    [Fact]
    public void RefusesPaletteIndexBeyondPalette()
    {
        byte[] png = PngBuilder.Png(PngBuilder.Ihdr(1, 1, 8, 3), PngBuilder.Unfiltered([3]), PngBuilder.Chunk("PLTE", [1, 2, 3]));
        Assert.Contains("palette", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png)).Message);
    }

    [Fact]
    public void DecodesGreyAlphaAndSixteenBitColor()
    {
        byte[] greyAlpha = PngBuilder.Png(PngBuilder.Ihdr(2, 1, 8, 4), PngBuilder.Unfiltered([0x40, 0x80, 0xFF, 0x00]));
        Assert.Equal([0x80404040u, 0x00FFFFFFu], PngCodec.Decode(greyAlpha).Argb);

        byte[] rgb16 = PngBuilder.Png(PngBuilder.Ihdr(1, 1, 16, 2), PngBuilder.Unfiltered([0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC]));
        Assert.Equal([0xFF12569Au], PngCodec.Decode(rgb16).Argb);

        byte[] rgba16 = PngBuilder.Png(PngBuilder.Ihdr(1, 1, 16, 6), PngBuilder.Unfiltered([1, 0, 2, 0, 3, 0, 0x7F, 0xFF]));
        Assert.Equal([0x7F010203u], PngCodec.Decode(rgba16).Argb);

        byte[] grey16 = PngBuilder.Png(PngBuilder.Ihdr(1, 1, 16, 0), PngBuilder.Unfiltered([0xAB, 0xCD]));
        Assert.Equal([0xFFABABABu], PngCodec.Decode(grey16).Argb);

        byte[] trns = [0, 1, 0, 2, 0, 3];
        byte[] rgbKey = PngBuilder.Png(PngBuilder.Ihdr(2, 1, 8, 2), PngBuilder.Unfiltered([1, 2, 3, 1, 2, 4]), PngBuilder.Chunk("tRNS", trns));
        Assert.Equal([0x00010203u, 0xFF010204u], PngCodec.Decode(rgbKey).Argb);
    }

    [Fact]
    public void DecodesEveryFilterType()
    {
        var random = new Random(5);
        byte[][] rows = [.. Enumerable.Range(0, 5).Select(_ => { var r = new byte[4 * 3]; random.NextBytes(r); return r; })];
        byte[] png = PngBuilder.Png(PngBuilder.Ihdr(4, 5, 8, 2), PngBuilder.Filtered(rows, [0, 1, 2, 3, 4], 3));
        PngImage image = PngCodec.Decode(png);
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 4; x++)
                Assert.Equal(0xFF000000u | (uint)rows[y][x * 3] << 16 | (uint)rows[y][x * 3 + 1] << 8 | rows[y][x * 3 + 2], image.Argb[y * 4 + x]);
    }

    [Fact]
    public void SkipsUnknownAncillaryChunksAndRefusesUnknownCriticalOnes()
    {
        byte[] rows = PngBuilder.Unfiltered([0xFF]);
        Assert.Equal([0xFFFFFFFFu], PngCodec.Decode(PngBuilder.Png(PngBuilder.Ihdr(1, 1, 8, 0), rows, PngBuilder.Chunk("tEXt", "a\0b"u8))).Argb);
        var ex = Assert.Throws<ConversionRefusedException>(() =>
            PngCodec.Decode(PngBuilder.Png(PngBuilder.Ihdr(1, 1, 8, 0), rows, PngBuilder.Chunk("ABCD", [1]))));
        Assert.Contains("critical", ex.Message);
    }

    [Fact]
    public void RefusesCrcMismatch()
    {
        byte[] png = PngCodec.Encode(4, 4, Pixels(16, false), false);
        png[8 + 25 + 9] ^= 0x01; // a byte inside the IDAT data
        Assert.Contains("CRC", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png)).Message);
    }

    [Fact]
    public void RefusesTruncatedFiles()
    {
        byte[] png = PngCodec.Encode(8, 8, Pixels(64, false), false);
        Assert.Contains("truncated", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png.AsSpan(0, png.Length / 2))).Message);
        Assert.Contains("IEND", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png.AsSpan(0, png.Length - 12))).Message);
        Assert.Contains("signature", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode("GIF89a.."u8)).Message);
    }

    [Fact]
    public void RefusesInterlacedImages()
    {
        byte[] png = PngBuilder.Png(PngBuilder.Ihdr(1, 1, 8, 0, interlace: 1), PngBuilder.Unfiltered([0]));
        Assert.Contains("interlac", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png)).Message);
    }

    [Theory]
    [InlineData(20000, 1)]
    [InlineData(1, 16385)]
    [InlineData(16384, 16384)] // 256 Mi pixels
    [InlineData(0, 5)]
    public void RefusesOversizeDimensionsBeforeAllocating(int width, int height)
    {
        // No image data at all: the header alone has to be refused.
        byte[] png = [.. PngBuilder.Signature, .. PngBuilder.Ihdr(width, height, 8, 6), .. PngBuilder.Chunk("IEND", [])];
        Assert.Contains("PNG:", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png)).Message);
        Assert.Throws<ConversionRefusedException>(() => PngCodec.Encode(width, height, [], false));
    }

    [Fact]
    public void RefusesExtraOrMissingInflatedData()
    {
        byte[] extra = PngBuilder.Png(PngBuilder.Ihdr(2, 1, 8, 0), [0, 1, 2, 3, 4, 5, 6]);
        Assert.Contains("longer", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(extra)).Message);
        byte[] missing = PngBuilder.Png(PngBuilder.Ihdr(2, 2, 8, 0), [0, 1, 2]);
        Assert.Contains("truncated", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(missing)).Message);
        byte[] badFilter = PngBuilder.Png(PngBuilder.Ihdr(1, 1, 8, 0), [9, 0]);
        Assert.Contains("filter", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(badFilter)).Message);
    }

    [Fact]
    public void RefusesInvalidDepthAndMissingData()
    {
        Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(PngBuilder.Png(PngBuilder.Ihdr(1, 1, 4, 2), [0, 0])));
        byte[] noData = [.. PngBuilder.Signature, .. PngBuilder.Ihdr(1, 1, 8, 0), .. PngBuilder.Chunk("IEND", [])];
        Assert.Contains("IDAT", Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(noData)).Message);
    }

    // R1f.2 resource safety

    private const long Budget = 8L * 1024 * 1024; // far below any image-sized buffer in these tests

    private static (ConversionRefusedException Error, long Allocated) Refused(byte[] png)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<ConversionRefusedException>(() => PngCodec.Decode(png));
        return (error, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static byte[] Zeros(long count)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var block = new byte[1024 * 1024];
            for (long left = count; left > 0; left -= block.Length) zlib.Write(block, 0, (int)Math.Min(block.Length, left));
        }
        return packed.ToArray();
    }

    private static byte[] WithData(byte[] ihdr, byte[] compressed) =>
        [.. PngBuilder.Signature, .. ihdr, .. PngBuilder.Chunk("IDAT", compressed), .. PngBuilder.Chunk("IEND", [])];

    [Fact]
    public void A_huge_header_over_a_tiny_stream_is_refused_before_allocating()
    {
        // 8192x8192 RGBA is within the pixel limit (256 MiB of pixels, 256 MiB of data), but 20 bytes cannot hold it.
        byte[] png = WithData(PngBuilder.Ihdr(8192, 8192, 8, 6), PngBuilder.Zlib([0, 1, 2, 3, 4, 5]));
        (ConversionRefusedException error, long allocated) = Refused(png);
        Assert.Contains("truncated", error.Message);
        Assert.Contains("compressed bytes", error.Message);
        Assert.True(allocated < Budget, $"{allocated} bytes allocated");
    }

    [Fact]
    public void A_zlib_bomb_stops_at_the_expected_size_without_allocating_the_image()
    {
        // 2048x2048 RGBA needs 16 MiB + 2048 bytes; the stream inflates to 48 MiB of zeros (about 48 KiB compressed).
        byte[] png = WithData(PngBuilder.Ihdr(2048, 2048, 8, 6), Zeros(48L * 1024 * 1024));
        (ConversionRefusedException error, long allocated) = Refused(png);
        Assert.Contains("longer", error.Message);
        Assert.True(allocated < Budget, $"{allocated} bytes allocated");
    }

    [Fact]
    public void A_stream_that_is_cut_off_or_damaged_is_refused_without_allocating_the_image()
    {
        byte[] full = Zeros(1024L * (1024 * 4 + 1));
        (ConversionRefusedException cut, long allocated) = Refused(WithData(PngBuilder.Ihdr(1024, 1024, 8, 6), full[..(full.Length / 2)]));
        Assert.StartsWith("PNG:", cut.Message);
        Assert.True(allocated < Budget, $"{allocated} bytes allocated");

        byte[] damaged = [.. full];
        damaged[2] ^= 0xFF; // the first deflate block header
        Assert.StartsWith("PNG:", Refused(WithData(PngBuilder.Ihdr(1024, 1024, 8, 6), damaged)).Error.Message);

        // A bad filter type in the last row is found before the pixels are allocated.
        var rows = new byte[64 * (64 * 4 + 1)];
        rows[63 * (64 * 4 + 1)] = 7;
        Assert.Contains("filter", Refused(WithData(PngBuilder.Ihdr(64, 64, 8, 6), PngBuilder.Zlib(rows))).Error.Message);
    }

    [Fact]
    public void Sixteen_bit_images_beyond_the_inflate_limit_are_refused_before_inflating()
    {
        // 8192x8192 at 16-bit RGBA is within the pixel limit but 512 MiB of data.
        (ConversionRefusedException error, long allocated) = Refused(WithData(PngBuilder.Ihdr(8192, 8192, 16, 6), PngBuilder.Zlib([0])));
        Assert.Contains("256 MiB", error.Message);
        Assert.Contains("8 bits per channel", error.Message);
        Assert.True(allocated < Budget, $"{allocated} bytes allocated");
        Assert.Equal(4 * PngCodec.MaxPixels + PngCodec.MaxSide, PngCodec.MaxInflatedBytes);
    }

    [Fact]
    public void A_large_legitimate_atlas_still_decodes()
    {
        // A 16x16 grid of 64x64 cells at scale 4: 4096x4096 pixels, 16 Mi pixels, in every filter the decoder knows.
        const int side = 4096;
        var pixels = new uint[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                pixels[y * side + x] = (x / 4 + y / 4) % 3 == 0 ? 0xFF000000u : 0x00000000u;
        PngImage image = PngCodec.Decode(PngCodec.Encode(side, side, pixels, alpha: true));
        Assert.Equal(side, image.Width);
        Assert.Equal(side, image.Height);
        Assert.Equal(pixels, image.Argb);

        // Filters 1-4 on a small image decode as before.
        byte[][] samples = [[10, 20, 30, 40, 50, 60], [1, 2, 3, 4, 5, 6], [200, 100, 50, 25, 12, 6], [9, 8, 7, 6, 5, 4]];
        byte[] filtered = PngBuilder.Filtered(samples, [1, 2, 3, 4], 3);
        PngImage small = PngCodec.Decode(PngBuilder.Png(PngBuilder.Ihdr(2, 4, 8, 2), filtered));
        Assert.Equal(0xFF0A141Eu, small.Argb[0]);
        Assert.Equal(0xFF040506u, small.Argb[3]);
        Assert.Equal(0xFF060504u, small.Argb[7]);
    }
}
