using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>The native pointer shape the styled presentation asks for. Only shapes for real operations.</summary>
internal enum StyledPointerCursor : byte
{
    /// <summary>The system arrow: everything without a drag operation (gadgets, scroll bars, content, desktop).</summary>
    Default = 0,
    /// <summary>An active, enabled frame's title row of a <c>wfMove</c> window: <c>TFrame</c> drags the window from there.</summary>
    Move = 1,
    /// <summary>
    /// An active <c>wfGrow</c> frame's grow corner (the bottom row's last two cells): the only place Turbo Vision resizes
    /// from, bottom-right, so the diagonal NW–SE shape. No edge or other corner resizes, so no other resize shape exists.
    /// </summary>
    ResizeNwse = 2,
}

/// <summary>
/// Presentation hit map (UI thread). Built lazily from the same immutable <see cref="SemanticSnapshot"/> the
/// renderer projects (<c>SDLGpuRenderer.SceneFrame</c>), the same theme and the same drawable cell size, through
/// <see cref="StyledChromeGeometry"/> — the function the projection draws the close / zoom boxes with — so the clickable
/// region of a gadget is exactly its drawn pixels. Works in grid (source) pixels: the driver calls it after the Curvature
/// inverse, so the warp is undone once.
/// </summary>
/// <remarks>
/// <para><b>Routing</b> (<see cref="Route"/>, only for <c>windowButtonPlacement: frame</c>, the only placement whose box
/// leaves TFrame's hit cells): a pointer pixel inside a drawn box of the frame that owns the cell is delivered to a visible
/// cell of the gadget's logical zone (TFrame then applies its own flags, <c>CommandEnabled</c>, up/down and selection
/// rules unchanged); a pixel in a zone cell the box left behind is delivered to the nearest plain title cell of the same
/// frame (drag, double-click zoom: never an invisible close). Nothing else is ever moved. The driver keeps the offset
/// chosen at a press for the whole press (capture), so drags never jump and a release off the box does not fire it.</para>
/// <para><b>Scope</b>: only frames inside the topmost modal view's subtree act (Turbo Vision sends positional events
/// only there), and only active frames have gadgets (the semantic parts exist only then).</para>
/// <para><b>Inactive traffic lights</b> are render-only: they have no part and no delivery to a gadget zone. A
/// press on the slots they are drawn in (the three <c>left</c> slots of an inactive frame that shows any) is delivered to
/// a plain title cell of that frame, outside every TFrame gadget zone: Turbo Vision activates the window and nothing
/// else happens (TFrame acts on the release, and the captured release lands on the same title cell). Without this the
/// release over TFrame's close cells, which the lights cover, would close the window on the activating click.</para>
/// <para>No allocation per query; one rebuild per new scene / theme / cell size, reusing its arrays.</para>
/// </remarks>
internal sealed class StyledChromeHitMap
{
    private readonly record struct Gadget(int Frame, SemanticRole Role, PxRect Box, CellRect Reach, CellRect Zone, TPoint Delivery, TPoint Title);

    private SemanticSnapshot? _scene;
    private StyledTheme? _theme;
    private int _cw, _ch;
    private float _density;
    private int _cols, _rows;
    private int[] _owners = [];
    private byte[] _mask = [];
    private readonly List<Gadget> _gadgets = new();
    private int _modalRoot = -1;
    private bool _route;

    /// <summary>Rebuilds performed (tests, perf).</summary>
    public long Rebuilds { get; private set; }

    /// <summary>The scene the map currently describes.</summary>
    public SemanticSnapshot? Scene => _scene;

    public bool RoutesGadgets => _route;

    /// <summary>Brings the map up to date with the given inputs (no work when they are the ones it was built from).</summary>
    public void Update(SemanticSnapshot? scene, StyledTheme? theme, int cellWidth, int cellHeight, float density)
    {
        if (ReferenceEquals(scene, _scene) && ReferenceEquals(theme, _theme) && cellWidth == _cw && cellHeight == _ch
            && density == _density)
            return;
        _scene = scene;
        _theme = theme;
        _cw = cellWidth;
        _ch = cellHeight;
        _density = density;
        _gadgets.Clear();
        _modalRoot = -1;
        _route = false;
        _cols = _rows = 0;
        if (scene == null || theme == null || cellWidth <= 0 || cellHeight <= 0) return;
        Rebuilds++;
        _cols = scene.Columns;
        _rows = scene.Rows;
        int n = _cols * _rows;
        if (_owners.Length < n) { _owners = new int[n]; _mask = new byte[n]; }
        CellTreatmentMask.BuildModel(scene, _mask.AsSpan(0, n), _owners.AsSpan(0, n));
        ReadOnlySpan<SemanticNode> nodes = scene.Nodes;
        for (int i = 0; i < nodes.Length; i++)
            if ((nodes[i].State & SemanticState.Modal) != 0) _modalRoot = i;
        var g = new StyledChromeGeometry(theme, cellWidth, cellHeight, density);
        // `left` (traffic lights) is routed like `frame`.
        _route = g.RoutesGadgets;
        if (!_route) return;
        for (int f = 0; f < nodes.Length; f++)
        {
            ref readonly SemanticNode node = ref nodes[f];
            if (node.Role != SemanticRole.Frame || (node.State & SemanticState.Active) == 0) continue;
            ReadOnlySpan<SemanticPart> parts = scene.PartsOf(node);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (!StyledChromeGeometry.IsGadget(part.Role)) continue;
                bool close = part.Role == SemanticRole.CloseButton;
                TPoint delivery = new(-1, -1);
                foreach (CellRect r in scene.VisibleOf(part))
                {
                    // The visible zone cell nearest the frame edge the box is anchored to.
                    int x = close ? r.X : r.Right - 1;
                    if (delivery.x < 0 || (close ? x < delivery.x : x > delivery.x)) delivery = new TPoint(x, r.Y);
                }
                if (delivery.x < 0) continue;
                // A gadget that does not fit (a `left` slot past the frame) keeps an empty box: never clicked, and its
                // zone cells still act as title.
                g.GadgetBox(scene, f, part, out _, out PxRect hit);
                _gadgets.Add(new Gadget(f, part.Role, hit, g.Reach(part.Bounds, hit), part.Bounds, delivery,
                    NearestTitleCell(f, node, parts, part.Bounds, close)));
            }
        }
        if (theme.Decoration.WindowButtons == StyledWindowButtonStyle.Traffic
            && theme.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Left)
            AddInertSlots(scene, g);
    }

    private static readonly SemanticRole[] SlotRoles = [SemanticRole.CloseButton, SemanticRole.MinimizeButton, SemanticRole.ZoomButton];

    // The slots of an inactive frame's render-only lights deliver to a neutral title cell (see the remarks).
    private void AddInertSlots(SemanticSnapshot scene, in StyledChromeGeometry g)
    {
        const SemanticState anyInert = SemanticState.InertClose | SemanticState.InertMinimize | SemanticState.InertZoom;
        ReadOnlySpan<SemanticNode> nodes = scene.Nodes;
        for (int f = 0; f < nodes.Length; f++)
        {
            ref readonly SemanticNode node = ref nodes[f];
            if (node.Role != SemanticRole.Frame || (node.State & SemanticState.Active) != 0) continue;
            foreach (ref readonly SemanticPart title in scene.PartsOf(node))
            {
                if (title.Role != SemanticRole.TitleBar || (title.State & anyInert) == 0) continue;
                TPoint neutral = NeutralTitleCell(f, node);
                if (neutral.x < 0) break;
                foreach (SemanticRole role in SlotRoles)
                {
                    var slot = new SemanticPart { Role = role, Bounds = title.Bounds };
                    if (!g.GadgetBox(scene, f, slot, out _, out PxRect hit)) continue;
                    _gadgets.Add(new Gadget(f, role, hit, g.Reach(title.Bounds, hit), default, neutral, neutral));
                }
                break;
            }
        }
    }

    // A visible title cell of frame node f that no TFrame gadget zone can cover: local column 5 or later (the close zone
    // is 2..4) and left of the right-hand gadgets (minimize starts at width - 8 at the earliest). (-1, -1) when none.
    private TPoint NeutralTitleCell(int frame, in SemanticNode node)
    {
        int y = node.Bounds.Y;
        for (int x = node.Bounds.X + 5; x < node.Bounds.Right - 8; x++)
            if ((uint)x < (uint)_cols && (uint)y < (uint)_rows && _owners[y * _cols + x] == frame) return new TPoint(x, y);
        return new TPoint(-1, -1);
    }

    // The first cell of the title row past the zone (away from the frame edge) that the frame owns and no gadget zone
    // covers: where TFrame drags (or double-click zooms) instead.
    private TPoint NearestTitleCell(int frame, in SemanticNode node, ReadOnlySpan<SemanticPart> parts, CellRect zone, bool close)
    {
        int y = zone.Y, step = close ? 1 : -1;
        for (int x = close ? zone.Right : zone.X - 1; x >= node.Bounds.X && x < node.Bounds.Right; x += step)
        {
            if ((uint)x >= (uint)_cols || (uint)y >= (uint)_rows || _owners[y * _cols + x] != frame) continue;
            bool inZone = false;
            foreach (ref readonly SemanticPart p in parts)
                if (StyledChromeGeometry.IsGadget(p.Role) && p.Bounds.Contains(x, y)) { inZone = true; break; }
            if (!inZone) return new TPoint(x, y);
        }
        return new TPoint(-1, -1);
    }

    /// <summary>The node owning <paramref name="cell"/> in the map's scene, -1 for none or outside the grid.</summary>
    public int OwnerAt(TPoint cell) =>
        (uint)cell.x < (uint)_cols && (uint)cell.y < (uint)_rows ? _owners[cell.y * _cols + cell.x] : -1;

    private bool InModalScope(int node)
    {
        if (_modalRoot < 0 || _scene == null) return true;
        ReadOnlySpan<SemanticNode> nodes = _scene.Nodes;
        for (int p = node, guard = 0; p >= 0 && guard < 4096; p = nodes[p].Parent, guard++)
            if (p == _modalRoot) return true;
        return false;
    }

    /// <summary>
    /// The cell a press at grid pixel (<paramref name="px"/>, <paramref name="py"/>), naturally over
    /// <paramref name="cell"/>, is delivered to (see the type remarks). Returns <paramref name="cell"/> unchanged whenever
    /// no drawn gadget is involved.
    /// </summary>
    public TPoint Route(int px, int py, TPoint cell)
    {
        if (!_route || _gadgets.Count == 0) return cell;
        int owner = OwnerAt(cell);
        if (owner < 0 || !InModalScope(owner)) return cell;
        float x = px + 0.5f, y = py + 0.5f;
        foreach (Gadget g in _gadgets)
        {
            if (g.Frame != owner || !g.Reach.Contains(cell.x, cell.y)) continue;
            if (x >= g.Box.X0 && x < g.Box.X1 && y >= g.Box.Y0 && y < g.Box.Y1) return g.Delivery;
        }
        foreach (Gadget g in _gadgets)
            if (g.Frame == owner && g.Zone.Contains(cell.x, cell.y)) return g.Title.x >= 0 ? g.Title : cell;
        return cell;
    }

    /// <summary>
    /// The pointer shape for an idle pointer at grid pixel (<paramref name="px"/>, <paramref name="py"/>) over
    /// <paramref name="cell"/>: from the topmost owner, the routed cell and the parts that really drag or resize.
    /// </summary>
    public StyledPointerCursor CursorAt(int px, int py, TPoint cell)
    {
        if (_scene == null) return StyledPointerCursor.Default;
        int owner = OwnerAt(cell);
        if (owner < 0 || !InModalScope(owner)) return StyledPointerCursor.Default;
        ref readonly SemanticNode node = ref _scene.Nodes[owner];
        if (node.Role != SemanticRole.Frame || (node.State & SemanticState.Active) == 0 || (node.State & SemanticState.Enabled) == 0)
            return StyledPointerCursor.Default;
        TPoint routed = Route(px, py, cell);
        StyledPointerCursor shape = StyledPointerCursor.Default;
        foreach (ref readonly SemanticPart part in _scene.PartsOf(node))
        {
            bool over = false;
            foreach (CellRect r in _scene.VisibleOf(part)) if (r.Contains(routed.x, routed.y)) { over = true; break; }
            if (!over) continue;
            switch (part.Role)
            {
                case SemanticRole.CloseButton:
                case SemanticRole.ZoomButton:
                case SemanticRole.MinimizeButton:
                    return StyledPointerCursor.Default;   // a gadget wins over the title it lies in
                case SemanticRole.GrowHandle:
                    return StyledPointerCursor.ResizeNwse;
                case SemanticRole.TitleBar when (part.State & SemanticState.Movable) != 0:
                    shape = StyledPointerCursor.Move;
                    break;
            }
        }
        return shape;
    }
}
