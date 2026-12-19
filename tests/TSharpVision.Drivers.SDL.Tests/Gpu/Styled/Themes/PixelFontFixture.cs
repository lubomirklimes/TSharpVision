using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.1: a project-authored 8x16 pixel font, written by this code as a TrueType file and as a TVF with the same
/// bitmaps, so that tests can tell which source drew a cell without any third-party or private font.
/// <para>
/// Text glyphs encode their code point in rows of three-pixel segments, so every one is distinct and inked. Graphics
/// are deliberately unlike the built-in ones: lines four pixels thick, a checkerboard shade of two-pixel squares. Some
/// graphics are left out on purpose (<see cref="MissingGraphics"/>) for the fallback rules.
/// </para>
/// </summary>
internal static class PixelFontFixture
{
    /// <summary>The R1e.1 font: 8x16, baseline 13.</summary>
    public static readonly PixelFont Default = new(8, 16, 13);

    public const int Width = 8, Height = 16, Baseline = 13;

    /// <summary>Ordinary characters beyond ASCII that the font has.</summary>
    public const string Extended =
        "¡¢£¤¥§©«®°±²³µ¶·»¼½¾¿×÷" +                       // Latin-1 signs
        "ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽáčďéěíňóřšťúůýžĹĽĺľŔŕ" +           // Czech and Slovak (Latin-1, Latin Extended-A)
        "ƒǍǎȘș" +                                          // Latin Extended-B
        "ΑΒΓΔΘΛΞΠΣΦΨΩαβγδεθλμπστφψω" +                      // Greek
        "∀∂∃∅∇∈∑−√∞∧∨∩∪∫≈≠≡≤≥" +                            // mathematical operators
        "€₤₧" +                                            // currency
        "←↑→↓↔↕" +                                         // arrows
        "☺☻♥♦♣♠•◘○◙♂♀♪♫☼►◄▲▼■□▪▫" +                         // CP437 pictures and UI indicators
        "\uFFFD";                                          // replacement character

    /// <summary>Graphics that the font has.</summary>
    public const string Graphics = "─│┌┐└┘├┤┬┴┼═║╔╗╚╝╠╣╦╩╬░▒▓█▀▄▌▐";

    /// <summary>Graphics that the font leaves out, for the fallback rules.</summary>
    public const string MissingGraphics = "╳╭╮";

    private static readonly Dictionary<(int, int, int), PixelFont> s_sizes = new();

    /// <summary>
    /// TV20-R1e.2: the same repertoire in another native size (6x6, 8x8, 8x10, ...): text glyphs encode their code point
    /// in the columns left of an ink column, graphics follow the same design scaled to the box.
    /// </summary>
    public static PixelFont Of(int width, int height, int baseline)
    {
        if (width == Width && height == Height && baseline == Baseline) return Default;
        lock (s_sizes)
        {
            if (!s_sizes.TryGetValue((width, height, baseline), out PixelFont? font))
                s_sizes[(width, height, baseline)] = font = new PixelFont(width, height, baseline);
            return font;
        }
    }

    /// <summary>
    /// TV20-R1f: the default 8x16 font that also maps each of <paramref name="blanks"/> to a blank glyph (intentionally
    /// blank characters, which must not be taken for missing ones).
    /// </summary>
    public static PixelFont WithBlanks(string blanks) => new(Width, Height, Baseline, blanks);

    /// <summary>
    /// TV20-R3d: a computer font of its own character set, 8x8 in a square em: ASCII alone, one advance, a picture at
    /// U+00A0. Everything beyond ASCII must come from the fallback fonts.
    /// </summary>
    public static readonly PixelFont Computer = new(8, 8, 7, kind: PixelFontKind.Computer);

    /// <summary>
    /// TV20-R3d: a proportional display font, 8x16: ASCII alone, usable letters, one mark for all signs, a zero that is
    /// the letter O.
    /// </summary>
    public static readonly PixelFont Display = new(Width, Height, Baseline, kind: PixelFontKind.Display);

    /// <summary>
    /// TV20-R3d: the computer font with slanted right edges: an outline font that is no pixel font, for the importers.
    /// </summary>
    public static readonly PixelFont Outline = new(8, 8, 7, kind: PixelFontKind.Outline);

    public static IReadOnlyList<(char Ch, bool[,] Pixels)> Glyphs => Default.Glyphs;

    public static bool[,]? Bitmap(char ch) => Default.Bitmap(ch);

    public static TvfFont Tvf() => Default.Tvf();

    public static byte[] TvfBytes() => Default.TvfBytes();

    public static byte[] TtfBytes() => Default.TtfBytes();
}

/// <summary>What a <see cref="PixelFont"/> stands for; the runtime treats the first three differently.</summary>
internal enum PixelFontKind
{
    /// <summary>A text font: every character distinct, a blank U+00A0, one advance.</summary>
    Standard,
    /// <summary>See <see cref="PixelFontFixture.Computer"/>.</summary>
    Computer,
    /// <summary>See <see cref="PixelFontFixture.Display"/>.</summary>
    Display,
    /// <summary>See <see cref="PixelFontFixture.Outline"/>.</summary>
    Outline,
}

/// <summary>One size of <see cref="PixelFontFixture"/>'s font, as TVF and as TrueType with the same bitmaps.</summary>
internal sealed class PixelFont
{
    private const int Unit = 128;                       // font units per pixel: Height * 128 per em

    private const string Narrow = "fijlrtI1";          // display letters with a smaller advance
    private const int NarrowAdvance = 5;

    private readonly string _blanks;
    private readonly PixelFontKind _kind;

    public PixelFont(int width, int height, int baseline, string blanks = "", PixelFontKind kind = PixelFontKind.Standard)
    {
        if (width < 3 || height < 3 || baseline < 1 || baseline > height) throw new ArgumentOutOfRangeException(nameof(width));
        (Width, Height, Baseline) = (width, height, baseline);
        _blanks = blanks;
        _kind = kind;
        _glyphs = new(BuildGlyphs);
        _ttf = new(BuildTtf);
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Rows above the baseline.</summary>
    public int Baseline { get; }
    private int Ascent => Baseline * Unit;
    private int Descent => (Height - Baseline) * Unit;
    private bool IsClassic => Width == 8 && Height == 16 && Baseline == 13;

    private readonly Lazy<(char Ch, bool[,] Pixels)[]> _glyphs;

    /// <summary>Every mapped character with its bitmap, in code point order; space and U+00A0 are blank.</summary>
    public IReadOnlyList<(char Ch, bool[,] Pixels)> Glyphs => _glyphs.Value;

    /// <summary>The bitmap of <paramref name="ch"/>, or null when the font does not map it.</summary>
    public bool[,]? Bitmap(char ch)
    {
        foreach ((char c, bool[,] p) in _glyphs.Value) if (c == ch) return p;
        return null;
    }

    private string FamilyName => _kind switch
    {
        PixelFontKind.Computer => "TSV Computer Test",
        PixelFontKind.Display => "TSV Display Test",
        PixelFontKind.Outline => "TSV Outline Test",
        _ => "TSV Pixel Test",
    };

    private int AdvanceOf(char c) => _kind == PixelFontKind.Display && Narrow.Contains(c) ? NarrowAdvance : Width;

    private (char, bool[,])[] BuildGlyphs()
    {
        if (_kind != PixelFontKind.Standard)
        {
            var ascii = new List<(char, bool[,])> { (' ', new bool[Width, Height]) };
            for (char c = '!'; c <= '~'; c++) ascii.Add((c, _kind == PixelFontKind.Display ? Display(c) : Computer(c)));
            if (_kind != PixelFontKind.Display) ascii.Add(('\u00A0', Inverse(Computer('J'))));
            return [.. ascii];
        }
        var list = new List<(char, bool[,])> { (' ', new bool[Width, Height]), ('\u00A0', new bool[Width, Height]) };
        for (char c = '!'; c <= '~'; c++) list.Add((c, Text(c)));
        foreach (char c in PixelFontFixture.Extended) list.Add((c, Text(c)));
        foreach (char c in PixelFontFixture.Graphics) list.Add((c, Graphic(c)));
        foreach (char c in _blanks) list.Add((c, new bool[Width, Height]));
        return list.OrderBy(g => g.Item1).ToArray();
    }

    // 8x16 (the R1e.1 font): a column of ink (column 6, rows 3-12) and the code point's low 14 bits in rows 3-9, two
    // bits a row. Other sizes: a column of ink at the right (rows 1 to Height - 2) and all 16 bits of the code point
    // row by row in the columns left of it. Either way every glyph is distinct and inked.
    private bool[,] Text(char c)
    {
        var p = new bool[Width, Height];
        if (!IsClassic)
        {
            for (int y = 1; y < Height - 1; y++) p[Width - 1, y] = true;
            for (int bit = 0, at = 0; bit < 16; bit++, at++)
            {
                int x = at % (Width - 1), y = at / (Width - 1);
                if (y >= Height) throw new InvalidOperationException($"{Width}x{Height} is too small for the code");
                if ((c >> bit & 1) != 0) p[x, y] = true;
            }
            if (c is >= '0' and <= '9') p[Width - 1, Height - 1] = true;
            return p;
        }
        for (int y = 3; y <= 12; y++) p[6, y] = true;
        for (int bit = 0; bit < 14; bit++)
        {
            if ((c >> bit & 1) == 0) continue;
            int row = 3 + bit / 2, from = bit % 2 == 0 ? 0 : 3;
            for (int x = from; x < from + 3 && x < 6; x++) p[x, row] = true;
        }
        if (c is >= '0' and <= '9') p[7, 12] = true; // digits: one more mark, still distinct
        return p;
    }

    // The computer font, 8x8: a stroke of two columns at the right (rows 1-6) and the seven bits of the code as blocks of
    // 3x2 pixels left of it, two a band: large enough to stay distinct in a cell five pixels wide.
    private bool[,] Computer(char c)
    {
        var p = new bool[Width, Height];
        for (int y = 1; y < Baseline; y++) p[6, y] = p[7, y] = true;
        for (int bit = 0; bit < 7; bit++)
        {
            if ((c >> bit & 1) == 0) continue;
            int left = bit % 2 * 3, top = bit / 2 * 2;
            for (int y = top; y < Math.Min(top + 2, Baseline); y++) for (int x = left; x < left + 3; x++) p[x, y] = true;
        }
        return p;
    }

    // The computer font's picture at U+00A0: a letter in inverse video, with ink over the whole box.
    private bool[,] Inverse(bool[,] from)
    {
        var p = new bool[Width, Height];
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) p[x, y] = !from[x, y];
        return p;
    }

    // The display font, 8x16: letters and digits as the computer font, in bands three rows high; the narrow ones carry
    // their number in Narrow in three bands beside a stroke at columns 2-3. Zero is the letter O, every sign one mark.
    private bool[,] Display(char c)
    {
        if (c == '0') c = 'O';
        var p = new bool[Width, Height];
        void Block(int left, int top, int width, int height)
        {
            for (int y = top; y < top + height; y++) for (int x = left; x < left + width; x++) p[x, y] = true;
        }
        if (!char.IsAsciiLetterOrDigit(c))
        {
            Block(2, 5, 3, 5); // in the middle, where the picture of a sign is expected
            return p;
        }
        int number = Narrow.IndexOf(c);
        if (number >= 0)
        {
            Block(2, 1, 2, 12);
            for (int bit = 0; bit < 3; bit++) if ((number >> bit & 1) != 0) Block(0, 1 + bit * 4, 2, 4);
            return p;
        }
        Block(6, 1, 2, 12);
        for (int bit = 0; bit < 7; bit++) if ((c >> bit & 1) != 0) Block(bit % 2 * 3, 1 + bit / 2 * 3, 3, 3);
        return p;
    }

    // Lines half the smaller side thick (single: four pixels in 8x16) or two lines of half that (double) around it,
    // reaching the glyph box edges.
    private bool[,] Graphic(char c)
    {
        var p = new bool[Width, Height];
        void Fill(int x0, int y0, int x1, int y1)
        {
            for (int y = Math.Max(0, y0); y < Math.Min(Height, y1); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(Width, x1); x++) p[x, y] = true;
        }
        int t = Math.Max(1, Math.Min(Width, Height) / 2), d = Math.Max(1, t / 2);
        int cy = (Height - t) / 2, cx = (Width - t) / 2;  // 8x16: single rows 6-9, columns 2-5; double rows 4-5, 10-11
        void Left(bool dbl) { if (dbl) { Fill(0, cy - d, cx + t, cy); Fill(0, cy + t, cx + t, cy + t + d); } else Fill(0, cy, cx + t, cy + t); }
        void Right(bool dbl) { if (dbl) { Fill(cx, cy - d, Width, cy); Fill(cx, cy + t, Width, cy + t + d); } else Fill(cx, cy, Width, cy + t); }
        void Up(bool dbl) { if (dbl) { Fill(cx - d, 0, cx, cy + t); Fill(cx + t, 0, cx + t + d, cy + t); } else Fill(cx, 0, cx + t, cy + t); }
        void Down(bool dbl) { if (dbl) { Fill(cx - d, cy, cx, Height); Fill(cx + t, cy, cx + t + d, Height); } else Fill(cx, cy, cx + t, Height); }
        switch (c)
        {
            case '─': Left(false); Right(false); break;
            case '│': Up(false); Down(false); break;
            case '┌': Right(false); Down(false); break;
            case '┐': Left(false); Down(false); break;
            case '└': Right(false); Up(false); break;
            case '┘': Left(false); Up(false); break;
            case '├': Up(false); Down(false); Right(false); break;
            case '┤': Up(false); Down(false); Left(false); break;
            case '┬': Left(false); Right(false); Down(false); break;
            case '┴': Left(false); Right(false); Up(false); break;
            case '┼': Left(false); Right(false); Up(false); Down(false); break;
            case '═': Left(true); Right(true); break;
            case '║': Up(true); Down(true); break;
            case '╔': Right(true); Down(true); break;
            case '╗': Left(true); Down(true); break;
            case '╚': Right(true); Up(true); break;
            case '╝': Left(true); Up(true); break;
            case '╠': Up(true); Down(true); Right(true); break;
            case '╣': Up(true); Down(true); Left(true); break;
            case '╦': Left(true); Right(true); Down(true); break;
            case '╩': Left(true); Right(true); Up(true); break;
            case '╬': Left(true); Right(true); Up(true); Down(true); break;
            case '░': for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) p[x, y] = ((x / 2 + y / 2) & 3) == 0; break;
            case '▒': for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) p[x, y] = ((x / 2 + y / 2) & 1) == 0; break;
            case '▓': for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) p[x, y] = ((x / 2 + y / 2) & 3) != 0; break;
            case '█': Fill(0, 0, Width, Height); break;
            case '▀': Fill(0, 0, Width, Height / 2); break;
            case '▄': Fill(0, Height / 2, Width, Height); break;
            case '▌': Fill(0, 0, Width / 2, Height); break;
            case '▐': Fill(Width / 2, 0, Width, Height); break;
            default: throw new ArgumentOutOfRangeException(nameof(c));
        }
        return p;
    }

    // ── TVF ─────────────────────────────────────────────────────────────────

    public TvfFont Tvf()
    {
        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
        int id = 0;
        foreach ((char c, bool[,] p) in Glyphs)
        {
            glyphs[id] = TvfGlyph.Create(Width, Height, (x, y) => p[x, y]);
            unicode[c] = id++;
        }
        return FontBuilding.Create(Width, Height, Baseline, new TvfMetadata(IsClassic ? FamilyName : $"{FamilyName} {Width}x{Height}"), glyphs, unicode);
    }

    public byte[] TvfBytes() => Tvf().ToArray();

    // ── TrueType ────────────────────────────────────────────────────────────

    private readonly Lazy<byte[]> _ttf;

    /// <summary>The same bitmaps as a fixed-pitch TrueType font (outlines of pixel squares), a new copy each call.</summary>
    public byte[] TtfBytes() => (byte[])_ttf.Value.Clone();

    private byte[] BuildTtf()
    {
        // Glyph 0 is .notdef (empty); glyph i + 1 is Glyphs[i].
        var outlines = new List<byte[]> { Array.Empty<byte>() };
        var bearings = new List<int> { 0 };
        int maxPoints = 0, maxContours = 0;
        foreach ((_, bool[,] p) in Glyphs)
        {
            byte[] g = Outline(p, out int points, out int contours);
            outlines.Add(g);
            // The left side bearing is the outline's xMin: TrueType places the origin at xMin - lsb.
            bearings.Add(g.Length >= 4 ? BinaryPrimitives.ReadInt16BigEndian(g.AsSpan(2)) : 0);
            maxPoints = Math.Max(maxPoints, points);
            maxContours = Math.Max(maxContours, contours);
        }
        int glyphCount = outlines.Count;

        var glyf = new MemoryStream();
        var loca = new byte[(glyphCount + 1) * 4];
        for (int i = 0; i < glyphCount; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(i * 4), (uint)glyf.Length);
            glyf.Write(outlines[i]);
            while (glyf.Length % 4 != 0) glyf.WriteByte(0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(glyphCount * 4), (uint)glyf.Length);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cmap"] = Cmap(),
            ["glyf"] = glyf.ToArray(),
            ["head"] = Head(),
            ["hhea"] = Hhea(glyphCount),
            ["hmtx"] = Hmtx(bearings),
            ["loca"] = loca,
            ["maxp"] = Maxp(glyphCount, maxPoints, maxContours),
            ["name"] = Name(),
            ["post"] = Post(),
        };
        return Assemble(tables);
    }

    // One closed rectangle per horizontal run of ink in a row, clockwise (TrueType's filled direction).
    private byte[] Outline(bool[,] p, out int points, out int contours)
    {
        var rects = new List<(int X0, int Y0, int X1, int Y1)>();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width;)
            {
                if (!p[x, y]) { x++; continue; }
                int start = x;
                while (x < Width && p[x, y]) x++;
                // font units, y up from the baseline
                rects.Add((start * Unit, (Baseline - y - 1) * Unit, x * Unit, (Baseline - y) * Unit));
            }
        points = rects.Count * 4;
        contours = rects.Count;
        if (rects.Count == 0) return [];

        var b = new MemoryStream();
        void I16(int v) { Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteInt16BigEndian(s, (short)v); b.Write(s); }
        I16(rects.Count);
        I16(rects.Min(r => r.X0)); I16(rects.Min(r => r.Y0)); I16(rects.Max(r => r.X1)); I16(rects.Max(r => r.Y1));
        for (int i = 0; i < rects.Count; i++) I16(i * 4 + 3);
        I16(0);                                               // no instructions
        for (int i = 0; i < points; i++) b.WriteByte(0x01);   // on curve, 16-bit deltas
        var xs = new List<int>();
        var ys = new List<int>();
        foreach ((int x0, int y0, int x1, int y1) in rects)
        {
            // clockwise: bottom-left, top-left, top-right, bottom-right
            xs.AddRange([x0, x0, _kind == PixelFontKind.Outline ? x1 - Unit * 3 / 8 : x1, x1]);
            ys.AddRange([y0, y1, y1, y0]);
        }
        int last = 0;
        foreach (int x in xs) { I16(x - last); last = x; }
        last = 0;
        foreach (int y in ys) { I16(y - last); last = y; }
        return b.ToArray();
    }

    private byte[] Cmap()
    {
        // Format 4, one segment per character, then the final 0xFFFF segment.
        var codes = Glyphs.Select(g => (int)g.Ch).ToList();
        int segments = codes.Count + 1;
        var sub = new MemoryStream();
        void U16(int v) { Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)v); sub.Write(s); }
        int length = 16 + segments * 8;
        int searchRange = 2 * (1 << (int)Math.Floor(Math.Log2(segments)));
        U16(4); U16(length); U16(0);
        U16(segments * 2); U16(searchRange); U16((int)Math.Log2(searchRange / 2)); U16(segments * 2 - searchRange);
        foreach (int c in codes) U16(c);
        U16(0xFFFF);
        U16(0);
        foreach (int c in codes) U16(c);
        U16(0xFFFF);
        for (int i = 0; i < codes.Count; i++) U16((i + 1 - codes[i]) & 0xFFFF);
        U16(1);
        for (int i = 0; i < segments; i++) U16(0);
        byte[] table = sub.ToArray();

        var t = new byte[12 + table.Length];
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(0), 0);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(4), 3);   // Windows
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(6), 1);   // Unicode BMP
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(8), 12);
        table.CopyTo(t, 12);
        return t;
    }

    private byte[] Head()
    {
        var t = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(0), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(12), 0x5F0F3CF5);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(16), 0x000B);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(18), (ushort)(Height * Unit));
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(36), 0);
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(38), (short)-Descent);
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(40), (short)(Width * Unit));
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(42), (short)Ascent);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(46), 8);
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(48), 2);
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(50), 1);  // long loca
        return t;
    }

    private byte[] Hhea(int glyphs)
    {
        var t = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(0), 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(4), (short)Ascent);
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(6), (short)-Descent);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(10), (ushort)(Width * Unit));
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(16), (short)(Width * Unit));
        BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(34), (ushort)glyphs);
        return t;
    }

    private byte[] Hmtx(List<int> bearings)
    {
        var t = new byte[bearings.Count * 4];
        for (int i = 0; i < bearings.Count; i++)
        {
            int advance = i == 0 ? Width : AdvanceOf(Glyphs[i - 1].Ch); // glyph 0 is .notdef
            BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(i * 4), (ushort)(advance * Unit));
            BinaryPrimitives.WriteInt16BigEndian(t.AsSpan(i * 4 + 2), (short)bearings[i]);
        }
        return t;
    }

    private static byte[] Maxp(int glyphs, int points, int contours)
    {
        var t = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(0), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(4), (ushort)glyphs);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(6), (ushort)points);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(8), (ushort)contours);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(14), 2);
        return t;
    }

    private byte[] Name()
    {
        string family = FamilyName;
        (int Id, string Text)[] names = [(1, family), (2, "Regular"), (4, family), (6, family.Replace(" ", ""))];
        var strings = new MemoryStream();
        var t = new MemoryStream();
        void U16(int v) { Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)v); t.Write(s); }
        U16(0); U16(names.Length); U16(6 + names.Length * 12);
        foreach ((int id, string text) in names)
        {
            byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(text);
            U16(3); U16(1); U16(0x0409); U16(id); U16(utf16.Length); U16((int)strings.Length);
            strings.Write(utf16);
        }
        t.Write(strings.ToArray());
        return t.ToArray();
    }

    private byte[] Post()
    {
        var t = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(0), 0x00030000);
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(12), _kind == PixelFontKind.Display ? 0u : 1u);    // isFixedPitch
        return t;
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        int count = tables.Count;
        int searchRange = 16 * (1 << (int)Math.Floor(Math.Log2(count)));
        var o = new MemoryStream();
        void U16(int v) { Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)v); o.Write(s); }
        void U32(uint v) { Span<byte> s = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(s, v); o.Write(s); }
        U32(0x00010000); U16(count); U16(searchRange); U16((int)Math.Log2(searchRange / 16)); U16(count * 16 - searchRange);
        uint offset = (uint)(12 + count * 16);
        var placed = new List<byte[]>();
        foreach ((string tag, byte[] data) in tables)
        {
            o.Write(Encoding.ASCII.GetBytes(tag));
            U32(Checksum(data));
            U32(offset);
            U32((uint)data.Length);
            offset += (uint)((data.Length + 3) & ~3);
            placed.Add(data);
        }
        foreach (byte[] data in placed)
        {
            o.Write(data);
            while (o.Length % 4 != 0) o.WriteByte(0);
        }
        return o.ToArray();
    }

    private static uint Checksum(byte[] data)
    {
        uint sum = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            uint word = 0;
            for (int k = 0; k < 4; k++) word = word << 8 | (i + k < data.Length ? data[i + k] : 0u);
            sum += word;
        }
        return sum;
    }
}
