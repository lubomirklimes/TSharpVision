using System.Numerics;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>What happens to ink that an operation would move outside the cell.</summary>
internal enum OverflowPolicy
{
    /// <summary>The operation is refused and nothing changes. The default everywhere.</summary>
    Reject,
    /// <summary>The ink outside the cell is dropped, and the number of dropped pixels is reported.</summary>
    Clip,
}

/// <summary>
/// A glyph operation that was refused, with a stable code for reports: <c>clipping</c>, <c>missing-source</c>,
/// <c>mapping-conflict</c>, <c>incompatible-geometry</c>, <c>unsupported</c>, <c>no-room</c>, <c>cyclic-recipe</c>,
/// <c>invalid-recipe</c>, <c>invalid-operation</c>. The font is unchanged.
/// </summary>
internal sealed class GlyphOperationException(string code, string message) : FontEditException(message)
{
    public string Code { get; } = code;

    /// <summary>A refusal that a check reports (exit code 3) rather than a failure to run (exit code 1).</summary>
    public bool IsCheck => Code is "clipping" or "mapping-conflict" or "incompatible-geometry" or "unsupported" or "no-room";
}

/// <summary>The smallest rectangle that holds every ink pixel of a glyph.</summary>
internal readonly record struct InkBox(int X, int Y, int Width, int Height)
{
    public int Right => X + Width - 1;

    public int Bottom => Y + Height - 1;

    public override string ToString() => $"{X},{Y} {Width}x{Height}";
}

/// <summary>
/// A mutable working bitmap for one operation. Operations read immutable <see cref="TvfGlyph"/>s and build their result
/// here, so that no source bitmap is ever changed. Writes outside the canvas are counted, never wrapped.
/// </summary>
internal sealed class Canvas
{
    private readonly bool[] _pixels;

    public Canvas(int width, int height)
    {
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new GlyphOperationException("invalid-operation", $"A bitmap is 1-{TvfFormat.MaxSide} pixels on each side, not {width}x{height}.");
        Width = width;
        Height = height;
        _pixels = new bool[width * height];
    }

    public Canvas(TvfGlyph glyph) : this(glyph.Width, glyph.Height)
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                _pixels[y * Width + x] = glyph[x, y];
    }

    public int Width { get; }

    public int Height { get; }

    private readonly HashSet<(int, int)> _outside = [];

    /// <summary>Distinct pixels of ink that writes tried to put outside the canvas.</summary>
    public int Outside => _outside.Count;

    public bool this[int x, int y] => (uint)x < (uint)Width && (uint)y < (uint)Height && _pixels[y * Width + x];

    /// <summary>Sets a pixel. Ink outside the canvas is counted in <see cref="Outside"/>; paper outside is ignored.</summary>
    public void Set(int x, int y, bool ink = true)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height) _pixels[y * Width + x] = ink;
        else if (ink) _outside.Add((x, y));
    }

    public void Fill(int x, int y, int width, int height, bool ink = true)
    {
        for (int row = y; row < y + height; row++)
            for (int column = x; column < x + width; column++)
                Set(column, row, ink);
    }

    /// <summary>A line of one pixel from one end to the other, ends included (Bresenham, integer only).</summary>
    public void Line(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, error = dx + dy;
        while (true)
        {
            Set(x0, y0);
            if (x0 == x1 && y0 == y1) return;
            int twice = 2 * error;
            if (twice >= dy)
            {
                error += dy;
                x0 += sx;
            }
            if (twice <= dx)
            {
                error += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>The ink of a glyph with its top left pixel at (x, y).</summary>
    public void Stamp(TvfGlyph glyph, int x, int y)
    {
        for (int row = 0; row < glyph.Height; row++)
            for (int column = 0; column < glyph.Width; column++)
                if (glyph[column, row]) Set(x + column, y + row);
    }

    public TvfGlyph ToGlyph() => TvfGlyph.Create(Width, Height, (x, y) => _pixels[y * Width + x]);
}

/// <summary>
/// The bitmap primitives every glyph operation is built from. They are pure: each returns a new glyph or a number, and
/// none changes its arguments. Coordinates are pixels, x to the right and y down from the top left corner.
/// </summary>
internal static class Bitmaps
{
    /// <summary>The ink box, or null for a glyph without ink.</summary>
    public static InkBox? Ink(TvfGlyph glyph)
    {
        if (glyph.InkRows() is not { } rows) return null;
        int left = glyph.Width, right = -1;
        for (int y = rows.Top; y <= rows.Bottom; y++)
            for (int x = 0; x < glyph.Width; x++)
                if (glyph[x, y])
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        return new InkBox(left, rows.Top, right - left + 1, rows.Bottom - rows.Top + 1);
    }

    /// <summary>The number of ink pixels.</summary>
    public static int Count(TvfGlyph glyph)
    {
        int count = 0;
        foreach (byte b in glyph.Rows) count += BitOperations.PopCount(b);
        return count;
    }

    public static bool SameSize(TvfGlyph a, TvfGlyph b) => a.Width == b.Width && a.Height == b.Height;

    /// <summary>Pixels that are ink in both.</summary>
    public static int Overlap(TvfGlyph a, TvfGlyph b)
    {
        RequireSameSize(a, b);
        int count = 0;
        for (int i = 0; i < a.Rows.Length; i++) count += BitOperations.PopCount((uint)(a.Rows[i] & b.Rows[i]));
        return count;
    }

    /// <summary>Pixels that differ: the Hamming distance.</summary>
    public static int Distance(TvfGlyph a, TvfGlyph b)
    {
        RequireSameSize(a, b);
        int count = 0;
        for (int i = 0; i < a.Rows.Length; i++) count += BitOperations.PopCount((uint)(a.Rows[i] ^ b.Rows[i]));
        return count;
    }

    /// <summary>
    /// Ink pixels of <paramref name="part"/> that are not ink of <paramref name="body"/> but lie next to it, the four
    /// neighbors only: where a mark or component touches without overlapping.
    /// </summary>
    public static int Contacts(TvfGlyph body, TvfGlyph part)
    {
        RequireSameSize(body, part);
        int count = 0;
        for (int y = 0; y < part.Height; y++)
            for (int x = 0; x < part.Width; x++)
                if (part[x, y] && !body[x, y] && (body[x - 1, y] || body[x + 1, y] || body[x, y - 1] || body[x, y + 1]))
                    count++;
        return count;
    }

    /// <summary>Whether two glyphs come within one pixel of each other, diagonals included.</summary>
    public static bool Near(TvfGlyph body, TvfGlyph part)
    {
        RequireSameSize(body, part);
        for (int y = 0; y < part.Height; y++)
            for (int x = 0; x < part.Width; x++)
            {
                if (!part[x, y]) continue;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (body[x + dx, y + dy]) return true;
            }
        return false;
    }

    /// <summary>The XOR of two glyphs: every pixel that differs is ink.</summary>
    public static TvfGlyph Difference(TvfGlyph a, TvfGlyph b)
    {
        RequireSameSize(a, b);
        return TvfGlyph.Create(a.Width, a.Height, (x, y) => a[x, y] != b[x, y]);
    }

    /// <summary>Only the rows <paramref name="first"/>-<paramref name="last"/> (inclusive) keep their ink.</summary>
    public static TvfGlyph KeepRows(TvfGlyph glyph, int first, int last) =>
        TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => y >= first && y <= last && glyph[x, y]);

    /// <summary>The rows <paramref name="first"/>-<paramref name="last"/> (inclusive) cleared.</summary>
    public static TvfGlyph ClearRows(TvfGlyph glyph, int first, int last) =>
        TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => (y < first || y > last) && glyph[x, y]);

    /// <summary>Only the rectangle keeps its ink.</summary>
    public static TvfGlyph KeepRect(TvfGlyph glyph, int x0, int y0, int width, int height) =>
        TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => x >= x0 && x < x0 + width && y >= y0 && y < y0 + height && glyph[x, y]);

    /// <summary>The rectangle cleared.</summary>
    public static TvfGlyph ClearRect(TvfGlyph glyph, int x0, int y0, int width, int height) =>
        TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => !(x >= x0 && x < x0 + width && y >= y0 && y < y0 + height) && glyph[x, y]);

    public static bool SameRows(TvfGlyph glyph, int a, int b) =>
        glyph.Rows.Slice(a * glyph.RowBytes, glyph.RowBytes).SequenceEqual(glyph.Rows.Slice(b * glyph.RowBytes, glyph.RowBytes));

    public static bool RowEmpty(TvfGlyph glyph, int y) => !glyph.Rows.Slice(y * glyph.RowBytes, glyph.RowBytes).ContainsAnyExcept((byte)0);

    public static bool ColumnEmpty(TvfGlyph glyph, int x)
    {
        for (int y = 0; y < glyph.Height; y++)
            if (glyph[x, y]) return false;
        return true;
    }

    /// <summary>
    /// Row <paramref name="row"/> removed; the rows above it move down one and a blank row enters at the top, so the
    /// baseline and everything below stay. This is how a letter is shortened by one row for a mark above it.
    /// </summary>
    public static TvfGlyph DeleteRow(TvfGlyph glyph, int row) =>
        TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => y > row ? glyph[x, y] : y > 0 && glyph[x, y - 1]);

    /// <summary>
    /// Row <paramref name="row"/> doubled: it and the rows above move up one. The top row leaves the cell; the number of
    /// its ink pixels is returned with the result.
    /// </summary>
    public static (TvfGlyph Glyph, int Lost) InsertRow(TvfGlyph glyph, int row)
    {
        if (row < 1 || row >= glyph.Height)
            throw new GlyphOperationException("invalid-operation", $"A row can be doubled upward only at rows 1-{glyph.Height - 1}.");
        int lost = 0;
        for (int x = 0; x < glyph.Width; x++)
            if (glyph[x, 0]) lost++;
        TvfGlyph made = TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => y >= row ? glyph[x, y] : glyph[x, y + 1]);
        return (made, lost);
    }

    /// <summary>
    /// The runs of identical adjacent inked rows, as (first row, length), top to bottom. A run of length n can lose
    /// n - 1 rows without changing the stroke weight.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> RepeatedRuns(TvfGlyph glyph)
    {
        var runs = new List<(int, int)>();
        for (int y = 0; y < glyph.Height;)
        {
            int n = 1;
            while (y + n < glyph.Height && !RowEmpty(glyph, y) && SameRows(glyph, y + n, y)) n++;
            if (n > 1) runs.Add((y, n));
            y += n;
        }
        return runs;
    }

    /// <summary>
    /// The rows that may be removed to shorten a glyph without changing its stroke weight: one row of each repeated
    /// run, longest runs first and the lowest of equal ones first, up to <paramref name="count"/> rows. Fewer are
    /// returned when the glyph has fewer repeated rows.
    /// </summary>
    public static IReadOnlyList<int> ElidableRows(TvfGlyph glyph, int count)
    {
        var chosen = new List<int>();
        var runs = RepeatedRuns(glyph).Select(r => (r.Start, Spare: r.Length - 1)).ToList();
        while (chosen.Count < count)
        {
            int best = -1;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].Spare <= 0) continue;
                if (best < 0 || runs[i].Spare > runs[best].Spare || (runs[i].Spare == runs[best].Spare && runs[i].Start > runs[best].Start))
                    best = i;
            }
            if (best < 0) break;
            // The last row of the run's spare rows: deleting rows from the bottom of a run keeps the indices above valid.
            chosen.Add(runs[best].Start + runs[best].Spare);
            runs[best] = (runs[best].Start, runs[best].Spare - 1);
        }
        chosen.Sort();
        return chosen;
    }

    /// <summary>
    /// Connected ink pieces. Eight-connected: two pixels that touch at a corner are one piece, as a reader sees a
    /// diagonal stroke.
    /// </summary>
    public static int Components(TvfGlyph glyph) => Regions(glyph, ink: true, eight: true, excludeBorder: false);

    /// <summary>
    /// Enclosed paper regions (holes, as in O or B): four-connected paper that does not reach the cell's edge, the
    /// dual of eight-connected ink.
    /// </summary>
    public static int Holes(TvfGlyph glyph) => Regions(glyph, ink: false, eight: false, excludeBorder: true);

    private static int Regions(TvfGlyph glyph, bool ink, bool eight, bool excludeBorder)
    {
        int w = glyph.Width, h = glyph.Height, count = 0;
        var seen = new bool[w * h];
        var stack = new Stack<int>();
        for (int start = 0; start < w * h; start++)
        {
            if (seen[start] || glyph[start % w, start / w] != ink) continue;
            bool border = false;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int at = stack.Pop(), x = at % w, y = at / w;
                if (x == 0 || y == 0 || x == w - 1 || y == h - 1) border = true;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if ((dx == 0 && dy == 0) || (!eight && dx != 0 && dy != 0)) continue;
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                        int next = ny * w + nx;
                        if (seen[next] || glyph[nx, ny] != ink) continue;
                        seen[next] = true;
                        stack.Push(next);
                    }
            }
            if (!(excludeBorder && border)) count++;
        }
        return count;
    }

    /// <summary>
    /// A bitmap from text rows: <c>#</c>, <c>X</c> or <c>@</c> is ink, <c>.</c> or <c>-</c> is paper. The art is placed
    /// with its top left corner at (x, y) of a blank cell; ink outside the cell is an error, never cropped.
    /// </summary>
    public static TvfGlyph FromArt(IReadOnlyList<string> rows, int width, int height, int x = 0, int y = 0)
    {
        if (rows.Count == 0) throw new GlyphOperationException("invalid-operation", "A bitmap needs at least one row.");
        if (rows.Count > TvfFormat.MaxSide) throw new GlyphOperationException("invalid-operation", $"A bitmap has at most {TvfFormat.MaxSide} rows.");
        int artWidth = rows[0].Length;
        var canvas = new Canvas(width, height);
        for (int row = 0; row < rows.Count; row++)
        {
            string text = rows[row];
            if (text.Length != artWidth || artWidth is 0 or > TvfFormat.MaxSide)
                throw new GlyphOperationException("invalid-operation", $"Bitmap row {row + 1} is {text.Length} pixels wide; every row must be {artWidth} (1-{TvfFormat.MaxSide}).");
            for (int column = 0; column < text.Length; column++)
            {
                switch (text[column])
                {
                    case '#' or 'X' or '@': canvas.Set(x + column, y + row); break;
                    case '.' or '-': break;
                    default:
                        throw new GlyphOperationException("invalid-operation",
                            $"Bitmap row {row + 1} has '{text[column]}'; use # for ink and . for paper.");
                }
            }
        }
        if (canvas.Outside > 0)
            throw new GlyphOperationException("clipping", $"The bitmap ({artWidth}x{rows.Count} at {x},{y}) does not fit the {width}x{height} cell: {canvas.Outside} pixel(s) would be lost.");
        return canvas.ToGlyph();
    }

    /// <summary>The bitmap as text rows of # and .; the inverse of <see cref="FromArt"/>.</summary>
    public static string[] ToArt(TvfGlyph glyph) =>
        [.. Enumerable.Range(0, glyph.Height).Select(y => new string([.. Enumerable.Range(0, glyph.Width).Select(x => glyph[x, y] ? '#' : '.')]))];

    /// <summary>A small piece of art cropped to its own size, for marks and tiles.</summary>
    public static TvfGlyph Piece(IReadOnlyList<string> rows) => FromArt(rows, rows.Count > 0 ? rows[0].Length : 0, rows.Count);

    /// <summary>The ink of a glyph cut out to its ink box, or null for a blank glyph.</summary>
    public static TvfGlyph? Crop(TvfGlyph glyph)
    {
        if (Ink(glyph) is not { } box) return null;
        return TvfGlyph.Create(box.Width, box.Height, (x, y) => glyph[box.X + x, box.Y + y]);
    }

    private static void RequireSameSize(TvfGlyph a, TvfGlyph b)
    {
        if (!SameSize(a, b))
            throw new GlyphOperationException("incompatible-geometry", $"A {a.Width}x{a.Height} bitmap cannot be combined with a {b.Width}x{b.Height} one.");
    }
}
