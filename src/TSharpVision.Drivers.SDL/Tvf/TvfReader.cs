using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;

namespace TSharpVision.Tvf;

/// <summary>Reads TVF version 1 strictly: one encoding, every count checked before it allocates.</summary>
internal static class TvfReader
{
    private const string CutShort = "the TVF file is truncated";

    /// <exception cref="TvfException">Unreadable, too large, or not a valid TVF.</exception>
    public static TvfFont ReadFile(string path) => Read(ReadBytes(path));

    /// <summary>A file's content, never more than the format's largest.</summary>
    /// <exception cref="TvfException">Unreadable or too large.</exception>
    public static byte[] ReadBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > TvfFormat.MaxFileBytes)
                throw new TvfException($"the file is larger than {TvfFormat.MaxFileBytes >> 20} MiB");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new TvfException($"the file could not be read ({ex.Message})", ex);
        }
    }

    /// <exception cref="TvfException">Not a valid TVF.</exception>
    public static TvfFont Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 4 || !file.StartsWith(TvfFormat.Magic)) throw new TvfException("this is not a TVF file (bad signature)");
        if (file.Length < 6) throw new TvfException(CutShort);
        int version = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        if (version > TvfFormat.Version)
            throw new TvfException($"TVF version {version} is newer than this build, which reads version {TvfFormat.Version}");
        if (version != TvfFormat.Version) throw new TvfException($"unsupported TVF version {version}");
        if (file.Length > TvfFormat.MaxFileBytes)
            throw new TvfException($"the file is larger than {TvfFormat.MaxFileBytes >> 20} MiB");
        if (file.Length < TvfFormat.HeaderSize) throw new TvfException(CutShort);

        var r = new Cursor(file) { At = 6 };
        if (r.U16() != TvfFormat.HeaderSize) throw new TvfException("the TVF header size is wrong");
        uint length = r.U32();
        if (length > (uint)file.Length) throw new TvfException(CutShort);
        if (length < (uint)file.Length) throw new TvfException("the TVF file has bytes after its end");
        if (r.U32() != TvfFormat.Crc(file)) throw new TvfException("the TVF file is damaged (CRC mismatch)");

        int width = r.U16(), height = r.U16(), baseline = r.U16(), flags = r.U16();
        uint glyphCount = r.U32(), unicodeCount = r.U32();
        int mapCount = r.U16(), reserved = r.U16();
        uint metadataLength = r.U32();
        int sourceWidth = r.U16(), sourceHeight = r.U16();
        uint reserved2 = r.U32();

        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new TvfException($"a glyph size of {width}x{height} is outside 1-{TvfFormat.MaxSide}");
        if (baseline < 1 || baseline > height) throw new TvfException($"the baseline {baseline} is outside 1-{height}");
        if (flags != 0 || reserved != 0 || reserved2 != 0) throw new TvfException("a reserved TVF field is not zero");
        if (glyphCount is 0 or > TvfFormat.MaxGlyphs)
            throw new TvfException($"a glyph count of {glyphCount} is outside 1-{TvfFormat.MaxGlyphs}");
        if (unicodeCount > TvfFormat.MaxUnicodeEntries) throw new TvfException($"{unicodeCount} Unicode entries are too many");
        if (mapCount > TvfFormat.MaxMaps) throw new TvfException($"{mapCount} legacy maps are too many");

        int bitmapBytes = TvfGlyph.StrideOf(width) * height;
        long beforeMaps = TvfFormat.HeaderSize + (long)metadataLength + (long)glyphCount * (4 + bitmapBytes) + (long)unicodeCount * 8;
        if (beforeMaps > file.Length) throw new TvfException("the TVF counts do not fit in the file");

        int metadataEnd = r.At + (int)metadataLength;
        var text = new string[TvfFormat.Strings.Length];
        for (int i = 0; i < text.Length; i++)
        {
            int count = r.U16();
            if (count > TvfFormat.Strings[i].MaxBytes || r.At + (long)count > metadataEnd)
                throw new TvfException($"the {TvfFormat.Strings[i].Name} does not fit in the metadata");
            try { text[i] = TvfFormat.StrictUtf8.GetString(r.Bytes(count)); }
            catch (DecoderFallbackException ex) { throw new TvfException($"the {TvfFormat.Strings[i].Name} is not UTF-8", ex); }
            if (TvfFormat.StringError(i, text[i]) is { } error) throw new TvfException(error);
        }
        if (r.At != metadataEnd) throw new TvfException("the metadata length is wrong");

        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        long previous = -1;
        for (uint i = 0; i < glyphCount; i++)
        {
            uint id = r.U32();
            if (id > TvfFormat.MaxGlyphId) throw new TvfException($"glyph ID {id} is out of range");
            if (id <= previous) throw new TvfException(id == previous ? $"glyph {id} occurs twice" : "the glyphs are not sorted");
            previous = id;
            ReadOnlySpan<byte> rows = r.Bytes(bitmapBytes);
            try { glyphs.Add((int)id, TvfGlyph.FromRows(width, height, rows)); }
            catch (ArgumentException ex) { throw new TvfException($"glyph {id} has ink in its padding bits", ex); }
        }

        var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
        previous = -1;
        for (uint i = 0; i < unicodeCount; i++)
        {
            uint scalar = r.U32(), id = r.U32();
            if (!TvfFormat.IsScalar(scalar)) throw new TvfException($"0x{scalar:X} is not a Unicode scalar");
            if (scalar <= previous)
                throw new TvfException(scalar == previous ? $"U+{scalar:X4} is mapped twice" : "the Unicode map is not sorted");
            previous = scalar;
            if (id > TvfFormat.MaxGlyphId || !glyphs.ContainsKey((int)id))
                throw new TvfException($"U+{scalar:X4} names glyph {id}, which does not exist");
            unicode.Add((int)scalar, (int)id);
        }

        var maps = ImmutableSortedDictionary.CreateBuilder<string, TvfLegacyMap>(StringComparer.Ordinal);
        string? previousName = null;
        for (int i = 0; i < mapCount; i++)
        {
            int nameLength = r.U8();
            if (nameLength is 0 or > TvfFormat.MaxMapName) throw new TvfException("a legacy map name has a wrong length");
            string name = Encoding.Latin1.GetString(r.Bytes(nameLength));
            if (TvfFormat.MapNameError(name) is { } nameError) throw new TvfException(nameError);
            if (previousName != null && string.CompareOrdinal(previousName, name) >= 0)
                throw new TvfException(previousName == name ? $"map '{name}' occurs twice" : "the legacy maps are not sorted");
            previousName = name;

            var policy = (TvfInversePolicy)r.U8();
            if (policy > TvfInversePolicy.HighBitInverse) throw new TvfException($"map '{name}' has an unknown inverse policy");
            int limit = policy == TvfInversePolicy.HighBitInverse ? 128 : 256;
            int count = r.U16();
            if (count > limit) throw new TvfException($"map '{name}' has more than {limit} entries");
            var entries = ImmutableSortedDictionary.CreateBuilder<int, int>();
            int previousCode = -1;
            for (int k = 0; k < count; k++)
            {
                int code = r.U8();
                uint id = r.U32();
                if (code <= previousCode)
                    throw new TvfException($"map '{name}' has code 0x{code:X2} twice or out of order");
                if (code >= limit) throw new TvfException($"map '{name}' derives code 0x{code:X2} and may not store it");
                previousCode = code;
                if (id > TvfFormat.MaxGlyphId || !glyphs.ContainsKey((int)id))
                    throw new TvfException($"map '{name}' code 0x{code:X2} names glyph {id}, which does not exist");
                entries.Add(code, (int)id);
            }
            maps.Add(name, new TvfLegacyMap(name, policy, entries.ToImmutable()));
        }
        if (r.At != file.Length) throw new TvfException("the TVF file has bytes after its last map");

        return new TvfFont
        {
            Width = width, Height = height, Baseline = baseline, SourceWidth = sourceWidth, SourceHeight = sourceHeight,
            Metadata = new TvfMetadata(text[0], text[1], text[2], text[3]),
            Glyphs = glyphs.ToImmutable(), Unicode = unicode.ToImmutable(), Maps = maps.ToImmutable(),
        };
    }

    private ref struct Cursor(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;

        public int At;

        public ReadOnlySpan<byte> Bytes(int count)
        {
            if (count > _data.Length - At) throw new TvfException(CutShort);
            ReadOnlySpan<byte> bytes = _data.Slice(At, count);
            At += count;
            return bytes;
        }

        public byte U8() => Bytes(1)[0];

        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));

        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
    }
}
