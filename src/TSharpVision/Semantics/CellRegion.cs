namespace TSharpVision.Semantics;

/// <summary>One row run of cells [X0, X1) on row Y.</summary>
internal readonly record struct CellSpan(int Y, int X0, int X1);

/// <summary>
/// A set of cells kept as disjoint row runs sorted by row, then column. Mirrors what <c>TVWrite</c> does to one written
/// row (clip to a rectangle, cut out the rectangles of views above), so the builder can compute the exact cell set a view
/// reaches. Mutable scratch owned by one builder; never stored in a snapshot.
/// </summary>
internal sealed class CellRegion
{
    private List<CellSpan> _spans = new();
    private List<CellSpan> _scratch = new();

    public int SpanCount => _spans.Count;
    public bool IsEmpty => _spans.Count == 0;
    public IReadOnlyList<CellSpan> Spans => _spans;

    public void Clear() => _spans.Clear();

    public void SetRect(CellRect r)
    {
        _spans.Clear();
        if (r.IsEmpty) return;
        for (int y = r.Y; y < r.Bottom; y++) _spans.Add(new CellSpan(y, r.X, r.Right));
    }

    /// <summary>Appends a span that sorts after every span already present and does not overlap them.</summary>
    public void AddSpanSorted(CellSpan span)
    {
        if (span.X1 > span.X0) _spans.Add(span);
    }

    /// <summary>Appends the spans to <paramref name="output"/> without allocating.</summary>
    public void AppendSpansTo(List<CellSpan> output) => output.AddRange(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_spans));

    public void CopyFrom(CellRegion other)
    {
        _spans.Clear();
        _spans.AddRange(other._spans);
    }

    /// <summary>Sets this region to <paramref name="source"/> ∩ <paramref name="r"/>, reading only the rows of r.</summary>
    public void SetIntersection(CellRegion source, CellRect r)
    {
        _spans.Clear();
        if (r.IsEmpty) return;
        List<CellSpan> s = source._spans;
        // First span on or after row r.Y (spans are sorted by row).
        int lo = 0, hi = s.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (s[mid].Y < r.Y) lo = mid + 1; else hi = mid;
        }
        for (int i = lo; i < s.Count; i++)
        {
            CellSpan span = s[i];
            if (span.Y >= r.Bottom) break;
            int x0 = Math.Max(span.X0, r.X), x1 = Math.Min(span.X1, r.Right);
            if (x0 < x1) _spans.Add(new CellSpan(span.Y, x0, x1));
        }
    }

    /// <summary>Keeps only the cells inside <paramref name="r"/>.</summary>
    public void IntersectRect(CellRect r)
    {
        if (r.IsEmpty) { _spans.Clear(); return; }
        _scratch.Clear();
        foreach (CellSpan s in _spans)
        {
            if (s.Y < r.Y || s.Y >= r.Bottom) continue;
            int x0 = Math.Max(s.X0, r.X), x1 = Math.Min(s.X1, r.Right);
            if (x0 < x1) _scratch.Add(new CellSpan(s.Y, x0, x1));
        }
        Swap();
    }

    /// <summary>Removes the cells inside <paramref name="r"/>.</summary>
    public void SubtractRect(CellRect r)
    {
        if (r.IsEmpty || _spans.Count == 0) return;
        _scratch.Clear();
        foreach (CellSpan s in _spans)
        {
            if (s.Y < r.Y || s.Y >= r.Bottom || s.X1 <= r.X || s.X0 >= r.Right)
            {
                _scratch.Add(s);
                continue;
            }
            if (s.X0 < r.X) _scratch.Add(new CellSpan(s.Y, s.X0, r.X));
            if (s.X1 > r.Right) _scratch.Add(new CellSpan(s.Y, r.Right, s.X1));
        }
        Swap();
    }

    /// <summary>Removes every cell of <paramref name="other"/>.</summary>
    public void SubtractRegion(CellRegion other)
    {
        foreach (CellSpan s in other._spans)
        {
            if (_spans.Count == 0) return;
            SubtractRect(new CellRect(s.X0, s.Y, s.X1 - s.X0, 1));
        }
    }

    /// <summary>Keeps only cells that are also in <paramref name="other"/> (both sorted, so one merge pass).</summary>
    public void IntersectRegion(CellRegion other)
    {
        _scratch.Clear();
        List<CellSpan> a = _spans, b = other._spans;
        int i = 0, j = 0;
        while (i < a.Count && j < b.Count)
        {
            CellSpan p = a[i], q = b[j];
            if (p.Y != q.Y)
            {
                if (p.Y < q.Y) i++; else j++;
                continue;
            }
            int x0 = Math.Max(p.X0, q.X0), x1 = Math.Min(p.X1, q.X1);
            if (x0 < x1) _scratch.Add(new CellSpan(p.Y, x0, x1));
            if (p.X1 < q.X1) i++; else j++;
        }
        Swap();
    }

    public long Area
    {
        get
        {
            long area = 0;
            foreach (CellSpan s in _spans) area += s.X1 - s.X0;
            return area;
        }
    }

    public bool Contains(int x, int y)
    {
        foreach (CellSpan s in _spans)
            if (s.Y == y && x >= s.X0 && x < s.X1) return true;
        return false;
    }

    /// <summary>
    /// Appends the region as disjoint rectangles: runs with the same columns on consecutive rows merge into one. The
    /// result is deterministic for a given cell set.
    /// </summary>
    public void AppendRects(List<CellRect> output)
    {
        // `open` holds the output indexes of the rectangles that end on the previous row, sorted by X (spans are);
        // a span with the same columns on the next row grows its rectangle in place. Result order: by top row, then X.
        List<int> open = _openA, next = _openB;
        open.Clear();
        int prevY = int.MinValue;
        int i = 0;
        while (i < _spans.Count)
        {
            int y = _spans[i].Y;
            next.Clear();
            int k = 0;
            bool contiguous = y == prevY + 1;
            for (; i < _spans.Count && _spans[i].Y == y; i++)
            {
                CellSpan s = _spans[i];
                if (contiguous)
                {
                    while (k < open.Count && output[open[k]].X < s.X0) k++;
                    if (k < open.Count)
                    {
                        int index = open[k];
                        CellRect r = output[index];
                        if (r.X == s.X0 && r.Right == s.X1)
                        {
                            output[index] = r with { Height = r.Height + 1 };
                            next.Add(index);
                            k++;
                            continue;
                        }
                    }
                }
                next.Add(output.Count);
                output.Add(new CellRect(s.X0, y, s.X1 - s.X0, 1));
            }
            (open, next) = (next, open);
            prevY = y;
        }
        open.Clear();
        next.Clear();
    }

    private readonly List<int> _openA = new(), _openB = new();

    private void Swap() => (_spans, _scratch) = (_scratch, _spans);
}
