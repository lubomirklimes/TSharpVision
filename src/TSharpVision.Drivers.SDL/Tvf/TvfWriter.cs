using System.Buffers.Binary;

namespace TSharpVision.Tvf;

/// <summary>Writes the one encoding of a font, or says why the font cannot have one.</summary>
internal static class TvfWriter
{
    /// <summary>Why the font cannot be saved, or null.</summary>
    public static string? Validate(TvfFont font)
    {
        int width = font.Width, height = font.Height;
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            return $"a glyph size of {width}x{height} is outside 1-{TvfFormat.MaxSide}";
        if (font.Baseline < 1 || font.Baseline > height) return $"the baseline {font.Baseline} is outside 1-{height}";
        if (font.SourceWidth is < 0 or > ushort.MaxValue || font.SourceHeight is < 0 or > ushort.MaxValue)
            return "the source size is out of range";
        string[] text = TextOf(font.Metadata);
        for (int i = 0; i < text.Length; i++)
            if (TvfFormat.StringError(i, text[i]) is { } error)
                return error;

        if (font.Glyphs.Count is 0 or > TvfFormat.MaxGlyphs)
            return $"a glyph count of {font.Glyphs.Count} is outside 1-{TvfFormat.MaxGlyphs}";
        foreach ((int id, TvfGlyph glyph) in font.Glyphs)
        {
            if (id is < 0 or > TvfFormat.MaxGlyphId) return $"glyph ID {id} is out of range";
            if (glyph.Width != width || glyph.Height != height) return $"glyph {id} is not {width}x{height}";
        }
        if (font.Unicode.Count > TvfFormat.MaxUnicodeEntries) return "there are too many Unicode entries";
        foreach ((int scalar, int id) in font.Unicode)
        {
            if (!TvfFormat.IsScalar(scalar)) return $"0x{scalar:X} is not a Unicode scalar";
            if (!font.Glyphs.ContainsKey(id)) return $"U+{scalar:X4} names glyph {id}, which does not exist";
        }
        if (font.Maps.Count > TvfFormat.MaxMaps) return $"a font has at most {TvfFormat.MaxMaps} legacy maps";
        foreach ((string name, TvfLegacyMap map) in font.Maps)
        {
            if (TvfFormat.MapNameError(name) is { } error) return error;
            if (name != map.Name) return $"map '{name}' is named '{map.Name}'";
            if (map.Policy > TvfInversePolicy.HighBitInverse) return $"map '{name}' has an unknown inverse policy";
            int limit = map.Policy == TvfInversePolicy.HighBitInverse ? 128 : 256;
            foreach ((int code, int id) in map.Entries)
            {
                if (code < 0 || code >= limit) return $"map '{name}' cannot store code 0x{code:X}";
                if (!font.Glyphs.ContainsKey(id)) return $"map '{name}' code 0x{code:X2} names glyph {id}, which does not exist";
            }
        }
        long size = SizeOf(font);
        return size > TvfFormat.MaxFileBytes ? $"the font would be {size} bytes; the limit is {TvfFormat.MaxFileBytes}" : null;
    }

    /// <exception cref="TvfException">The font is not valid.</exception>
    public static byte[] Write(TvfFont font)
    {
        if (Validate(font) is { } error) throw new TvfException(error);
        var file = new byte[SizeOf(font)];
        var w = new Cursor(file);
        w.Bytes(TvfFormat.Magic);
        w.U16(TvfFormat.Version);
        w.U16(TvfFormat.HeaderSize);
        w.U32(file.Length);
        w.U32(0); // the CRC, last
        w.U16(font.Width);
        w.U16(font.Height);
        w.U16(font.Baseline);
        w.U16(0);
        w.U32(font.Glyphs.Count);
        w.U32(font.Unicode.Count);
        w.U16(font.Maps.Count);
        w.U16(0);
        string[] text = TextOf(font.Metadata);
        w.U32(MetadataSize(text));
        w.U16(font.SourceWidth);
        w.U16(font.SourceHeight);
        w.U32(0);
        foreach (string value in text)
        {
            byte[] utf8 = TvfFormat.StrictUtf8.GetBytes(value);
            w.U16(utf8.Length);
            w.Bytes(utf8);
        }
        foreach ((int id, TvfGlyph glyph) in font.Glyphs)
        {
            w.U32(id);
            w.Bytes(glyph.Rows);
        }
        foreach ((int scalar, int id) in font.Unicode)
        {
            w.U32(scalar);
            w.U32(id);
        }
        foreach (TvfLegacyMap map in SortedMaps(font))
        {
            w.U8(map.Name.Length);
            foreach (char c in map.Name) w.U8(c);
            w.U8((int)map.Policy);
            w.U16(map.Entries.Count);
            foreach ((int code, int id) in map.Entries)
            {
                w.U8(code);
                w.U32(id);
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(TvfFormat.CrcOffset), TvfFormat.Crc(file));
        return file;
    }

    // The order is the format's, whatever comparer a caller built the dictionary with.
    private static IEnumerable<TvfLegacyMap> SortedMaps(TvfFont font) => font.Maps.Values.OrderBy(m => m.Name, StringComparer.Ordinal);

    private static string[] TextOf(TvfMetadata m) => [m.Family, m.Description, m.Source, m.Attribution];

    private static int MetadataSize(string[] text) => text.Sum(value => 2 + TvfFormat.StrictUtf8.GetByteCount(value));

    private static long SizeOf(TvfFont font) =>
        TvfFormat.HeaderSize + (long)MetadataSize(TextOf(font.Metadata))
        + (long)font.Glyphs.Count * (4 + TvfGlyph.StrideOf(font.Width) * font.Height)
        + (long)font.Unicode.Count * 8
        + font.Maps.Values.Sum(map => 4L + map.Name.Length + map.Entries.Count * 5L);

    private struct Cursor(byte[] file)
    {
        private int _at;

        public void Bytes(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(file.AsSpan(_at));
            _at += bytes.Length;
        }

        public void U8(int value) => file[_at++] = checked((byte)value);

        public void U16(int value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(_at), checked((ushort)value));
            _at += 2;
        }

        public void U32(long value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(_at), checked((uint)value));
            _at += 4;
        }
    }
}
