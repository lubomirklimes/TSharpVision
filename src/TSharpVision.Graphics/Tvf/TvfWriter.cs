using System.Buffers.Binary;

namespace TSharpVision.Tvf;

/// <summary>Writes the one encoding of a font. A font is always valid, so there is always one.</summary>
internal static class TvfWriter
{
    public static byte[] Write(TvfFont font)
    {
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
        w.U32(font.GlyphTable.Count);
        w.U32(font.UnicodeTable.Count);
        w.U16(font.LegacyMapTable.Count);
        w.U16(0);
        string[] text = font.Metadata.ToStrings();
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
        foreach ((int id, TvfGlyph glyph) in font.GlyphTable)
        {
            w.U32(id);
            w.Bytes(glyph.Rows);
        }
        foreach ((int scalar, int id) in font.UnicodeTable)
        {
            w.U32(scalar);
            w.U32(id);
        }
        foreach (TvfLegacyMap map in font.LegacyMapTable.Values)
        {
            w.U8(map.Name.Length);
            foreach (char c in map.Name) w.U8(c);
            w.U8((int)map.InversePolicy);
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

    private static int MetadataSize(string[] text) => text.Sum(value => 2 + TvfFormat.StrictUtf8.GetByteCount(value));

    internal static long SizeOf(TvfFont font) =>
        TvfFormat.HeaderSize + (long)MetadataSize(font.Metadata.ToStrings())
        + (long)font.GlyphTable.Count * (4 + TvfGlyph.GetRowBytes(font.Width) * font.Height)
        + (long)font.UnicodeTable.Count * 8
        + font.LegacyMapTable.Values.Sum(map => 4L + map.Name.Length + map.Entries.Count * 5L);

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
