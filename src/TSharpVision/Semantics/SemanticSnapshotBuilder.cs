using TSharpVision.Constants;

namespace TSharpVision.Semantics;

/// <summary>
/// Builds <see cref="SemanticSnapshot"/>s by walking a view tree on the UI thread. The tree is read, never changed: no
/// view is drawn, no state flag, buffer, lock or cursor is touched, so capturing cannot change the cell screen or event
/// outcomes.
/// </summary>
/// <remarks>
/// <para><b>Geometry.</b> The visible cells of a view are exactly the cells <c>TVWrite</c> lets it write: its own extent
/// (<c>L0</c>), then at every level up to the root the owner's <c>ChildClip</c> (<c>L10</c>, not the owner's own extent)
/// minus every shown sibling above it (<c>L20</c>). The builder computes that top-down: each child gets a pass region
/// (what its owner lets through, minus the siblings above), and its visible cells are its rectangle ∩ its pass region.
/// A hidden view (<c>sfVisible</c> clear) and its subtree write nothing and are left out. Shadows of <c>sfShadow</c>
/// views are recorded on the caster as the cells of lower siblings they dim; they never change a cell's owner.</para>
/// <para><b>Buffered groups.</b> The walk reads the tree, not the draw calls, so the children of a group whose cached
/// buffer is blitted without calling their <c>Draw()</c> are described all the same.</para>
/// <para><b>Identity.</b> One builder owns one <see cref="SemanticIdTable"/>; capture the same tree with the same builder
/// to keep ids. The builder keeps no strong reference to a view between captures.</para>
/// </remarks>
internal sealed class SemanticSnapshotBuilder
{
    private readonly SemanticIdTable _ids = new();
    private readonly SemanticAdapters _adapters = new();
    private readonly Stack<CellRegion> _regionPool = new();
    private readonly Stack<List<TView>> _listPool = new();
    private readonly Stack<List<CellRegion?>> _passPool = new();
    private readonly List<CellSpan> _mergeScratch = new();
    private readonly List<SemanticNode> _nodes = new();
    private readonly List<SemanticPart> _parts = new();
    private readonly List<CellRect> _rects = new();
    private readonly List<SemanticShadowCell> _shadowCells = new();
    private SemanticShadowCell[] _lastShadowUnder = [];
    private readonly List<SemanticShadowCell> _coverCells = new();
    private SemanticShadowCell[] _lastCoverUnder = [];
    private readonly SemanticNodeWriter _writer = new();
    private readonly SemanticTextCache _text = new();
    // Content each node had in the previous capture (by id): an unchanged node reuses that immutable object. Two
    // generations, like the text cache, so ids that left the tree are dropped after one capture. Holds no view.
    private Dictionary<SemanticId, SemanticContent> _content = new();
    private Dictionary<SemanticId, SemanticContent> _previousContent = new();
    private SemanticSceneData? _lastScene;
    private long _sequence;
    private bool _capturing;

    public SemanticIdTable Ids => _ids;

    internal SemanticTextCache Text => _text;

    /// <summary>Diagnostics and tests: scenes built with new arrays, and captures that reused the previous scene.</summary>
    internal long ScenesBuilt { get; private set; }
    internal long ScenesReused { get; private set; }
    internal int CachedContentCount => _content.Count + _previousContent.Count;

    // Tests: the content objects the builder keeps between captures.
    internal IEnumerable<SemanticContent> CachedContent() => _content.Values.Concat(_previousContent.Values);

    /// <summary>Captures the tree under <paramref name="root"/>, which must be the top of its tree (no owner). UI thread.</summary>
    /// <exception cref="ArgumentException"><paramref name="root"/> has an owner.</exception>
    /// <exception cref="InvalidOperationException">Called re-entrantly from inside a capture.</exception>
    public SemanticSnapshot Capture(TGroup root) => Capture(root, TSharpVision.Drivers.ScreenGeneration.Current);

    /// <summary>
    /// Captures <paramref name="root"/> and stamps the snapshot with <paramref name="frameGeneration"/>. When the scene
    /// comes out identical to the previous capture's, the new snapshot shares its arrays (no array is allocated or
    /// changed); otherwise fresh arrays are built. Either way no earlier snapshot is touched.
    /// </summary>
    public SemanticSnapshot Capture(TGroup root, long frameGeneration)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.owner != null)
            throw new ArgumentException("Capture the root of a view tree (a view without an owner).", nameof(root));
        if (_capturing) throw new InvalidOperationException("A semantic capture is already running on this builder.");
        _capturing = true;
        bool completed = false;
        try
        {
            _nodes.Clear();
            _parts.Clear();
            _rects.Clear();
            _shadowCells.Clear();
            _coverCells.Clear();
            var rootRect = new CellRect(root.origin.x, root.origin.y, root.size.x, root.size.y);
            CellRegion pass = Rent();
            pass.SetRect(rootRect);
            EmitView(root, root.origin, pass, parent: -1, depth: 0, ownerEnabled: true);
            Return(pass);
            int columns = Math.Max(0, root.size.x), rows = Math.Max(0, root.size.y);
            SemanticSceneData scene;
            if (_lastScene != null && _lastScene.SameAs(columns, rows, _nodes, _parts, _rects))
            {
                scene = _lastScene;
                ScenesReused++;
            }
            else
            {
                scene = new SemanticSceneData(columns, rows, _nodes.ToArray(), _parts.ToArray(), _rects.ToArray());
                _lastScene = scene;
                ScenesBuilt++;
            }
            completed = true;
            // The previous capture's array when the cells under shadows are the same (no allocation).
            SemanticShadowCell[] under = _shadowCells.Count == 0 ? []
                : System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_shadowCells).SequenceEqual(_lastShadowUnder)
                    ? _lastShadowUnder : _shadowCells.ToArray();
            _lastShadowUnder = under;
            // Likewise for the cells the windows' ring hides.
            SemanticShadowCell[] cover = _coverCells.Count == 0 ? []
                : System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_coverCells).SequenceEqual(_lastCoverUnder)
                    ? _lastCoverUnder : _coverCells.ToArray();
            _lastCoverUnder = cover;
            return new SemanticSnapshot(++_sequence, frameGeneration, scene, under, cover);
        }
        finally
        {
            _capturing = false;
            _writer.Reset();
            // Scratch keeps no strings or content of this capture beyond the caches' bounded generations.
            _nodes.Clear();
            _parts.Clear();
            _rects.Clear();
            _shadowCells.Clear();
            _coverCells.Clear();
            _text.EndCapture();
            (_previousContent, _content) = (_content, _previousContent);
            _content.Clear();
            if (!completed) _lastScene = null;
        }
    }

    // The content object for `id`: the previous capture's when its values are unchanged, else a new one.
    private SemanticContent? ContentFor(SemanticId id)
    {
        if (!_writer.HasContent) return null;
        ref readonly SemanticContentDraft draft = ref _writer.Content;
        if ((_previousContent.Remove(id, out SemanticContent? known) || _content.TryGetValue(id, out known))
            && known.Matches(in draft))
        {
            _content[id] = known;
            return known;
        }
        var fresh = new SemanticContent(in draft);
        _content[id] = fresh;
        return fresh;
    }

    // Emits `view` (whose absolute top-left is `abs`, and whose pass region is `pass`), then its subtree.
    private void EmitView(TView view, TPoint abs, CellRegion pass, int parent, int depth, bool ownerEnabled)
    {
        var bounds = new CellRect(abs.x, abs.y, view.size.x, view.size.y);
        CellRegion visible = Rent();
        visible.SetIntersection(pass, bounds);

        bool enabled = ownerEnabled && (view.state & Views.sfDisabled) == 0;
        SemanticState state = BaseState(view, enabled);
        if (visible.IsEmpty) state |= SemanticState.Obscured;

        _writer.Begin(this, view, abs, visible, enabled);
        _adapters.Describe(view, _writer);

        int visibleStart = _rects.Count;
        visible.AppendRects(_rects);
        int visibleCount = _rects.Count - visibleStart;

        int partStart = _parts.Count;
        _writer.FlushParts(_parts, _rects, visible);
        int partCount = _parts.Count - partStart;

        int index = _nodes.Count;
        SemanticId id = _ids.Of(view);
        _nodes.Add(new SemanticNode
        {
            Id = id,
            Parent = parent,
            Depth = depth,
            Role = _writer.Role,
            State = state | _writer.ExtraState,
            Treatment = _writer.Treatment,
            Bounds = bounds,
            TypeName = view.GetType().Name,
            Content = ContentFor(id),
            VisibleStart = visibleStart,
            VisibleCount = visibleCount,
            PartStart = partStart,
            PartCount = partCount,
        });
        _writer.Reset();
        Return(visible);

        if (view is TGroup group && group.last != null)
            EmitChildren(group, abs, pass, index, depth + 1, enabled);
    }

    private void EmitChildren(TGroup group, TPoint abs, CellRegion pass, int parentIndex, int depth, bool enabled)
    {
        List<TView> topFirst = RentList();
        // First() is the topmost child; the ring runs First() → … → last (bottom-most).
        TView? first = group.First();
        for (TView? p = first; p != null; p = p.Next)
        {
            topFirst.Add(p);
            if (ReferenceEquals(p, group.last)) break;
            if (topFirst.Count > 1_000_000) throw new InvalidOperationException("Corrupt sibling ring.");
        }

        TRect clip = group.ChildClip;
        CellRect clipAbs = ToAbs(clip, abs);
        CellRegion remaining = Rent();
        remaining.SetIntersection(pass, clipAbs);

        // Top-down: each shown child's pass region is what is left after the siblings above it. Only the rows and
        // columns the child or its own children can use are kept (its rectangle and, for a group, its ChildClip).
        // Pooled per-child slots: no array per group per capture.
        List<CellRegion?> passes = RentPasses(topFirst.Count);
        List<CellRegion?>? shadows = null;
        for (int i = 0; i < topFirst.Count; i++)
        {
            TView child = topFirst[i];
            if ((child.state & Views.sfVisible) == 0) continue;
            CellRect rect = AbsRect(child, abs);
            CellRect reach = child is TGroup g ? Union(rect, ToAbs(g.ChildClip, new TPoint(rect.X, rect.Y))) : rect;
            CellRegion childPass = Rent();
            childPass.SetIntersection(remaining, reach);
            passes[i] = childPass;
            if (rect.IsEmpty) continue;
            remaining.SubtractRect(rect);
            // A shadow dims what the owner lets through below the caster: remaining, right after the caster.
            if ((child.state & Views.sfShadow) != 0 && ShadowStrips(rect) is CellRegion strips)
            {
                strips.IntersectRegion(remaining);
                (shadows ??= RentPasses(topFirst.Count))[i] = strips;
            }
        }

        // Paint order: bottom-most first.
        for (int i = topFirst.Count - 1; i >= 0; i--)
        {
            if (passes[i] is not CellRegion childPass) continue;
            TView child = topFirst[i];
            TPoint childAbs = new(abs.x + child.origin.x, abs.y + child.origin.y);
            int nodeIndex = _nodes.Count;
            EmitView(child, childAbs, childPass, parentIndex, depth, enabled);
            if (shadows?[i] is CellRegion strips)
                RecordShadow(nodeIndex, topFirst, i, abs, strips);
            if (child is TWindow or TMenuBox && i + 1 < topFirst.Count)
                RecordCoverUnder(child, topFirst, i, abs, childPass);
        }

        ReturnPasses(passes);
        if (shadows != null) ReturnPasses(shadows);
        Return(remaining);
        ReturnList(topFirst);
    }

    private List<CellRegion?> RentPasses(int count)
    {
        List<CellRegion?> list = _passPool.Count > 0 ? _passPool.Pop() : new List<CellRegion?>();
        for (int i = 0; i < count; i++) list.Add(null);
        return list;
    }

    private void ReturnPasses(List<CellRegion?> list)
    {
        foreach (CellRegion? r in list) if (r != null) Return(r);
        list.Clear();
        _passPool.Push(list);
    }

    private static CellRect ToAbs(TRect r, TPoint origin) =>
        new(origin.x + r.a.x, origin.y + r.a.y, r.b.x - r.a.x, r.b.y - r.a.y);

    private static CellRect Union(CellRect a, CellRect b)
    {
        if (b.IsEmpty) return a;
        if (a.IsEmpty) return b;
        int x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y);
        return new CellRect(x0, y0, Math.Max(a.Right, b.Right) - x0, Math.Max(a.Bottom, b.Bottom) - y0);
    }

    // The two strips TVWrite.L20 dims for a shadow caster at `body`, or null when the shadow size is empty.
    private CellRegion? ShadowStrips(CellRect body)
    {
        TPoint shadow = TView.shadowSize;
        if (shadow.x <= 0 && shadow.y <= 0) return null;
        CellRegion strips = Rent();
        CellRegion right = Rent();
        // Right strip: columns [right, right + shadow.x) on rows [top + shadow.y, bottom).
        right.SetRect(new CellRect(body.Right, body.Y + shadow.y, shadow.x, body.Height - shadow.y));
        // Bottom strip: columns [left + shadow.x, left + shadow.x + width) on rows [bottom, bottom + shadow.y).
        strips.SetRect(new CellRect(body.X + shadow.x, body.Bottom, body.Width, shadow.y));
        MergeInto(strips, right);
        Return(right);
        return strips;
    }

    // Records on the caster's node the cells of `strips` (its shadow strips inside what its owner lets through below
    // it) that a shown sibling below it covers: the cells TVWrite writes with the shadow attribute.
    private void RecordShadow(int nodeIndex, List<TView> topFirst, int index, TPoint ownerAbs, CellRegion strips)
    {
        // Keep only cells some shown lower sibling covers.
        CellRegion uncovered = Rent();
        uncovered.CopyFrom(strips);
        for (int j = index + 1; j < topFirst.Count; j++)
        {
            TView lower = topFirst[j];
            if ((lower.state & Views.sfVisible) == 0 || lower.size.x <= 0 || lower.size.y <= 0) continue;
            uncovered.SubtractRect(AbsRect(lower, ownerAbs));
        }
        strips.SubtractRegion(uncovered);
        Return(uncovered);

        if (!strips.IsEmpty)
        {
            int start = _rects.Count;
            strips.AppendRects(_rects);
            SemanticNode node = _nodes[nodeIndex];
            _nodes[nodeIndex] = node with { ShadowStart = start, ShadowCount = _rects.Count - start };
            RecordShadowUnder(topFirst, index, ownerAbs, start, _rects.Count);
        }
    }

    // For each shadowed cell (rects [start, end)) the attribute the topmost shown lower sibling holds there in
    // its own group buffer, the cell TVWrite received before applyShadow(). Read only: nothing is drawn or written. A
    // lower sibling that is not a group with a live buffer has no such copy; its cell is not listed.
    private void RecordShadowUnder(List<TView> topFirst, int index, TPoint ownerAbs, int start, int end)
    {
        for (int r = start; r < end; r++)
        {
            CellRect rect = _rects[r];
            for (int y = rect.Y; y < rect.Bottom; y++)
                for (int x = rect.X; x < rect.Right; x++)
                    if (LowerCell(topFirst, index, ownerAbs, x, y) is { } cell)
                        _shadowCells.Add(Under(x, y, cell));
        }
    }

    // For each cell of the outer ring of a window or menu box (that its pass lets it write) the attribute
    // the topmost shown lower sibling holds there in its own group buffer: the lower view's cell the caster hides. Read
    // only, as RecordShadowUnder.
    private void RecordCoverUnder(TView caster, List<TView> topFirst, int index, TPoint ownerAbs, CellRegion pass)
    {
        CellRect body = AbsRect(caster, ownerAbs);
        if (body.IsEmpty) return;
        for (int y = body.Y; y < body.Bottom; y++)
        {
            bool edgeRow = y == body.Y || y == body.Bottom - 1;
            for (int x = body.X; x < body.Right; x++)
            {
                if (!edgeRow && x != body.X && x != body.Right - 1) { x = body.Right - 2; continue; }
                if (!pass.Contains(x, y)) continue;
                if (LowerCell(topFirst, index, ownerAbs, x, y) is { } cell)
                    _coverCells.Add(Under(x, y, cell));
            }
        }
    }

    // The attribute and the explicit RGB channels of the lower cell.
    private static SemanticShadowCell Under(int x, int y, in TScreenChar cell) =>
        new(x, y, (byte)cell.Attr, cell.PackedForegroundRgb, cell.PackedBackgroundRgb);

    // The cell the topmost shown sibling below topFirst[index] holds at (x, y) in its own buffer, or null when there is
    // no such copy (or no sibling covers the cell).
    private static TScreenChar? LowerCell(List<TView> topFirst, int index, TPoint ownerAbs, int x, int y)
    {
        for (int j = index + 1; j < topFirst.Count; j++)
            if (Covers(topFirst[j], ownerAbs, x, y)) return OwnCell(topFirst[j], ownerAbs, x, y); // the topmost wrote the cell
        return null;
    }

    private static bool Covers(TView view, TPoint ownerAbs, int x, int y) =>
        (view.state & Views.sfVisible) != 0 && view.size.x > 0 && view.size.y > 0 && AbsRect(view, ownerAbs).Contains(x, y);

    // What a view drew at (x, y), read from its group buffer. A window's buffer is exactly that. Another group, such as the
    // desktop under a dialog that runs in the application, composes its windows with the shadows they cast on each other, so
    // the topmost window there is asked first; its own buffer, when it has one, is the answer only for the rest.
    private static TScreenChar? OwnCell(TView view, TPoint ownerAbs, int x, int y)
    {
        if (view is not TGroup group) return null;
        CellRect body = AbsRect(view, ownerAbs);
        if (group is not TWindow && group.First() is { } first)
        {
            var origin = new TPoint(body.X, body.Y);
            TRect clip = group.ChildClip; // a group box draws its border outside it
            bool inside = x - body.X >= clip.a.x && x - body.X < clip.b.x && y - body.Y >= clip.a.y && y - body.Y < clip.b.y;
            TView? child = inside ? first : null;
            while (child != null)
            {
                if (Covers(child, origin, x, y))
                {
                    if (OwnCell(child, origin, x, y) is { } cell) return cell;
                    break;
                }
                child = ReferenceEquals(child.Next, first) ? null : child.Next;
            }
        }
        // A live group buffer always has the group's size (TGroup.LiveBuffer), row stride size.x.
        int at = (y - body.Y) * view.size.x + (x - body.X);
        return group.LiveBuffer is { } buffer && at < buffer.Size ? buffer.Data[at] : null;
    }

    // Union of two regions without overlap: a's spans plus b's spans minus a, re-sorted.
    private void MergeInto(CellRegion a, CellRegion b)
    {
        CellRegion extra = Rent();
        extra.CopyFrom(b);
        extra.SubtractRegion(a);
        List<CellSpan> all = _mergeScratch;
        all.Clear();
        a.AppendSpansTo(all);
        extra.AppendSpansTo(all);
        all.Sort(s_spanOrder);
        a.Clear();
        foreach (CellSpan s in all) a.AddSpanSorted(s);
        all.Clear();
        Return(extra);
    }

    private static readonly Comparison<CellSpan> s_spanOrder =
        static (p, q) => p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.X0.CompareTo(q.X0);

    private static CellRect AbsRect(TView view, TPoint ownerAbs) =>
        new(ownerAbs.x + view.origin.x, ownerAbs.y + view.origin.y, view.size.x, view.size.y);

    private static SemanticState BaseState(TView view, bool enabled)
    {
        ushort s = view.state;
        SemanticState state = SemanticState.None;
        if (enabled) state |= SemanticState.Enabled;
        if ((s & Views.sfFocused) != 0) state |= SemanticState.Focused;
        if ((s & Views.sfSelected) != 0) state |= SemanticState.Selected;
        if ((s & Views.sfActive) != 0) state |= SemanticState.Active;
        if ((s & Views.sfModal) != 0) state |= SemanticState.Modal;
        if ((s & Views.sfDragging) != 0) state |= SemanticState.Dragging;
        if ((s & Views.sfShadow) != 0) state |= SemanticState.Shadowed;
        return state;
    }

    internal SemanticId IdOf(TView view) => _ids.Of(view);

    private CellRegion Rent() => _regionPool.Count > 0 ? _regionPool.Pop() : new CellRegion();

    private void Return(CellRegion region)
    {
        region.Clear();
        _regionPool.Push(region);
    }

    private List<TView> RentList() => _listPool.Count > 0 ? _listPool.Pop() : new List<TView>();

    private void ReturnList(List<TView> list)
    {
        list.Clear(); // no view stays referenced between captures
        _listPool.Push(list);
    }
}
