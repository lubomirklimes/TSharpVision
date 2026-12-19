using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>A small structuring element with its origin. Each is symmetric about its origin unless said otherwise.</summary>
internal sealed record StructuringElement(string Name, (int Dx, int Dy)[] Offsets)
{
    /// <summary>The origin and its four neighbors.</summary>
    public static readonly StructuringElement Cross = new("cross", [(0, 0), (-1, 0), (1, 0), (0, -1), (0, 1)]);

    /// <summary>The origin and its eight neighbors.</summary>
    public static readonly StructuringElement Square = new("square", [.. from dy in new[] { -1, 0, 1 } from dx in new[] { -1, 0, 1 } select (dx, dy)]);

    /// <summary>The origin and its left and right neighbors.</summary>
    public static readonly StructuringElement Horizontal = new("h", [(-1, 0), (0, 0), (1, 0)]);

    /// <summary>The origin and the neighbors above and below.</summary>
    public static readonly StructuringElement Vertical = new("v", [(0, -1), (0, 0), (0, 1)]);

    public static StructuringElement? Named(string name) => name switch
    {
        "cross" => Cross,
        "square" => Square,
        "h" => Horizontal,
        "v" => Vertical,
        _ => null,
    };

    /// <summary>A line of <paramref name="length"/> + 1 pixels from the origin in one direction, or both.</summary>
    public static StructuringElement Line(bool horizontal, int length, int direction)
    {
        var offsets = new List<(int, int)> { (0, 0) };
        for (int i = 1; i <= length; i++)
        {
            if (direction >= 0) offsets.Add(horizontal ? (i, 0) : (0, i));
            if (direction <= 0) offsets.Add(horizontal ? (-i, 0) : (0, -i));
        }
        return new StructuringElement($"line{length}", [.. offsets]);
    }
}

/// <summary>What a shape-changing operation did to the glyph's structure, so that a closed hole or a lost stroke is said.</summary>
/// <param name="Before">Ink pieces before.</param>
/// <param name="After">Ink pieces after.</param>
/// <param name="HolesBefore">Enclosed holes before.</param>
/// <param name="HolesAfter">Enclosed holes after.</param>
internal readonly record struct Topology(int Before, int After, int HolesBefore, int HolesAfter, int InkBefore, int InkAfter)
{
    public static Topology Of(TvfGlyph before, TvfGlyph after) => new(
        Bitmaps.Components(before), Bitmaps.Components(after), Bitmaps.Holes(before), Bitmaps.Holes(after),
        Bitmaps.Count(before), Bitmaps.Count(after));

    /// <summary>The changes a reader would notice, as sentences; empty when the structure is the same.</summary>
    public IEnumerable<string> Changes()
    {
        if (InkBefore > 0 && InkAfter == 0) yield return "the glyph disappeared";
        else
        {
            if (After < Before) yield return $"{Before - After} stroke piece(s) merged or vanished ({Before} -> {After})";
            if (After > Before) yield return $"a stroke broke into pieces ({Before} -> {After})";
            if (HolesAfter < HolesBefore) yield return $"{HolesBefore - HolesAfter} hole(s) closed ({HolesBefore} -> {HolesAfter})";
            if (HolesAfter > HolesBefore) yield return $"{HolesAfter - HolesBefore} hole(s) opened ({HolesBefore} -> {HolesAfter})";
        }
    }
}

/// <summary>
/// Binary morphology on one glyph, deterministic and in whole pixels: dilation, erosion and the outlines made of them.
/// None of these promises to keep a glyph's topology; <see cref="Topology"/> reports what changed.
/// </summary>
internal static class Morphology
{
    /// <summary>
    /// Every pixel within the element of an ink pixel becomes ink, <paramref name="iterations"/> times. The dilation
    /// is computed on a plane large enough for all of it, as if the cell had no edge; <c>Clipped</c> is the number of
    /// distinct ink pixels of that result that lie outside the cell and are not in the returned glyph.
    /// </summary>
    public static (TvfGlyph Glyph, int Clipped) Dilate(TvfGlyph glyph, StructuringElement element, int iterations = 1)
    {
        int radius = element.Offsets.Max(o => Math.Max(Math.Abs(o.Dx), Math.Abs(o.Dy)));
        int pad = radius * iterations, w = glyph.Width + 2 * pad, h = glyph.Height + 2 * pad;
        var plane = new bool[w * h];
        for (int y = 0; y < glyph.Height; y++)
            for (int x = 0; x < glyph.Width; x++)
                plane[(y + pad) * w + x + pad] = glyph[x, y];
        for (int i = 0; i < iterations; i++)
        {
            var next = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!plane[y * w + x]) continue;
                    foreach ((int dx, int dy) in element.Offsets)
                        if ((uint)(x + dx) < (uint)w && (uint)(y + dy) < (uint)h) next[(y + dy) * w + x + dx] = true;
                }
            plane = next;
        }
        int clipped = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (plane[y * w + x] && (x < pad || y < pad || x >= pad + glyph.Width || y >= pad + glyph.Height)) clipped++;
        bool[] result = plane;
        return (TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => result[(y + pad) * w + x + pad]), clipped);
    }

    /// <summary>
    /// A pixel stays ink only when every pixel of the element around it is ink, <paramref name="iterations"/> times.
    /// Outside the cell counts as paper, or, with <paramref name="extendEdges"/>, as the nearest edge pixel, so that a
    /// stroke along the edge is not eaten from outside.
    /// </summary>
    public static TvfGlyph Erode(TvfGlyph glyph, StructuringElement element, int iterations = 1, bool extendEdges = false)
    {
        TvfGlyph current = glyph;
        for (int i = 0; i < iterations; i++)
        {
            TvfGlyph source = current;
            current = TvfGlyph.Create(source.Width, source.Height, (x, y) =>
            {
                foreach ((int dx, int dy) in element.Offsets)
                {
                    int nx = x + dx, ny = y + dy;
                    if (extendEdges)
                    {
                        nx = Math.Clamp(nx, 0, source.Width - 1);
                        ny = Math.Clamp(ny, 0, source.Height - 1);
                    }
                    if (!source[nx, ny]) return false;
                }
                return true;
            });
        }
        return current;
    }

    /// <summary>The ring of pixels just outside the ink: the dilation without the glyph.</summary>
    public static (TvfGlyph Glyph, int Clipped) OuterOutline(TvfGlyph glyph, StructuringElement element)
    {
        (TvfGlyph grown, int clipped) = Dilate(glyph, element);
        return (Bitmaps.Difference(grown, glyph), clipped);
    }

    /// <summary>The ink pixels on the glyph's edge: the glyph without its erosion. A hollow letter.</summary>
    public static TvfGlyph InnerOutline(TvfGlyph glyph, StructuringElement element)
    {
        TvfGlyph core = Erode(glyph, element);
        return TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => glyph[x, y] && !core[x, y]);
    }
}
