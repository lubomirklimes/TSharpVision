namespace TSharpVision.Semantics;

/// <summary>
/// Per-cell projection of a snapshot: which node owns each cell (the last node in paint order whose visible region
/// contains it, i.e. the deepest, topmost view that writes it), which part of that node covers it, and the proposed
/// <see cref="CellTreatment"/>. This is the cell-treatment mask the renderer will consume; here it is driver-free and
/// lets tests prove ownership parity with the cell writer.
/// </summary>
internal sealed class SemanticCellMap
{
    private readonly int[] _owner;
    private readonly int[] _part;
    private readonly CellTreatment[] _treatment;

    private SemanticCellMap(int width, int height)
    {
        Width = width;
        Height = height;
        int n = checked(width * height);
        _owner = new int[n];
        _part = new int[n];
        _treatment = new CellTreatment[n];
        Array.Fill(_owner, -1);
        Array.Fill(_part, -1);
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Owning node index, or -1 for a cell no node reaches.</summary>
    public int OwnerAt(int x, int y) => _owner[y * Width + x];
    /// <summary>Index of the covering part within the owner's parts, or -1.</summary>
    public int PartAt(int x, int y) => _part[y * Width + x];
    public CellTreatment TreatmentAt(int x, int y) => _treatment[y * Width + x];

    public static SemanticCellMap Build(SemanticSnapshot snapshot)
    {
        var map = new SemanticCellMap(snapshot.Columns, snapshot.Rows);
        ReadOnlySpan<SemanticNode> nodes = snapshot.Nodes;
        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            foreach (CellRect r in snapshot.VisibleOf(node)) map.Fill(r, n, -1, node.Treatment);
            ReadOnlySpan<SemanticPart> parts = snapshot.PartsOf(node);
            for (int p = 0; p < parts.Length; p++)
                foreach (CellRect r in snapshot.VisibleOf(parts[p])) map.Fill(r, n, p, parts[p].Treatment);
        }
        return map;
    }

    private void Fill(CellRect r, int owner, int part, CellTreatment treatment)
    {
        CellRect c = r.Intersect(new CellRect(0, 0, Width, Height));
        for (int y = c.Y; y < c.Bottom; y++)
        {
            int row = y * Width;
            for (int x = c.X; x < c.Right; x++)
            {
                _owner[row + x] = owner;
                _part[row + x] = part;
                _treatment[row + x] = treatment;
            }
        }
    }
}
