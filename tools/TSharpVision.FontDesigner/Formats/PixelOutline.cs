using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// The outline of a bitmap: the boundary of the union of its ink pixels as closed axis-aligned polygons, exact and
/// without smoothing. Ported from the verified generic bitmap-to-TrueType pipeline of the TV20-R1 production.
/// <para>
/// Coordinates are pixel corners, x to the right and y down, pixel (x, y) spanning x..x+1 and y..y+1. In y-up glyph
/// space the polygons are clockwise around ink and counter-clockwise around holes, as TrueType's nonzero rule wants.
/// Two pixels that touch only at a corner stay in separate contours, which meet at that corner without crossing.
/// Every point is a corner (collinear points are removed); start points and contour order are deterministic.
/// </para>
/// </summary>
internal static class PixelOutline
{
    /// <summary>The contours of a glyph, each a list of corner points; empty for a blank glyph.</summary>
    public static List<List<(int X, int Y)>> Contours(TvfGlyph glyph)
    {
        int width = glyph.Width, height = glyph.Height;
        bool Ink(int x, int y) => glyph[x, y];

        // Boundary edges, walked with the ink on one side: down the left, right along the bottom, up the right, left
        // along the top of each pixel (counter-clockwise on the screen). Keyed by start corner.
        var edges = new SortedDictionary<(int X, int Y), List<(int X, int Y)>>();
        void Edge((int X, int Y) from, (int X, int Y) to)
        {
            if (!edges.TryGetValue(from, out List<(int X, int Y)>? list)) edges.Add(from, list = []);
            list.Add(to);
        }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!Ink(x, y)) continue;
                if (!Ink(x - 1, y)) Edge((x, y), (x, y + 1));
                if (!Ink(x, y + 1)) Edge((x, y + 1), (x + 1, y + 1));
                if (!Ink(x + 1, y)) Edge((x + 1, y + 1), (x + 1, y));
                if (!Ink(x, y - 1)) Edge((x + 1, y), (x, y));
            }

        var contours = new List<List<(int X, int Y)>>();
        while (edges.Count > 0)
        {
            // The smallest corner with one way on, so that the walk never starts at a corner where two pixels touch
            // diagonally (the smallest corner of a contour never is one): deterministic.
            (int X, int Y) start = edges.FirstOrDefault(e => e.Value.Count == 1, edges.First()).Key;
            var walk = new List<(int X, int Y)> { start };
            (int X, int Y) previous = start, current = start;
            bool first = true;
            while (true)
            {
                List<(int X, int Y)> outs = edges[current];
                (int X, int Y) next = outs.Count == 1 || first
                    ? outs.Min()
                    : TurnTowardInk((current.X - previous.X, current.Y - previous.Y), current, outs);
                outs.Remove(next);
                if (outs.Count == 0) edges.Remove(current);
                first = false;
                if (next == start) break;
                walk.Add(next);
                previous = current;
                current = next;
            }

            // Corners only, then reversed: clockwise around ink in y-up glyph space.
            var corners = new List<(int X, int Y)>(walk.Count);
            for (int i = 0; i < walk.Count; i++)
            {
                (int X, int Y) a = walk[(i + walk.Count - 1) % walk.Count], b = walk[i], c = walk[(i + 1) % walk.Count];
                if ((b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X) != 0) corners.Add(b);
            }
            corners.Reverse();
            contours.Add(corners);
        }
        return contours;
    }

    // Where two pixels touch only at this corner, take the turn toward the ink of the contour being walked, so that
    // the two pixels stay in separate contours. In y-down coordinates the ink lies where cross(direction, v) < 0.
    private static (int X, int Y) TurnTowardInk((int X, int Y) direction, (int X, int Y) at, List<(int X, int Y)> outs) =>
        outs.OrderBy(o => direction.X * (o.Y - at.Y) - direction.Y * (o.X - at.X)).ThenBy(o => o).First();

    /// <summary>Twice the signed area of a contour (y up positive); negative for clockwise.</summary>
    public static long TwiceArea(IReadOnlyList<(int X, int Y)> contour)
    {
        long sum = 0;
        for (int i = 0; i < contour.Count; i++)
        {
            (int X, int Y) a = contour[i], b = contour[(i + 1) % contour.Count];
            sum += (long)a.X * b.Y - (long)b.X * a.Y;
        }
        return sum;
    }

    /// <summary>
    /// The fill of the contours sampled at the centers of a <paramref name="width"/> x <paramref name="height"/> grid of
    /// <paramref name="grid"/> units whose row 0 lies just below y = <paramref name="top"/>: the same nonzero rule as
    /// <see cref="Inside"/>, one sweep per row over the vertical edges, so the cost is edges x rows, not edges x pixels.
    /// </summary>
    public static bool[,] Fill(IEnumerable<IReadOnlyList<(int X, int Y)>> contours, int width, int height, int grid, int top)
    {
        var edges = new List<(int X, int Low, int High, int Sign)>();
        foreach (IReadOnlyList<(int X, int Y)> contour in contours)
        {
            for (int i = 0; i < contour.Count; i++)
            {
                (int X, int Y) a = contour[i], b = contour[(i + 1) % contour.Count];
                if (a.X != b.X || a.Y == b.Y) continue;
                edges.Add((a.X, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y), b.Y > a.Y ? 1 : -1));
            }
        }
        var fill = new bool[width, height];
        var crossing = new List<(int X, int Sign)>();
        for (int y = 0; y < height; y++)
        {
            double py = top - (y + 0.5) * grid;
            crossing.Clear();
            int total = 0;
            foreach ((int x, int low, int high, int sign) in edges)
            {
                if (py < low || py >= high) continue;
                crossing.Add((x, sign));
                total += sign;
            }
            crossing.Sort((l, r) => l.X.CompareTo(r.X));
            int next = 0, passed = 0;
            for (int x = 0; x < width; x++)
            {
                double px = (x + 0.5) * grid;
                while (next < crossing.Count && crossing[next].X <= px) passed += crossing[next++].Sign;
                fill[x, y] = total - passed != 0;
            }
        }
        return fill;
    }

    /// <summary>
    /// Whether the point (in the contours' coordinates) is inside by the nonzero winding rule. For checks: the fill of
    /// the outline, sampled at pixel centers, has to be the bitmap.
    /// </summary>
    public static bool Inside(IEnumerable<IReadOnlyList<(int X, int Y)>> contours, double px, double py)
    {
        int winding = 0;
        foreach (IReadOnlyList<(int X, int Y)> contour in contours)
        {
            for (int i = 0; i < contour.Count; i++)
            {
                (int X, int Y) a = contour[i], b = contour[(i + 1) % contour.Count];
                if (a.X != b.X) continue; // only vertical edges cross a horizontal ray
                double low = Math.Min(a.Y, b.Y), high = Math.Max(a.Y, b.Y);
                if (py < low || py >= high || a.X <= px) continue;
                winding += b.Y > a.Y ? 1 : -1;
            }
        }
        return winding != 0;
    }
}
