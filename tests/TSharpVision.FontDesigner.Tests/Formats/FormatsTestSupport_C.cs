using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO.Compression;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

/// <summary>Hand-built PNG files for the decoder tests, written here independently of the codec under test.</summary>
internal static class PngBuilder
{
    private static readonly uint[] Table = MakeTable();

    public static byte[] Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Ihdr(int width, int height, int depth, int colorType, int interlace = 0)
    {
        var data = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(data, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), (uint)height);
        data[8] = (byte)depth;
        data[9] = (byte)colorType;
        data[12] = (byte)interlace;
        return Chunk("IHDR", data);
    }

    public static byte[] Chunk(string type, ReadOnlySpan<byte> data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)data.Length);
        for (int i = 0; i < 4; i++) chunk[4 + i] = (byte)type[i];
        data.CopyTo(chunk.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), Crc(chunk.AsSpan(4, 4 + data.Length)));
        return chunk;
    }

    public static byte[] Zlib(byte[] raw)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(raw);
        return packed.ToArray();
    }

    /// <summary>Rows of samples (without filter bytes), each filtered with filter type 0.</summary>
    public static byte[] Unfiltered(params byte[][] rows) => [.. rows.SelectMany(r => new byte[] { 0 }.Concat(r))];

    /// <summary>Rows filtered with the given filter types, as an encoder would.</summary>
    public static byte[] Filtered(byte[][] rows, int[] filters, int bpp)
    {
        var output = new List<byte>();
        for (int y = 0; y < rows.Length; y++)
        {
            byte[] row = rows[y], prior = y > 0 ? rows[y - 1] : new byte[row.Length];
            output.Add((byte)filters[y]);
            for (int i = 0; i < row.Length; i++)
            {
                int a = i >= bpp ? row[i - bpp] : 0, b = prior[i], c = i >= bpp ? prior[i - bpp] : 0;
                int predictor = filters[y] switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    _ => Paeth(a, b, c),
                };
                output.Add((byte)(row[i] - predictor));
            }
        }
        return [.. output];

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    public static byte[] Png(byte[] ihdr, byte[] filteredRows, params byte[][] before)
    {
        var file = new List<byte>(Signature);
        file.AddRange(ihdr);
        foreach (byte[] chunk in before) file.AddRange(chunk);
        file.AddRange(Chunk("IDAT", Zlib(filteredRows)));
        file.AddRange(Chunk("IEND", []));
        return [.. file];
    }

    public static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in bytes) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}

/// <summary>Synthetic fonts for the interchange tests. Nothing here comes from a real font.</summary>
internal static class InterchangeFonts
{
    /// <summary>
    /// A font with sparse glyph IDs (0, 5, 9000 and a few more), Unicode with an alias, a legacy map with high-bit
    /// inverse and a second map, full metadata and a baseline that is not the default.
    /// </summary>
    public static TvfFont Sparse(int width = 6, int height = 9)
    {
        int[] ids = [0, 5, 9000, 9001, 70000];
        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        foreach (int id in ids)
            glyphs.Add(id, TvfGlyph.Create(width, height, (x, y) => ((x * 7 + y * 3 + id) % 5) == 0 || (id == 0 && x == y)));
        glyphs[9001] = TvfGlyph.Blank(width, height);
        var unicode = ImmutableSortedDictionary.CreateRange(new Dictionary<int, int>
        {
            [0x41] = 0, [0x391] = 0, [0x42] = 5, [0x20] = 9001, [0x1F600] = 9000,
        });
        var inverse = new TvfLegacyMap("inv", TvfInversePolicy.HighBitInverse,
            ImmutableSortedDictionary.CreateRange(new Dictionary<int, int> { [0] = 0, [1] = 5, [0x7F] = 70000 }));
        var plain = new TvfLegacyMap("plain", TvfInversePolicy.None,
            ImmutableSortedDictionary.CreateRange(new Dictionary<int, int> { [0x41] = 0, [0xFF] = 9000 }));
        return FontBuilding.Create(width, height, height - 2,
            new TvfMetadata("Synthetic Sparse", "A synthetic test font.", "Made from numbers.", "TSharpVision tests"),
            glyphs, unicode, [inverse, plain], sourceWidth: 7, sourceHeight: 11);
    }

    public static void AssertSame(TvfFont expected, TvfFont actual)
    {
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        Assert.Equal(expected.Baseline, actual.Baseline);
        Assert.Equal(expected.SourceWidth, actual.SourceWidth);
        Assert.Equal(expected.SourceHeight, actual.SourceHeight);
        Assert.Equal(expected.Metadata, actual.Metadata);
        Assert.Equal(expected.Glyphs.Keys, actual.Glyphs.Keys);
        foreach ((int id, TvfGlyph glyph) in expected.Glyphs) Assert.Equal(glyph, actual.Glyphs[id]);
        Assert.Equal(expected.Unicode, actual.Unicode);
        Assert.Equal(expected.LegacyMaps.Keys, actual.LegacyMaps.Keys);
        foreach ((string name, TvfLegacyMap map) in expected.LegacyMaps)
        {
            Assert.Equal(map.InversePolicy, actual.LegacyMaps[name].InversePolicy);
            Assert.Equal(map.Entries, actual.LegacyMaps[name].Entries);
        }
    }
}
