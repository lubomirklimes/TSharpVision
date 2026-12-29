using System.Buffers.Binary;
using System.Text;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>One point of a simple TrueType glyph.</summary>
internal readonly record struct TtPoint(int X, int Y, bool OnCurve);

/// <summary>
/// The few tables a pixel-font import needs, read defensively: the table directory, head, hhea, maxp, hmtx, loca,
/// glyf (simple glyphs), cmap formats 4 and 12, post format 2 names and a few name records. Not a general TrueType
/// or OpenType parser: CFF outlines, collections, composite glyphs, variations and color fonts are refused.
/// Every offset and length is checked against the file before it is used; every count is bounded.
/// </summary>
internal sealed class TrueTypeReader
{
    public const int MaxBytes = 32 * 1024 * 1024;
    public const int MaxTables = 64;
    public const int MaxCmapEntries = 1 << 20;

    /// <summary>The most character codes all cmap segments or groups together may span; a hostile table spans far more.</summary>
    public const long MaxCmapSpan = 4L * 0x110000;

    private readonly byte[] _file;
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new(StringComparer.Ordinal);

    private TrueTypeReader(byte[] file) => _file = file;

    public int UnitsPerEm { get; private set; }

    /// <summary><c>head.lowestRecPPEM</c>: the pixel exporter writes the cell height there.</summary>
    public int LowestRecPpem { get; private set; }

    public int GlyphCount { get; private set; }

    public int Ascender { get; private set; }

    /// <summary>Positive: below the baseline.</summary>
    public int Descender { get; private set; }

    public bool LongLoca { get; private set; }

    public IReadOnlyCollection<string> Tables => _tables.Keys;

    /// <exception cref="ConversionRefusedException">Not a TrueType font this reader can use.</exception>
    public static TrueTypeReader Open(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxBytes) throw Bad("the file is larger than 32 MiB");
        if (data.Length < 12) throw Bad("the file is too short for a font");
        uint tag = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (tag == 0x74746366) throw Bad("a font collection (.ttc) is not supported; extract one font first");
        if (tag == 0x4F54544F) throw Bad("CFF (PostScript) outlines are not pixel outlines this import reads");
        if (tag is not (0x00010000 or 0x74727565)) throw Bad("no TrueType signature");
        var reader = new TrueTypeReader(data.ToArray());
        reader.ReadDirectory();
        reader.ReadHeaders();
        return reader;
    }

    private static ConversionRefusedException Bad(string problem) => new($"TrueType: {problem}.");

    private ReadOnlySpan<byte> Table(string tag, int minimum = 0)
    {
        if (!_tables.TryGetValue(tag, out (int Offset, int Length) at)) throw Bad($"the '{tag}' table is missing");
        if (at.Length < minimum) throw Bad($"the '{tag}' table is too short");
        return _file.AsSpan(at.Offset, at.Length);
    }

    public bool Has(string tag) => _tables.ContainsKey(tag);

    private void ReadDirectory()
    {
        ReadOnlySpan<byte> file = _file;
        int count = BinaryPrimitives.ReadUInt16BigEndian(file[4..]);
        if (count is 0 or > MaxTables) throw Bad($"{count} tables; 1-{MaxTables} are read");
        if (12 + 16L * count > file.Length) throw Bad("the table directory is cut short");
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> record = file.Slice(12 + 16 * i, 16);
            string name = Encoding.ASCII.GetString(record[..4]);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]), length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            if ((long)offset + length > file.Length) throw Bad($"the '{name}' table lies outside the file");
            if (!_tables.TryAdd(name, ((int)offset, (int)length))) throw Bad($"the '{name}' table is listed twice");
        }
        foreach (string tag in new[] { "CFF ", "CFF2", "fvar", "COLR", "CBDT", "sbix", "SVG " })
            if (_tables.ContainsKey(tag))
                throw Bad($"the '{tag.Trim()}' table: color, variable or CFF fonts are not pixel fonts this import reads");
    }

    private void ReadHeaders()
    {
        ReadOnlySpan<byte> head = Table("head", 54);
        UnitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(head[18..]);
        if (UnitsPerEm is < 16 or > 16384) throw Bad($"unitsPerEm {UnitsPerEm} is outside 16-16384");
        LowestRecPpem = BinaryPrimitives.ReadUInt16BigEndian(head[46..]);
        int locFormat = BinaryPrimitives.ReadInt16BigEndian(head[50..]);
        if (locFormat is not (0 or 1)) throw Bad("an unknown loca format");
        LongLoca = locFormat == 1;
        GlyphCount = BinaryPrimitives.ReadUInt16BigEndian(Table("maxp", 6)[4..]);
        if (GlyphCount == 0) throw Bad("the font has no glyphs");
        ReadOnlySpan<byte> hhea = Table("hhea", 36);
        Ascender = BinaryPrimitives.ReadInt16BigEndian(hhea[4..]);
        Descender = -BinaryPrimitives.ReadInt16BigEndian(hhea[6..]);
    }

    /// <summary>The advance of every glyph, from hmtx.</summary>
    public int[] Advances()
    {
        int metrics = BinaryPrimitives.ReadUInt16BigEndian(Table("hhea", 36)[34..]);
        if (metrics is 0 || metrics > GlyphCount) throw Bad("numberOfHMetrics is inconsistent");
        ReadOnlySpan<byte> hmtx = Table("hmtx", 4 * metrics + 2 * (GlyphCount - metrics));
        var advances = new int[GlyphCount];
        for (int i = 0; i < GlyphCount; i++)
            advances[i] = BinaryPrimitives.ReadUInt16BigEndian(hmtx[(4 * Math.Min(i, metrics - 1))..]);
        return advances;
    }

    /// <summary>The contours of a simple glyph, empty for a glyph without outline.</summary>
    /// <exception cref="ConversionRefusedException">A composite or damaged glyph.</exception>
    public List<List<TtPoint>> Glyph(int index)
    {
        if ((uint)index >= (uint)GlyphCount) throw Bad($"glyph {index} does not exist");
        ReadOnlySpan<byte> loca = Table("loca", (GlyphCount + 1) * (LongLoca ? 4 : 2));
        long start = LongLoca ? BinaryPrimitives.ReadUInt32BigEndian(loca[(index * 4)..]) : 2L * BinaryPrimitives.ReadUInt16BigEndian(loca[(index * 2)..]);
        long end = LongLoca ? BinaryPrimitives.ReadUInt32BigEndian(loca[(index * 4 + 4)..]) : 2L * BinaryPrimitives.ReadUInt16BigEndian(loca[(index * 2 + 2)..]);
        ReadOnlySpan<byte> glyf = Table("glyf");
        if (end < start || end > glyf.Length) throw Bad($"glyph {index} lies outside the glyf table");
        var contours = new List<List<TtPoint>>();
        if (end == start) return contours;
        ReadOnlySpan<byte> g = glyf[(int)start..(int)end];
        if (g.Length < 10) throw Bad($"glyph {index} is cut short");
        int count = BinaryPrimitives.ReadInt16BigEndian(g);
        if (count < 0) throw Bad($"glyph {index} is a composite glyph, which a pixel font does not have");
        int at = 10;
        var ends = new int[count];
        for (int i = 0; i < count; i++)
        {
            if (at + 2 > g.Length) throw Bad($"glyph {index} is cut short");
            ends[i] = BinaryPrimitives.ReadUInt16BigEndian(g[at..]);
            at += 2;
            if (i > 0 && ends[i] <= ends[i - 1]) throw Bad($"glyph {index} has contours out of order");
        }
        int points = count == 0 ? 0 : ends[^1] + 1;
        if (at + 2 > g.Length) throw Bad($"glyph {index} is cut short");
        int instructions = BinaryPrimitives.ReadUInt16BigEndian(g[at..]);
        at += 2 + instructions;
        var flags = new byte[points];
        for (int i = 0; i < points;)
        {
            if (at >= g.Length) throw Bad($"glyph {index} is cut short");
            byte flag = g[at++];
            flags[i++] = flag;
            if ((flag & 0x08) != 0)
            {
                if (at >= g.Length) throw Bad($"glyph {index} is cut short");
                int repeat = g[at++];
                if (i + repeat > points) throw Bad($"glyph {index} repeats a flag past its last point");
                for (int r = 0; r < repeat; r++) flags[i++] = flag;
            }
        }
        var xs = new int[points];
        var ys = new int[points];
        Coordinates(g, ref at, flags, xs, 0x02, 0x10, index);
        Coordinates(g, ref at, flags, ys, 0x04, 0x20, index);
        int first = 0;
        foreach (int last in ends)
        {
            var contour = new List<TtPoint>(last - first + 1);
            for (int i = first; i <= last; i++) contour.Add(new TtPoint(xs[i], ys[i], (flags[i] & 0x01) != 0));
            contours.Add(contour);
            first = last + 1;
        }
        return contours;
    }

    private static void Coordinates(ReadOnlySpan<byte> g, ref int at, byte[] flags, int[] into, byte shortFlag, byte sameFlag, int index)
    {
        int value = 0;
        for (int i = 0; i < flags.Length; i++)
        {
            byte flag = flags[i];
            if ((flag & shortFlag) != 0)
            {
                if (at >= g.Length) throw Bad($"glyph {index} is cut short");
                int delta = g[at++];
                value += (flag & sameFlag) != 0 ? delta : -delta;
            }
            else if ((flag & sameFlag) == 0)
            {
                if (at + 2 > g.Length) throw Bad($"glyph {index} is cut short");
                value += BinaryPrimitives.ReadInt16BigEndian(g[at..]);
                at += 2;
            }
            into[i] = value;
        }
    }

    /// <summary>Unicode scalar to glyph index, from the best Unicode subtable (format 12 before format 4).</summary>
    public SortedDictionary<int, int> CharacterMap()
    {
        ReadOnlySpan<byte> cmap = Table("cmap", 4);
        int count = BinaryPrimitives.ReadUInt16BigEndian(cmap[2..]);
        if (4 + 8L * count > cmap.Length) throw Bad("the cmap directory is cut short");
        int best = -1, bestRank = int.MaxValue;
        for (int i = 0; i < count; i++)
        {
            int platform = BinaryPrimitives.ReadUInt16BigEndian(cmap[(4 + 8 * i)..]), encoding = BinaryPrimitives.ReadUInt16BigEndian(cmap[(6 + 8 * i)..]);
            long offset = BinaryPrimitives.ReadUInt32BigEndian(cmap[(8 + 8 * i)..]);
            if (offset + 2 > cmap.Length) throw Bad("a cmap subtable lies outside the table");
            int format = BinaryPrimitives.ReadUInt16BigEndian(cmap[(int)offset..]);
            int rank = (platform, encoding, format) switch
            {
                (3, 10, 12) => 0,
                (0, 4, 12) or (0, 6, 12) => 1,
                (3, 1, 4) => 2,
                (0, 3, 4) or (0, 1, 4) or (0, 2, 4) => 3,
                _ => int.MaxValue,
            };
            if (rank < bestRank) (best, bestRank) = ((int)offset, rank);
        }
        if (best < 0) throw Bad("there is no Unicode cmap subtable of format 4 or 12");
        var map = new SortedDictionary<int, int>();
        long span = 0;
        ReadOnlySpan<byte> sub = cmap[best..];
        int format12 = BinaryPrimitives.ReadUInt16BigEndian(sub);
        if (format12 == 12)
        {
            if (sub.Length < 16) throw Bad("cmap format 12 is cut short");
            long groups = BinaryPrimitives.ReadUInt32BigEndian(sub[12..]);
            if (16 + 12 * groups > sub.Length) throw Bad("cmap format 12 is cut short");
            for (int i = 0; i < groups; i++)
            {
                long first = BinaryPrimitives.ReadUInt32BigEndian(sub[(16 + 12 * i)..]), last = BinaryPrimitives.ReadUInt32BigEndian(sub[(20 + 12 * i)..]);
                long glyph = BinaryPrimitives.ReadUInt32BigEndian(sub[(24 + 12 * i)..]);
                if (last < first || last > 0x10FFFF) throw Bad("cmap format 12 has an invalid group");
                span += last - first + 1;
                if (map.Count + (last - first + 1) > MaxCmapEntries || span > MaxCmapSpan) throw Bad("cmap maps too many characters");
                for (long c = first; c <= last; c++)
                {
                    long g = glyph + (c - first);
                    if (g > 0 && g < GlyphCount && !(c is >= 0xD800 and <= 0xDFFF)) map.TryAdd((int)c, (int)g);
                }
            }
            return map;
        }
        if (sub.Length < 14) throw Bad("cmap format 4 is cut short");
        int segments = BinaryPrimitives.ReadUInt16BigEndian(sub[6..]) / 2;
        int ends = 14, starts = 16 + 2 * segments, deltas = starts + 2 * segments, ranges = deltas + 2 * segments;
        if (ranges + 2 * segments > sub.Length) throw Bad("cmap format 4 is cut short");
        for (int s = 0; s < segments; s++)
        {
            int last = BinaryPrimitives.ReadUInt16BigEndian(sub[(ends + 2 * s)..]), first = BinaryPrimitives.ReadUInt16BigEndian(sub[(starts + 2 * s)..]);
            int delta = BinaryPrimitives.ReadUInt16BigEndian(sub[(deltas + 2 * s)..]), range = BinaryPrimitives.ReadUInt16BigEndian(sub[(ranges + 2 * s)..]);
            if (last < first) throw Bad("cmap format 4 has an invalid segment");
            span += last - first + 1;
            if (span > MaxCmapSpan) throw Bad("cmap maps too many characters");
            for (int c = first; c <= last && c != 0xFFFF; c++)
            {
                int g;
                if (range == 0) g = (c + delta) & 0xFFFF;
                else
                {
                    long at = ranges + 2L * s + range + 2L * (c - first);
                    if (at + 2 > sub.Length) throw Bad("cmap format 4 points outside its glyph array");
                    g = BinaryPrimitives.ReadUInt16BigEndian(sub[(int)at..]);
                    if (g != 0) g = (g + delta) & 0xFFFF;
                }
                if (g > 0 && g < GlyphCount && !(c is >= 0xD800 and <= 0xDFFF)) map.TryAdd(c, g);
            }
        }
        return map;
    }

    /// <summary>The glyph names of post format 2, or null for another format.</summary>
    public string[]? GlyphNames()
    {
        if (!Has("post")) return null;
        ReadOnlySpan<byte> post = Table("post", 32);
        if (BinaryPrimitives.ReadUInt32BigEndian(post) != 0x00020000) return null;
        if (post.Length < 34) throw Bad("post is cut short");
        int count = BinaryPrimitives.ReadUInt16BigEndian(post[32..]);
        if (count != GlyphCount || 34 + 2L * count > post.Length) throw Bad("post does not name every glyph");
        var indices = new int[count];
        for (int i = 0; i < count; i++) indices[i] = BinaryPrimitives.ReadUInt16BigEndian(post[(34 + 2 * i)..]);
        var strings = new List<string>();
        for (int at = 34 + 2 * count; at < post.Length;)
        {
            int length = post[at];
            if (at + 1 + length > post.Length) throw Bad("a post glyph name is cut short");
            strings.Add(Encoding.ASCII.GetString(post.Slice(at + 1, length)));
            at += 1 + length;
        }
        var names = new string[count];
        for (int i = 0; i < count; i++)
            names[i] = indices[i] < 258 ? (indices[i] == 0 ? ".notdef" : $"#mac{indices[i]}")
                : indices[i] - 258 < strings.Count ? strings[indices[i] - 258] : throw Bad("a post glyph name index is out of range");
        return names;
    }

    /// <summary>A Windows Unicode name record, or null.</summary>
    public string? Name(int id)
    {
        if (!Has("name")) return null;
        ReadOnlySpan<byte> name = Table("name", 6);
        int count = BinaryPrimitives.ReadUInt16BigEndian(name[2..]), storage = BinaryPrimitives.ReadUInt16BigEndian(name[4..]);
        if (6 + 12L * count > name.Length) throw Bad("the name table is cut short");
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> r = name.Slice(6 + 12 * i, 12);
            if (BinaryPrimitives.ReadUInt16BigEndian(r) != 3 || BinaryPrimitives.ReadUInt16BigEndian(r[2..]) is not (1 or 10)
                || BinaryPrimitives.ReadUInt16BigEndian(r[6..]) != id)
                continue;
            int length = BinaryPrimitives.ReadUInt16BigEndian(r[8..]), offset = BinaryPrimitives.ReadUInt16BigEndian(r[10..]);
            if ((long)storage + offset + length > name.Length) throw Bad("a name record lies outside the name table");
            return Encoding.BigEndianUnicode.GetString(name.Slice(storage + offset, length));
        }
        return null;
    }

    /// <summary>The raw bytes of a table, for checks.</summary>
    public byte[] TableBytes(string tag) => Table(tag).ToArray();
}
