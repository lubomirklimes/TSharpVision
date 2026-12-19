using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>
/// Block elements (U+2580-U+259F without the shades): integer masks of the cell. A fraction k/8 of a side n starts or
/// ends at boundary(n, k) = floor(n*k/8), rounded up when the remainder is more than half of 8 (so ties round down).
/// Upper and lower parts of the same fraction are each other's complement; a fraction is exact only when n*k is a
/// multiple of 8, and the generator says so instead of claiming exact coverage.
/// </summary>
internal static class BlockElements
{
    // Each element: (left, top, right, bottom) in eighths of the cell, or quadrant masks.
    private static readonly SortedDictionary<int, (int X0, int Y0, int X1, int Y1)[]> s_shapes = Build();

    public static IReadOnlyCollection<int> Supported => s_shapes.Keys;

    public static bool Supports(int scalar) => s_shapes.ContainsKey(scalar);

    private static SortedDictionary<int, (int, int, int, int)[]> Build()
    {
        var shapes = new SortedDictionary<int, (int, int, int, int)[]>
        {
            [0x2580] = [(0, 0, 8, 4)], // ▀ upper half
            [0x2588] = [(0, 0, 8, 8)], // █ full
            [0x258C] = [(0, 0, 4, 8)], // ▌ left half
            [0x2590] = [(4, 0, 8, 8)], // ▐ right half
            [0x2594] = [(0, 0, 8, 1)], // ▔ upper eighth
            [0x2595] = [(7, 0, 8, 8)], // ▕ right eighth
        };
        for (int k = 1; k <= 7; k++) shapes[0x2580 + k] = [(0, 8 - k, 8, 8)]; // ▁..▇ lower k/8
        for (int k = 1; k <= 7; k++) shapes[0x2590 - k] = [(0, 0, k, 8)]; // ▏..▉ left k/8 (U+258F = 1/8)
        (int, int, int, int) ul = (0, 0, 4, 4), ur = (4, 0, 8, 4), ll = (0, 4, 4, 8), lr = (4, 4, 8, 8);
        shapes[0x2596] = [ll];
        shapes[0x2597] = [lr];
        shapes[0x2598] = [ul];
        shapes[0x2599] = [ul, ll, lr];
        shapes[0x259A] = [ul, lr];
        shapes[0x259B] = [ul, ur, ll];
        shapes[0x259C] = [ul, ur, lr];
        shapes[0x259D] = [ur];
        shapes[0x259E] = [ur, ll];
        shapes[0x259F] = [ur, ll, lr];
        return shapes;
    }

    /// <summary>Where the boundary k/8 of a side of n pixels falls.</summary>
    public static int Boundary(int n, int k)
    {
        int whole = n * k / 8, remainder = n * k % 8;
        return remainder > 4 ? whole + 1 : whole;
    }

    public static bool IsExact(int n, int k) => n * k % 8 == 0;

    /// <summary>The glyph and notes (inexact fractions); refused when a part would be empty in this cell.</summary>
    public static (TvfGlyph Glyph, IReadOnlyList<string> Notes) Generate(int scalar, int width, int height)
    {
        if (!s_shapes.TryGetValue(scalar, out var parts))
            throw new GlyphOperationException("unsupported", $"U+{scalar:X4} is not a block element this generator draws.");
        var notes = new List<string>();
        var canvas = new Canvas(width, height);
        foreach ((int x0, int y0, int x1, int y1) in parts)
        {
            int left = Boundary(width, x0), right = Boundary(width, x1), top = Boundary(height, y0), bottom = Boundary(height, y1);
            if (right <= left || bottom <= top)
                throw new GlyphOperationException("unsupported", $"U+{scalar:X4}: a {Fraction(x1 - x0)}x{Fraction(y1 - y0)} part is empty in a {width}x{height} cell.");
            canvas.Fill(left, top, right - left, bottom - top);
            foreach ((int n, int k, string side) in new[] { (width, x0, "column"), (width, x1, "column"), (height, y0, "row"), (height, y1, "row") })
                if (!IsExact(n, k)) notes.Add($"the {k}/8 {side} boundary of {n} pixels is rounded to {Boundary(n, k)}; coverage is approximate");
        }
        return (canvas.ToGlyph(), notes.Distinct().ToList());
    }

    private static string Fraction(int eighths) => eighths == 8 ? "1" : $"{eighths}/8";

    /// <summary>
    /// Consistency checks of the generated set: complementary pairs, equal neighbours, monotonic fractions.
    /// </summary>
    public static IReadOnlyList<string> CheckSet(Func<int, TvfGlyph?> glyphOf)
    {
        var problems = new List<string>();
        void Complement(int a, int b, string what)
        {
            if (glyphOf(a) is not { } ga || glyphOf(b) is not { } gb) return;
            if (Bitmaps.Overlap(ga, gb) != 0 || Bitmaps.Count(ga) + Bitmaps.Count(gb) != ga.Width * ga.Height)
                problems.Add($"U+{a:X4} and U+{b:X4} are not complementary ({what})");
        }
        Complement(0x2580, 0x2584, "upper and lower half");
        Complement(0x258C, 0x2590, "left and right half");
        Complement(0x2594, 0x2587, "upper eighth and lower seven eighths");
        Complement(0x2589, 0x2595, "left seven eighths and right eighth");
        Complement(0x2598, 0x259F, "quadrant and its complement");
        Complement(0x259D, 0x2599, "quadrant and its complement");
        Complement(0x2596, 0x259C, "quadrant and its complement");
        Complement(0x2597, 0x259B, "quadrant and its complement");
        Complement(0x259A, 0x259E, "diagonal pairs");
        for (int k = 1; k < 8; k++)
        {
            int lower = 0x2580 + k, nextLower = k == 7 ? 0x2588 : 0x2581 + k;
            if (glyphOf(lower) is { } a && glyphOf(nextLower) is { } b && Bitmaps.Count(a) == Bitmaps.Count(b))
                problems.Add($"U+{lower:X4} and U+{nextLower:X4} have the same ink: the cell is too small to tell {k}/8 from {k + 1}/8");
        }
        return problems;
    }
}

/// <summary>A shade pattern: a tile repeated over the cell from a phase.</summary>
internal sealed record ShadePattern(string Name, TvfGlyph Tile, int PhaseX = 0, int PhaseY = 0)
{
    public double Density => (double)Bitmaps.Count(Tile) / (Tile.Width * Tile.Height);
}

/// <summary>
/// The shades ░ ▒ ▓ (U+2591-U+2593). A shade is a tile repeated over the cell; when the tile divides the cell, cells
/// placed side by side and one above the other continue the pattern without a seam. Light defaults to 1/4 ink, medium
/// to a 1/2 checkerboard, dark to the inverse of light; a tile and phase can be given.
/// </summary>
internal static class Shades
{
    public const int Light = 0x2591, Medium = 0x2592, Dark = 0x2593;

    public static readonly int[] Supported = [Light, Medium, Dark];

    public static bool Supports(int scalar) => scalar is >= Light and <= Dark;

    /// <summary>The default tiles, in order of preference, for each shade.</summary>
    public static IReadOnlyList<string> DefaultTiles(int scalar) => scalar switch
    {
        Light => ["#.../..#.", "#./.."],
        Medium => ["#./.#"],
        Dark => [".###/##.#", ".#/##"],
        _ => [],
    };

    public static ShadePattern Parse(string name, string art, int phaseX = 0, int phaseY = 0)
    {
        TvfGlyph tile = Bitmaps.Piece(art.Split('/'));
        if (tile.Width > 16 || tile.Height > 16)
            throw new GlyphOperationException("invalid-operation", "A shade tile is at most 16x16.");
        return new ShadePattern(name, tile, phaseX, phaseY);
    }

    /// <summary>
    /// The default pattern of a shade for a cell: the first default tile that divides it; with allowSeam, the first
    /// default tile when none divides it (the seam is then reported by <see cref="Generate"/>).
    /// </summary>
    public static ShadePattern Choose(int scalar, int width, int height, bool allowSeam = false)
    {
        foreach (string art in DefaultTiles(scalar))
        {
            ShadePattern pattern = Parse(Name(scalar), art);
            if (width % pattern.Tile.Width == 0 && height % pattern.Tile.Height == 0) return pattern;
        }
        if (allowSeam) return Parse(Name(scalar), DefaultTiles(scalar).First());
        throw new GlyphOperationException("incompatible-geometry",
            $"No default {Name(scalar)} shade tile divides a {width}x{height} cell; give a tile, or allow a seam.");
    }

    public static string Name(int scalar) => scalar switch { Light => "light", Medium => "medium", Dark => "dark", _ => $"U+{scalar:X4}" };

    /// <summary>The cell filled with a pattern; with allowSeam false a tile that does not divide the cell is refused.</summary>
    public static (TvfGlyph Glyph, IReadOnlyList<string> Notes) Generate(ShadePattern pattern, int width, int height, bool allowSeam = false)
    {
        var notes = new List<string>();
        TvfGlyph tile = pattern.Tile;
        bool divides = width % tile.Width == 0 && height % tile.Height == 0;
        if (!divides)
        {
            if (!allowSeam)
                throw new GlyphOperationException("incompatible-geometry",
                    $"A {tile.Width}x{tile.Height} tile does not divide a {width}x{height} cell: neighbouring cells would show a seam.");
            notes.Add($"the {tile.Width}x{tile.Height} tile does not divide the cell; neighbouring cells show a seam");
        }
        int px = Mod(pattern.PhaseX, tile.Width), py = Mod(pattern.PhaseY, tile.Height);
        TvfGlyph glyph = TvfGlyph.Create(width, height, (x, y) => tile[(x + px) % tile.Width, (y + py) % tile.Height]);
        return (glyph, notes);
    }

    private static int Mod(int a, int n) => ((a % n) + n) % n;

    /// <summary>The share of ink in a glyph.</summary>
    public static double Density(TvfGlyph glyph) => (double)Bitmaps.Count(glyph) / (glyph.Width * glyph.Height);

    /// <summary>Whether a glyph tiles without a seam horizontally (its pattern continues across the right edge) and vertically.</summary>
    public static (bool Horizontal, bool Vertical) Tiles(TvfGlyph glyph, TvfGlyph tile)
    {
        // Copies of the glyph side by side continue the pattern when the repeated row keeps the tile's period across
        // the seam: every pixel equals the one a tile width further on, wrapping into the next copy.
        bool h = true, v = true;
        for (int y = 0; y < glyph.Height && h; y++)
            for (int x = 0; x < glyph.Width && h; x++)
                if (glyph[x, y] != glyph[(x + tile.Width) % glyph.Width, y]) h = false;
        for (int x = 0; x < glyph.Width && v; x++)
            for (int y = 0; y < glyph.Height && v; y++)
                if (glyph[x, y] != glyph[x, (y + tile.Height) % glyph.Height]) v = false;
        return (h, v);
    }

    /// <summary>The checks of a generated set: increasing density, light and dark complementary.</summary>
    public static IReadOnlyList<string> CheckSet(Func<int, TvfGlyph?> glyphOf)
    {
        var problems = new List<string>();
        TvfGlyph? l = glyphOf(Light), m = glyphOf(Medium), d = glyphOf(Dark);
        if (l != null && m != null && Density(l) >= Density(m)) problems.Add("light is not lighter than medium");
        if (m != null && d != null && Density(m) >= Density(d)) problems.Add("medium is not lighter than dark");
        if (l != null && d != null && Bitmaps.SameSize(l, d) && Bitmaps.Overlap(l, d) != 0)
            problems.Add("light and dark overlap; they are not complementary");
        else if (l != null && d != null && Bitmaps.SameSize(l, d) && Bitmaps.Count(l) + Bitmaps.Count(d) != l.Width * l.Height)
            problems.Add("light and dark do not cover the cell together; they are not complementary");
        return problems;
    }
}

/// <summary>Settings of the symbol generator.</summary>
/// <param name="Margin">Paper pixels between the symbol and the cell edge across its axis.</param>
/// <param name="Stroke">Line thickness in pixels; 0 takes the light box line.</param>
/// <param name="Head">Arrowhead length along the shaft; 0 derives it from the cell.</param>
/// <param name="Axis">The row of horizontal symbols (column of vertical ones); null takes the light box line's.</param>
internal sealed record SymbolOptions(int Margin = 0, int Stroke = 0, int Head = 0, int? Axis = null);

/// <summary>
/// Arrows, double arrows, triangles and simple rectangles, drawn from parameters on the box-line axis so they sit
/// on the same line as the frame characters around them.
/// </summary>
internal static class Symbols
{
    public static readonly int[] Supported =
    [
        0x2190, 0x2191, 0x2192, 0x2193, 0x2194, 0x2195, // ← ↑ → ↓ ↔ ↕
        0x25A0, 0x25A1, 0x25AA, 0x25AB, 0x25AC, 0x25AD, // ■ □ ▪ ▫ ▬ ▭
        0x25B2, 0x25BA, 0x25BC, 0x25C4, // ▲ ► ▼ ◄
    ];

    public static bool Supports(int scalar) => Array.IndexOf(Supported, scalar) >= 0;

    public static (TvfGlyph Glyph, IReadOnlyList<string> Notes) Generate(int scalar, int width, int height, int baseline, BoxGeometry geometry, SymbolOptions? options = null)
    {
        options ??= new SymbolOptions();
        int limit = Math.Max(width, height);
        if (options.Margin < 0 || options.Margin > limit || options.Stroke < 0 || options.Stroke > limit || options.Head < 0 || options.Head > limit
            || options.Axis is < 0 || options.Axis >= limit)
            throw new GlyphOperationException("invalid-operation", $"Symbol margin, stroke and head must be 0 to {limit}, and the axis inside the cell.");
        var notes = new List<string>();
        int stroke = options.Stroke > 0 ? options.Stroke : -1;
        int row = options.Axis ?? geometry.LightRows[0], column = options.Axis ?? geometry.LightColumns[0];
        int th = stroke > 0 ? stroke : geometry.LightRows.Length, tv = stroke > 0 ? stroke : geometry.LightColumns.Length;
        int m = options.Margin;
        var c = new Canvas(width, height);
        switch (scalar)
        {
            case 0x2190 or 0x2192 or 0x2194:
            {
                int length = width - 2 * m, head = Head(options, length, height, th);
                Need(length >= head + 1 && head >= 2, scalar, width, height, "too narrow for a shaft and a head");
                c.Fill(m, row, length, th);
                if (scalar != 0x2192) Arrowhead(c, m, row, th, head, -1, horizontal: true);
                if (scalar != 0x2190) Arrowhead(c, width - 1 - m, row, th, head, +1, horizontal: true);
                break;
            }
            case 0x2191 or 0x2193 or 0x2195:
            {
                int length = height - 2 * m, head = Head(options, length, width, tv);
                Need(length >= head + 1 && head >= 2, scalar, width, height, "too short for a shaft and a head");
                c.Fill(column, m, tv, length);
                if (scalar != 0x2193) Arrowhead(c, column, m, tv, head, -1, horizontal: false);
                if (scalar != 0x2191) Arrowhead(c, column, height - 1 - m, tv, head, +1, horizontal: false);
                break;
            }
            case 0x25B2 or 0x25BC:
            {
                // A triangle as wide as the cell less the margins, rows widening by one pixel per side.
                int half = (width - 2 * m - tv) / 2;
                Need(half >= 1, scalar, width, height, "too narrow for a triangle");
                int rows = half + 1;
                Need(rows <= height, scalar, width, height, "too short for a triangle");
                int top = Math.Clamp(row + th / 2 - rows / 2, 0, height - rows);
                for (int i = 0; i < rows; i++)
                {
                    int y = scalar == 0x25B2 ? top + i : top + rows - 1 - i;
                    c.Fill(column - i, y, tv + 2 * i, 1);
                }
                break;
            }
            case 0x25BA or 0x25C4:
            {
                int half = Math.Min((height - 2 * m - th) / 2, width - 2 * m - 1);
                Need(half >= 1, scalar, width, height, "too small for a triangle");
                int columns = half + 1, left = Math.Clamp((width - columns) / 2, 0, width - columns);
                for (int i = 0; i < columns; i++)
                {
                    int x = scalar == 0x25BA ? left + i : left + columns - 1 - i;
                    int grow = half - i;
                    c.Fill(x, row - grow, 1, th + 2 * grow);
                }
                break;
            }
            case 0x25A0 or 0x25A1 or 0x25AA or 0x25AB:
            {
                bool small = scalar is 0x25AA or 0x25AB;
                int side = Math.Min(width - 2 * Math.Max(m, 1), height - 2 * Math.Max(m, 1));
                if (small) side = Math.Max(2, side / 2);
                Need(side >= (scalar is 0x25A1 or 0x25AB ? 3 : 2), scalar, width, height, "too small for a square");
                int x0 = (width - side) / 2, y0 = Math.Clamp(row + th / 2 - side / 2, 0, height - side);
                Rectangle(c, x0, y0, side, side, filled: scalar is 0x25A0 or 0x25AA);
                notes.Add($"a {side}x{side} square");
                break;
            }
            case 0x25AC or 0x25AD:
            {
                int w = width - 2 * Math.Max(m, 0), h = Math.Max(scalar == 0x25AD ? 3 : 2, height / 4);
                Need(w >= 3 && h <= height, scalar, width, height, "too small for a rectangle");
                int y0 = Math.Clamp(row + th / 2 - h / 2, 0, height - h);
                Rectangle(c, Math.Max(m, 0), y0, w, h, filled: scalar == 0x25AC);
                break;
            }
            default:
                throw new GlyphOperationException("unsupported", $"U+{scalar:X4} is not a symbol this generator draws.");
        }
        if (c.Outside > 0) throw new GlyphOperationException("clipping", $"U+{scalar:X4}: {c.Outside} pixel(s) fall outside the cell.");
        _ = baseline;
        return (c.ToGlyph(), notes);
    }

    private static int Head(SymbolOptions options, int length, int across, int thickness)
    {
        if (options.Head > 0) return options.Head;
        int byAcross = (across - thickness) / 2 + 1;
        return Math.Max(2, Math.Min(byAcross, length / 2));
    }

    // An arrowhead with its tip at (x, y) along the axis, opening back towards the shaft over `head` steps.
    private static void Arrowhead(Canvas c, int tipX, int tipY, int thickness, int head, int direction, bool horizontal)
    {
        for (int i = 0; i < head; i++)
        {
            if (horizontal)
            {
                int x = tipX - direction * i;
                c.Fill(x, tipY - i, 1, thickness + 2 * i);
            }
            else
            {
                int y = tipY - direction * i;
                c.Fill(tipX - i, y, thickness + 2 * i, 1);
            }
        }
    }

    private static void Rectangle(Canvas c, int x, int y, int w, int h, bool filled)
    {
        if (filled)
        {
            c.Fill(x, y, w, h);
            return;
        }
        c.Fill(x, y, w, 1);
        c.Fill(x, y + h - 1, w, 1);
        c.Fill(x, y, 1, h);
        c.Fill(x + w - 1, y, 1, h);
    }

    private static void Need(bool condition, int scalar, int width, int height, string why)
    {
        if (!condition) throw new GlyphOperationException("unsupported", $"U+{scalar:X4}: a {width}x{height} cell is {why}.");
    }
}
