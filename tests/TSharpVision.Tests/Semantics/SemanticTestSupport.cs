using System.Runtime.InteropServices;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using Xunit;

namespace TSharpVision.Tests.Semantics;

/// <summary>A view that fills itself with one glyph and a fixed attribute and counts its Draw calls.</summary>
internal sealed class ProbeView : TView
{
    public const byte Attr = 0x1F;

    public ProbeView(TRect bounds, char glyph) : base(bounds) => Glyph = glyph;

    public char Glyph { get; }
    public int Draws { get; private set; }

    public override void Draw()
    {
        Draws++;
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(row);
        b.moveChar(0, Glyph, Attr, size.x);
        WriteLine(0, 0, size.x, size.y, b);
    }
}

/// <summary>A plain group whose bottom child is a probe filling it, so every cell it owns is written by a probe.</summary>
internal sealed class ProbeGroup : TGroup
{
    public ProbeGroup(TRect bounds, char fill) : base(bounds)
    {
        Fill = new ProbeView(GetExtent(), fill);
        Insert(Fill);
    }

    public ProbeView Fill { get; }
}

internal static class SemanticTestSupport
{
    public static SemanticSnapshot Capture(TProgram app) => SemanticCapture.Capture(app);

    public static SemanticSnapshotBuilder Builder(TProgram app) => SemanticCapture.BuilderFor(app);

    public static SemanticId IdOf(TProgram app, TView view)
    {
        Assert.True(Builder(app).Ids.TryGet(view, out SemanticId id), $"{view.GetType().Name} has no id");
        return id;
    }

    public static SemanticNode Node(TProgram app, SemanticSnapshot snapshot, TView view)
    {
        int index = snapshot.IndexOf(IdOf(app, view));
        Assert.True(index >= 0, $"{view.GetType().Name} is not in the snapshot");
        return snapshot.Nodes[index];
    }

    public static byte[] ScreenBytes()
    {
        ScreenBuffer buffer = TScreen.ScreenBuffer ?? throw new InvalidOperationException("no screen");
        return MemoryMarshal.AsBytes(buffer.Data).ToArray();
    }

    public static TScreenChar Cell(int x, int y)
    {
        ScreenBuffer buffer = TScreen.ScreenBuffer!;
        return buffer.Data[y * (int)buffer.Width + x];
    }

    public static IEnumerable<TView> Descendants(TGroup group)
    {
        var result = new List<TView>();
        group.ForEachView(v =>
        {
            result.Add(v);
            if (v is TGroup child) result.AddRange(Descendants(child));
        });
        return result;
    }

    /// <summary>Delivers queued input to the program until the queue is empty (no modal loop).</summary>
    public static void Pump(TProgram app, int max = 50)
    {
        for (int i = 0; i < max; i++)
        {
            TEvent ev = default;
            app.GetEvent(ref ev);
            if (ev.What == Events.evNothing) return;
            app.HandleEvent(ref ev);
        }
    }

    /// <summary>
    /// Ownership parity with the cell writer: every cell the map gives to a probe shows that probe's glyph, and every cell
    /// showing a probe glyph is owned by that probe; shadow-dimmed probe cells are exactly the snapshot's shadow cells.
    /// </summary>
    public static int AssertProbeParity(TProgram app, SemanticSnapshot snapshot, IReadOnlyList<ProbeView> probes)
    {
        SemanticCellMap map = SemanticCellMap.Build(snapshot);
        var byGlyph = new Dictionary<char, int>();
        var probeNodes = new Dictionary<int, char>();
        foreach (ProbeView p in probes)
        {
            if (!Builder(app).Ids.TryGet(p, out SemanticId id)) continue;
            int index = snapshot.IndexOf(id);
            if (index < 0) continue;
            byGlyph[p.Glyph] = index;
            probeNodes[index] = p.Glyph;
        }
        var shadowed = new HashSet<(int, int)>();
        foreach (SemanticNode n in snapshot.Nodes)
            foreach (CellRect r in snapshot.ShadowOf(n))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                        shadowed.Add((x, y)); // overlapping casters may dim the same cell; the writer dims it once

        int checkedCells = 0;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                TScreenChar cell = Cell(x, y);
                int owner = map.OwnerAt(x, y);
                bool probeOwner = probeNodes.TryGetValue(owner, out char glyph);
                if (probeOwner)
                {
                    Assert.True(cell.Character == glyph,
                        $"cell {x},{y}: map owner draws '{glyph}', screen shows '{cell.Character}'");
                    bool dim = (byte)cell.Attr == 0x08;
                    Assert.True(dim == shadowed.Contains((x, y)),
                        $"cell {x},{y}: screen attribute {(byte)cell.Attr:X2}, snapshot shadow {shadowed.Contains((x, y))}");
                    checkedCells++;
                }
                if (byGlyph.TryGetValue(cell.Character, out int probeIndex))
                    Assert.True(owner == probeIndex,
                        $"cell {x},{y} shows '{cell.Character}' but the map owner is #{owner} ({(owner >= 0 ? snapshot.Nodes[owner].TypeName : "none")})");
            }
        return checkedCells;
    }
}
