using System.Globalization;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>The style of one arm of a box-drawing glyph.</summary>
internal enum LineStyle : byte { None = 0, Light = 1, Double = 2, Heavy = 3 }

/// <summary>The four arms of a box-drawing glyph: which directions it connects to, and with which line.</summary>
internal readonly record struct Arms(LineStyle Left, LineStyle Right, LineStyle Up, LineStyle Down)
{
    public bool HasDouble => Left == LineStyle.Double || Right == LineStyle.Double || Up == LineStyle.Double || Down == LineStyle.Double;

    public bool HasHeavy => Left == LineStyle.Heavy || Right == LineStyle.Heavy || Up == LineStyle.Heavy || Down == LineStyle.Heavy;

    public override string ToString() => $"L{Code(Left)} R{Code(Right)} U{Code(Up)} D{Code(Down)}";

    private static char Code(LineStyle style) => style switch { LineStyle.Light => 's', LineStyle.Double => 'd', LineStyle.Heavy => 'h', _ => '-' };
}

/// <summary>
/// Where the lines of a box-drawing family run in the cell: the rows of the horizontal lines and the columns of the
/// vertical ones, for the light (single), heavy and double styles. Measured from a font's own line glyphs or given.
/// </summary>
internal sealed record BoxGeometry(int Width, int Height, int[] LightRows, int[] LightColumns, int[] HeavyRows, int[] HeavyColumns,
    int[] UpperRows, int[] LowerRows, int[] LeftColumns, int[] RightColumns)
{
    /// <summary>The explicit settings of the default geometry; null takes the derived value.</summary>
    /// <param name="Row">The first row of the light horizontal line.</param>
    /// <param name="Column">The first column of the light vertical line.</param>
    /// <param name="Rows">The light horizontal line's thickness in rows.</param>
    /// <param name="Columns">The light vertical line's thickness in columns.</param>
    /// <param name="Gap">Paper rows (and columns) between the two lines of a double line.</param>
    /// <param name="Heavy">How many times the light thickness a heavy line is.</param>
    internal sealed record Settings(int? Row = null, int? Column = null, int? Rows = null, int? Columns = null, int? Gap = null, int Heavy = 2);

    /// <summary>
    /// The geometry of a cell: lines centered, one pixel per 16 rows (horizontal) or 8 columns (vertical), doubles
    /// centered on the light line with one paper pixel between, heavy twice the light thickness. Each value can be set.
    /// </summary>
    public static BoxGeometry Default(int width, int height, Settings? settings = null)
    {
        settings ??= new Settings();
        Check(width, height, settings);
        int th = settings.Rows ?? Math.Max(1, height / 16), tv = settings.Columns ?? Math.Max(1, width / 8);
        int gapRows = settings.Gap ?? Math.Max(1, height / 16), gapColumns = settings.Gap ?? Math.Max(1, width / 8);
        int row = settings.Row ?? (height - th) / 2, column = settings.Column ?? (width - tv) / 2;
        return Around(width, height, Range(row, th), Range(column, tv), gapRows, gapColumns, settings.Heavy);
    }

    // Explicit settings are untrusted (command line, manifest, recipe): every one must describe lines inside the cell.
    private static void Check(int width, int height, Settings settings)
    {
        static void In(int? value, int min, int max, string what)
        {
            if (value is { } v && (v < min || v > max))
                throw new GlyphOperationException("invalid-operation", $"The {what} must be {min} to {max} for this cell, not {v}.");
        }
        In(settings.Rows, 1, height, "line thickness in rows");
        In(settings.Columns, 1, width, "line thickness in columns");
        In(settings.Row, 0, height - 1, "line row");
        In(settings.Column, 0, width - 1, "line column");
        In(settings.Gap, 0, Math.Max(width, height), "double-line gap");
        In(settings.Heavy, 1, 8, "heavy multiple");
    }

    // Doubles and heavies derived around given light lines.
    private static BoxGeometry Around(int width, int height, int[] rows, int[] columns, int gapRows, int gapColumns, int heavy)
    {
        int th = rows.Length, tv = columns.Length;
        int doubleTop = rows[0] + (th - (2 * th + gapRows)) / 2;
        int doubleLeft = columns[0] + (tv - (2 * tv + gapColumns)) / 2;
        int hh = th * heavy, hv = tv * heavy;
        return new BoxGeometry(width, height, rows, columns,
            Range(rows[0] - (hh - th) / 2, hh), Range(columns[0] - (hv - tv) / 2, hv),
            Range(doubleTop, th), Range(doubleTop + th + gapRows, th), Range(doubleLeft, tv), Range(doubleLeft + tv + gapColumns, tv));
    }

    /// <summary>
    /// The geometry measured from a font's own lines: ─ │ for the light line, ═ ║ for the double one and ━ ┃ for the
    /// heavy one. What the font lacks is derived around what it has; what it has must be straight lines across the
    /// cell, or the default is used and the reason is returned.
    /// </summary>
    public static (BoxGeometry Geometry, IReadOnlyList<string> Notes) Measure(TvfFont font, Settings? settings = null)
    {
        var notes = new List<string>();
        int w = font.Width, h = font.Height;
        if (settings != null) Check(w, h, settings);
        BoxGeometry fallback = Default(w, h, settings);
        int[]? lightRows = Lines(font, '─', horizontal: true, notes), lightColumns = Lines(font, '│', horizontal: false, notes);
        if (lightRows is not { Length: > 0 } || lightColumns is not { Length: > 0 } || Runs(lightRows).Count != 1 || Runs(lightColumns).Count != 1)
        {
            notes.Add("the font has no straight ─ and │ to measure; the default geometry is used");
            return (fallback, notes);
        }
        BoxGeometry around = Around(w, h, lightRows, lightColumns, settings?.Gap ?? Math.Max(1, h / 16), settings?.Gap ?? Math.Max(1, w / 8), settings?.Heavy ?? 2);
        notes.Add($"light lines measured from ─ │: rows {Text(lightRows)}, columns {Text(lightColumns)}");
        int[]? doubleRows = Lines(font, '═', true, notes), doubleColumns = Lines(font, '║', false, notes);
        if (doubleRows != null && doubleColumns != null && Runs(doubleRows).Count == 2 && Runs(doubleColumns).Count == 2)
        {
            around = around with
            {
                UpperRows = Runs(doubleRows)[0], LowerRows = Runs(doubleRows)[1], LeftColumns = Runs(doubleColumns)[0], RightColumns = Runs(doubleColumns)[1],
            };
            notes.Add($"double lines measured from ═ ║: rows {Text(doubleRows)}, columns {Text(doubleColumns)}");
        }
        else notes.Add("no two-line ═ and ║ to measure; double lines derived around the light line");
        int[]? heavyRows = Lines(font, '━', true, notes), heavyColumns = Lines(font, '┃', false, notes);
        if (heavyRows != null && heavyColumns != null && Runs(heavyRows).Count == 1 && Runs(heavyColumns).Count == 1)
        {
            around = around with { HeavyRows = heavyRows, HeavyColumns = heavyColumns };
            notes.Add($"heavy lines measured from ━ ┃: rows {Text(heavyRows)}, columns {Text(heavyColumns)}");
        }
        return (around, notes);
    }

    // The rows (or columns) of a straight line glyph that crosses the whole cell, or null.
    private static int[]? Lines(TvfFont font, int scalar, bool horizontal, List<string> notes)
    {
        if (font.GetGlyph(scalar) is not { } glyph) return null;
        int across = horizontal ? glyph.Height : glyph.Width, along = horizontal ? glyph.Width : glyph.Height;
        var lines = new List<int>();
        for (int i = 0; i < across; i++)
        {
            int ink = 0;
            for (int j = 0; j < along; j++) if (horizontal ? glyph[j, i] : glyph[i, j]) ink++;
            if (ink == along) lines.Add(i);
            else if (ink > 0)
            {
                notes.Add($"U+{scalar:X4} is not straight lines across the cell; it was not measured");
                return null;
            }
        }
        return [.. lines];
    }

    private static List<int[]> Runs(int[] values)
    {
        var runs = new List<int[]>();
        var current = new List<int>();
        foreach (int v in values)
        {
            if (current.Count > 0 && v != current[^1] + 1)
            {
                runs.Add([.. current]);
                current.Clear();
            }
            current.Add(v);
        }
        if (current.Count > 0) runs.Add([.. current]);
        return runs;
    }

    private static int[] Range(int start, int count) => [.. Enumerable.Range(start, Math.Max(0, count))];

    private static string Text(int[] values) => string.Join("+", Runs(values).Select(r => r.Length == 1 ? $"{r[0]}" : $"{r[0]}-{r[^1]}"));

    public string Describe() => $"{Width}x{Height}: light rows {Text(LightRows)} columns {Text(LightColumns)}; heavy rows {Text(HeavyRows)} "
        + $"columns {Text(HeavyColumns)}; double rows {Text(UpperRows)}+{Text(LowerRows)} columns {Text(LeftColumns)}+{Text(RightColumns)}";

    /// <summary>Why this geometry cannot draw a style in this cell; empty when it can. Light lines are always required.</summary>
    public IReadOnlyList<string> Problems(LineStyle style)
    {
        var problems = new List<string>();
        void Inside(int[] values, int limit, string what)
        {
            if (values.Length == 0) problems.Add($"{what} is empty");
            else if (values[0] < 0 || values[^1] >= limit) problems.Add($"{what} ({Text(values)}) is outside the cell (0-{limit - 1})");
        }
        Inside(LightRows, Height, "the light horizontal line");
        Inside(LightColumns, Width, "the light vertical line");
        if (style == LineStyle.Double)
        {
            Inside(UpperRows, Height, "the upper double line");
            Inside(LowerRows, Height, "the lower double line");
            Inside(LeftColumns, Width, "the left double line");
            Inside(RightColumns, Width, "the right double line");
            if (problems.Count == 0 && LowerRows[0] - UpperRows[^1] < 2)
                problems.Add($"the two horizontal lines of a double line need a paper row between them; {Height} rows leave none");
            if (problems.Count == 0 && RightColumns[0] - LeftColumns[^1] < 2)
                problems.Add($"the two vertical lines of a double line need a paper column between them; {Width} columns leave none");
        }
        if (style == LineStyle.Heavy)
        {
            Inside(HeavyRows, Height, "the heavy horizontal line");
            Inside(HeavyColumns, Width, "the heavy vertical line");
            if (problems.Count == 0 && (HeavyRows.Length <= LightRows.Length || HeavyColumns.Length <= LightColumns.Length))
                problems.Add("a heavy line would be no thicker than a light one in this cell");
        }
        return problems;
    }
}

/// <summary>
/// The topology-based box-drawing generator. A glyph is its four arms; one rule draws every supported piece from the
/// geometry, so corners, junctions and crossings of one family meet at the cell edges. Each result is validated: its
/// edges carry exactly the lines its arms promise, no pixel lies off a line, and its pieces are connected.
/// </summary>
internal static class BoxDrawing
{
    private const LineStyle N = LineStyle.None, L = LineStyle.Light, D = LineStyle.Double, H = LineStyle.Heavy;

    private static readonly SortedDictionary<int, Arms> s_arms = Build();

    /// <summary>Every supported character, ascending.</summary>
    public static IReadOnlyCollection<int> Supported => s_arms.Keys;

    public static bool Supports(int scalar) => s_arms.ContainsKey(scalar);

    public static Arms ArmsOf(int scalar) => s_arms[scalar];

    private static SortedDictionary<int, Arms> Build()
    {
        var arms = new SortedDictionary<int, Arms>
        {
            ['─'] = new(L, L, N, N), ['━'] = new(H, H, N, N), ['│'] = new(N, N, L, L), ['┃'] = new(N, N, H, H),
            ['╴'] = new(L, N, N, N), ['╵'] = new(N, N, L, N), ['╶'] = new(N, L, N, N), ['╷'] = new(N, N, N, L),
            ['╸'] = new(H, N, N, N), ['╹'] = new(N, N, H, N), ['╺'] = new(N, H, N, N), ['╻'] = new(N, N, N, H),
            ['╼'] = new(L, H, N, N), ['╽'] = new(N, N, L, H), ['╾'] = new(H, L, N, N), ['╿'] = new(N, N, H, L),
            ['═'] = new(D, D, N, N), ['║'] = new(N, N, D, D),
            ['╒'] = new(N, D, N, L), ['╓'] = new(N, L, N, D), ['╔'] = new(N, D, N, D),
            ['╕'] = new(D, N, N, L), ['╖'] = new(L, N, N, D), ['╗'] = new(D, N, N, D),
            ['╘'] = new(N, D, L, N), ['╙'] = new(N, L, D, N), ['╚'] = new(N, D, D, N),
            ['╛'] = new(D, N, L, N), ['╜'] = new(L, N, D, N), ['╝'] = new(D, N, D, N),
            ['╞'] = new(N, D, L, L), ['╟'] = new(N, L, D, D), ['╠'] = new(N, D, D, D),
            ['╡'] = new(D, N, L, L), ['╢'] = new(L, N, D, D), ['╣'] = new(D, N, D, D),
            ['╤'] = new(D, D, N, L), ['╥'] = new(L, L, N, D), ['╦'] = new(D, D, N, D),
            ['╧'] = new(D, D, L, N), ['╨'] = new(L, L, D, N), ['╩'] = new(D, D, D, N),
            ['╪'] = new(D, D, L, L), ['╫'] = new(L, L, D, D), ['╬'] = new(D, D, D, D),
        };
        // U+250C-251B: corners down-right, down-left, up-right, up-left; each light/light, horizontal heavy,
        // vertical heavy, heavy/heavy.
        (bool Right, bool Down)[] corners = [(true, true), (false, true), (true, false), (false, false)];
        (LineStyle H, LineStyle V)[] cornerStyles = [(L, L), (H, L), (L, H), (H, H)];
        for (int c = 0; c < 4; c++)
            for (int s = 0; s < 4; s++)
            {
                (bool right, bool down) = corners[c];
                (LineStyle hs, LineStyle vs) = cornerStyles[s];
                arms[0x250C + c * 4 + s] = new(right ? N : hs, right ? hs : N, down ? N : vs, down ? vs : N);
            }
        // U+251C-252B: a vertical line with an arm right, then left; side, up, down.
        (LineStyle S, LineStyle U, LineStyle D)[] tees =
            [(L, L, L), (H, L, L), (L, H, L), (L, L, H), (L, H, H), (H, H, L), (H, L, H), (H, H, H)];
        for (int side = 0; side < 2; side++)
            for (int s = 0; s < 8; s++)
            {
                (LineStyle a, LineStyle u, LineStyle d) = tees[s];
                arms[0x251C + side * 8 + s] = new(side == 1 ? a : N, side == 0 ? a : N, u, d);
            }
        // U+252C-253B: a horizontal line with an arm down, then up; left, right, stem.
        (LineStyle Le, LineStyle R, LineStyle T)[] stems =
            [(L, L, L), (H, L, L), (L, H, L), (H, H, L), (L, L, H), (H, L, H), (L, H, H), (H, H, H)];
        for (int up = 0; up < 2; up++)
            for (int s = 0; s < 8; s++)
            {
                (LineStyle le, LineStyle r, LineStyle t) = stems[s];
                arms[0x252C + up * 8 + s] = new(le, r, up == 1 ? t : N, up == 0 ? t : N);
            }
        // U+253C-254B: crossings; left, right, up, down.
        (LineStyle, LineStyle, LineStyle, LineStyle)[] crosses =
        [
            (L, L, L, L), (H, L, L, L), (L, H, L, L), (H, H, L, L), (L, L, H, L), (L, L, L, H), (L, L, H, H), (H, L, H, L),
            (L, H, H, L), (H, L, L, H), (L, H, L, H), (H, H, H, L), (H, H, L, H), (H, L, H, H), (L, H, H, H), (H, H, H, H),
        ];
        for (int i = 0; i < 16; i++)
        {
            (LineStyle le, LineStyle r, LineStyle u, LineStyle d) = crosses[i];
            arms[0x253C + i] = new(le, r, u, d);
        }
        return arms;
    }

    /// <summary>The glyph of one supported character, and the problems its validation found (empty: valid).</summary>
    /// <exception cref="GlyphOperationException">Not supported, or the geometry cannot draw its styles in this cell.</exception>
    public static (TvfGlyph Glyph, IReadOnlyList<string> Problems) Generate(int scalar, BoxGeometry geometry)
    {
        if (!s_arms.TryGetValue(scalar, out Arms arms))
            throw new GlyphOperationException("unsupported", $"U+{scalar:X4} is not a box-drawing character this generator draws.");
        return Generate(arms, geometry, $"U+{scalar:X4}");
    }

    public static (TvfGlyph Glyph, IReadOnlyList<string> Problems) Generate(Arms arms, BoxGeometry geometry, string name)
    {
        if (arms.HasDouble && arms.HasHeavy)
            throw new GlyphOperationException("unsupported", $"{name}: heavy and double lines are not combined.");
        foreach (LineStyle style in new[] { LineStyle.Light, arms.HasDouble ? LineStyle.Double : arms.HasHeavy ? LineStyle.Heavy : LineStyle.Light }.Distinct())
            if (geometry.Problems(style) is { Count: > 0 } problems)
                throw new GlyphOperationException("unsupported", $"{name}: {string.Join("; ", problems)}.");
        TvfGlyph glyph = arms.HasDouble ? Tracks(arms, geometry) : ArmLines(arms, geometry);
        return (glyph, Validate(arms, geometry, glyph));
    }

    // Light and heavy: each arm runs from its edge across the lines of the perpendicular arms.
    private static TvfGlyph ArmLines(Arms arms, BoxGeometry g)
    {
        int[] RowsOf(LineStyle s) => s == H ? g.HeavyRows : g.LightRows;
        int[] ColumnsOf(LineStyle s) => s == H ? g.HeavyColumns : g.LightColumns;
        int[] vertical = [.. (arms.Up != N ? ColumnsOf(arms.Up) : []).Concat(arms.Down != N ? ColumnsOf(arms.Down) : [])];
        int[] horizontal = [.. (arms.Left != N ? RowsOf(arms.Left) : []).Concat(arms.Right != N ? RowsOf(arms.Right) : [])];
        if (vertical.Length == 0) vertical = g.LightColumns;
        if (horizontal.Length == 0) horizontal = g.LightRows;
        var canvas = new Canvas(g.Width, g.Height);
        foreach (int y in arms.Left != N ? RowsOf(arms.Left) : []) canvas.Fill(0, y, vertical.Max() + 1, 1);
        foreach (int y in arms.Right != N ? RowsOf(arms.Right) : []) canvas.Fill(vertical.Min(), y, g.Width - vertical.Min(), 1);
        foreach (int x in arms.Up != N ? ColumnsOf(arms.Up) : []) canvas.Fill(x, 0, 1, horizontal.Max() + 1);
        foreach (int x in arms.Down != N ? ColumnsOf(arms.Down) : []) canvas.Fill(x, horizontal.Min(), 1, g.Height - horizontal.Min());
        return canvas.ToGlyph();
    }

    // Light and double: the track rule. A track whose two arms are present runs edge to edge, and where doubles cross,
    // the track on the side of a perpendicular arm is broken between that arm's lines so the junction stays open. A
    // track with one arm ends on a perpendicular line: the far edge of a single line; the nearer line of a double with
    // arms on both sides; and at a corner of doubles the outer line meets the outer one and the inner the inner one.
    private static TvfGlyph Tracks(Arms arms, BoxGeometry g)
    {
        int Level(LineStyle s) => s == D ? 2 : s == L ? 1 : 0;
        bool left = arms.Left != N, right = arms.Right != N, up = arms.Up != N, down = arms.Down != N;
        int hst = Math.Max(Level(arms.Left), Level(arms.Right)), vst = Math.Max(Level(arms.Up), Level(arms.Down));
        int[][] htr = hst == 1 ? [g.LightRows] : hst == 2 ? [g.UpperRows, g.LowerRows] : [];
        int[][] vtr = vst == 1 ? [g.LightColumns] : vst == 2 ? [g.LeftColumns, g.RightColumns] : [];
        int lastH = htr.Length - 1, lastV = vtr.Length - 1;

        int StopRight(int i)
        {
            if (vst == 1) return g.LightColumns.Max();
            if (up && down) return g.LeftColumns.Max();
            bool outer = down ? i == 0 : i == lastH;
            return outer ? g.RightColumns.Max() : g.LeftColumns.Max();
        }
        int StopLeft(int i)
        {
            if (vst == 1) return g.LightColumns.Min();
            if (up && down) return g.RightColumns.Min();
            bool outer = down ? i == 0 : i == lastH;
            return outer ? g.LeftColumns.Min() : g.RightColumns.Min();
        }
        int StopDown(int j)
        {
            if (hst == 1) return g.LightRows.Max();
            if (left && right) return g.UpperRows.Max();
            bool outer = left ? j == lastV : j == 0;
            return outer ? g.LowerRows.Max() : g.UpperRows.Max();
        }
        int StopUp(int j)
        {
            if (hst == 1) return g.LightRows.Min();
            if (left && right) return g.LowerRows.Min();
            bool outer = left ? j == lastV : j == 0;
            return outer ? g.UpperRows.Min() : g.LowerRows.Min();
        }

        var canvas = new Canvas(g.Width, g.Height);
        for (int i = 0; i < htr.Length; i++)
        {
            int from, to;
            if (left && right) (from, to) = (0, g.Width - 1);
            else if (left) (from, to) = (0, vst == 0 ? g.LightColumns.Max() : StopRight(i));
            else (from, to) = (vst == 0 ? g.LightColumns.Min() : StopLeft(i), g.Width - 1);
            bool broken = left && right && hst == 2 && vst == 2 && ((i == 0 && up) || (i == 1 && down));
            foreach (int y in htr[i])
                for (int x = from; x <= to; x++)
                    if (!(broken && x > g.LeftColumns.Max() && x < g.RightColumns.Min())) canvas.Set(x, y);
        }
        for (int j = 0; j < vtr.Length; j++)
        {
            int from, to;
            if (up && down) (from, to) = (0, g.Height - 1);
            else if (up) (from, to) = (0, hst == 0 ? g.LightRows.Max() : StopDown(j));
            else (from, to) = (hst == 0 ? g.LightRows.Min() : StopUp(j), g.Height - 1);
            bool broken = up && down && hst == 2 && vst == 2 && ((j == 0 && left) || (j == 1 && right));
            foreach (int x in vtr[j])
                for (int y = from; y <= to; y++)
                    if (!(broken && y > g.UpperRows.Max() && y < g.LowerRows.Min())) canvas.Set(x, y);
        }
        return canvas.ToGlyph();
    }

    /// <summary>The lines an edge must carry for an arm of a style, as rows (left and right edges) or columns.</summary>
    public static int[] EdgeLines(BoxGeometry g, LineStyle style, bool horizontal) => style switch
    {
        LineStyle.Light => horizontal ? g.LightRows : g.LightColumns,
        LineStyle.Heavy => horizontal ? g.HeavyRows : g.HeavyColumns,
        LineStyle.Double => horizontal ? [.. g.UpperRows, .. g.LowerRows] : [.. g.LeftColumns, .. g.RightColumns],
        _ => [],
    };

    /// <summary>The structural checks of one glyph: edge profiles, pixels off every line, and connectivity.</summary>
    public static IReadOnlyList<string> Validate(Arms arms, BoxGeometry g, TvfGlyph glyph)
    {
        var problems = new List<string>();
        void Edge(string side, IEnumerable<int> found, int[] expected)
        {
            int[] actual = [.. found];
            if (!actual.SequenceEqual(expected.Order()))
                problems.Add($"edge {side} has ink at [{string.Join(",", actual)}], expected [{string.Join(",", expected.Order())}]");
        }
        Edge("left", Enumerable.Range(0, g.Height).Where(y => glyph[0, y]), EdgeLines(g, arms.Left, true));
        Edge("right", Enumerable.Range(0, g.Height).Where(y => glyph[g.Width - 1, y]), EdgeLines(g, arms.Right, true));
        Edge("top", Enumerable.Range(0, g.Width).Where(x => glyph[x, 0]), EdgeLines(g, arms.Up, false));
        Edge("bottom", Enumerable.Range(0, g.Width).Where(x => glyph[x, g.Height - 1]), EdgeLines(g, arms.Down, false));
        HashSet<int> rows = [.. g.LightRows, .. arms.HasDouble ? [.. g.UpperRows, .. g.LowerRows] : Array.Empty<int>(), .. arms.HasHeavy ? g.HeavyRows : []];
        HashSet<int> columns = [.. g.LightColumns, .. arms.HasDouble ? [.. g.LeftColumns, .. g.RightColumns] : Array.Empty<int>(), .. arms.HasHeavy ? g.HeavyColumns : []];
        int stray = 0;
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
                if (glyph[x, y] && !rows.Contains(y) && !columns.Contains(x)) stray++;
        if (stray > 0) problems.Add($"{stray} pixel(s) lie off every line");
        int pieces = Bitmaps.Components(glyph);
        if (pieces == 0) problems.Add("the glyph is blank");
        else if (pieces > 4 || (pieces > 1 && !arms.HasDouble)) problems.Add($"{pieces} separate pieces");
        return problems;
    }

    /// <summary>Frames that exercise every kind of junction of a style family, as text rows.</summary>
    public static readonly (string Name, string[] Rows)[] Frames =
    [
        ("single", ["┌─┬─┐", "│ │ │", "├─┼─┤", "│ │ │", "└─┴─┘"]),
        ("double", ["╔═╦═╗", "║ ║ ║", "╠═╬═╣", "║ ║ ║", "╚═╩═╝"]),
        ("double-horizontal", ["╒═╤═╕", "│ │ │", "╞═╪═╡", "│ │ │", "╘═╧═╛"]),
        ("double-vertical", ["╓─╥─╖", "║ ║ ║", "╟─╫─╢", "║ ║ ║", "╙─╨─╜"]),
        ("heavy", ["┏━┳━┓", "┃ ┃ ┃", "┣━╋━┫", "┃ ┃ ┃", "┗━┻━┛"]),
        ("heavy-horizontal", ["┍━┯━┑", "│ │ │", "┝━┿━┥", "│ │ │", "┕━┷━┙"]),
        ("heavy-vertical", ["┎─┰─┒", "┃ ┃ ┃", "┠─╂─┨", "┃ ┃ ┃", "┖─┸─┚"]),
    ];

    /// <summary>
    /// The glyphs of a layout assembled into one bitmap, with every seam checked: where two cells meet, the lines
    /// that leave one cell must enter the other at the same pixels. Returns the bitmap, the problems and the number of
    /// connected pieces of ink.
    /// </summary>
    public static (TvfGlyph? Bitmap, IReadOnlyList<string> Problems, int Pieces) Assemble(Func<int, TvfGlyph?> glyphOf, IReadOnlyList<string> rows, int width, int height)
    {
        var problems = new List<string>();
        int columns = rows.Max(r => r.Length);
        if (columns * width > TvfFormat.MaxSide * 4 || rows.Count * height > TvfFormat.MaxSide * 4)
            throw new GlyphOperationException("invalid-operation", "The layout is too large to assemble.");
        var cells = new TvfGlyph?[rows.Count, columns];
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < rows[r].Length; c++)
            {
                char ch = rows[r][c];
                if (ch == ' ') continue;
                cells[r, c] = glyphOf(ch);
                if (cells[r, c] == null) problems.Add($"{ch} (U+{(int)ch:X4}) is missing");
            }
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < columns; c++)
            {
                TvfGlyph? here = cells[r, c];
                if (c + 1 < columns)
                {
                    TvfGlyph? next = cells[r, c + 1];
                    int[] a = here == null ? [] : [.. Enumerable.Range(0, height).Where(y => here[width - 1, y])];
                    int[] b = next == null ? [] : [.. Enumerable.Range(0, height).Where(y => next[0, y])];
                    if (!a.SequenceEqual(b)) problems.Add($"row {r + 1}: the seam between columns {c + 1} and {c + 2} does not match ([{string.Join(",", a)}] / [{string.Join(",", b)}])");
                }
                if (r + 1 < rows.Count)
                {
                    TvfGlyph? below = cells[r + 1, c];
                    int[] a = here == null ? [] : [.. Enumerable.Range(0, width).Where(x => here[x, height - 1])];
                    int[] b = below == null ? [] : [.. Enumerable.Range(0, width).Where(x => below[x, 0])];
                    if (!a.SequenceEqual(b)) problems.Add($"column {c + 1}: the seam between rows {r + 1} and {r + 2} does not match ([{string.Join(",", a)}] / [{string.Join(",", b)}])");
                }
            }
        int bw = columns * width, bh = rows.Count * height;
        if (bw > TvfFormat.MaxSide || bh > TvfFormat.MaxSide)
        {
            // Too large for one TVF bitmap: count pieces on a plain array.
            return (null, problems, Pieces(cells, rows.Count, columns, width, height));
        }
        TvfGlyph bitmap = TvfGlyph.Create(bw, bh, (x, y) => cells[y / height, x / width] is { } g && g[x % width, y % height]);
        return (bitmap, problems, Bitmaps.Components(bitmap));
    }

    private static int Pieces(TvfGlyph?[,] cells, int rows, int columns, int width, int height)
    {
        int w = columns * width, h = rows * height, count = 0;
        bool Ink(int x, int y) => cells[y / height, x / width] is { } g && g[x % width, y % height];
        var seen = new bool[w * h];
        var stack = new Stack<(int, int)>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (seen[y * w + x] || !Ink(x, y)) continue;
                count++;
                seen[y * w + x] = true;
                stack.Push((x, y));
                while (stack.Count > 0)
                {
                    (int px, int py) = stack.Pop();
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = px + dx, ny = py + dy;
                            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h || seen[ny * w + nx] || !Ink(nx, ny)) continue;
                            seen[ny * w + nx] = true;
                            stack.Push((nx, ny));
                        }
                }
            }
        return count;
    }

    public static string Describe(int scalar) => s_arms.TryGetValue(scalar, out Arms arms)
        ? string.Create(CultureInfo.InvariantCulture, $"U+{scalar:X4} {(char)scalar} {arms}") : $"U+{scalar:X4}";
}
