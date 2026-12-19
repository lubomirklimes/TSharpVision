using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// Per-cell treatment of one styled frame, as one byte per cell (<see cref="Keep"/>, <see cref="GlyphOnly"/>,
/// <see cref="Replace"/>), built on the render thread from the <b>pinned</b> semantic snapshot. It is never written into
/// <c>TScreenChar</c> or <c>TVWrite</c>: the cell frame stays exactly what core wrote, and only which cell quads the GPU
/// draws changes.
/// </summary>
/// <remarks>
/// <para><b>Three layers.</b></para>
/// <list type="number">
/// <item><see cref="BuildModel"/>: the model treatment, the same rasterisation as <see cref="SemanticCellMap"/> (nodes in
/// paint order, each node's visible rectangles, then its parts' visible rectangles; last writer wins), so ownership and
/// occlusion are exactly the cell writer's (parity).</item>
/// <item><see cref="StyledPolicy(SemanticRole, CellTreatment, bool)"/>: what the renderer can really paint. With the default
/// UI text path every model treatment is kept (labels, captions, items, menu and status text are drawn from the model);
/// without it a text <c>Replace</c> is lowered to <c>GlyphOnly</c>, so the cell text stays on the styled
/// underlay. It never raises a treatment, so a <c>Keep</c> (unknown or custom views, editors) stays <c>Keep</c>.</item>
/// <item><see cref="ApplyFrameRules(Span{byte}, ScreenBuffer, uint, uint, int, int, ushort, bool)"/>, per frame against the
/// pinned cells: the caret cell is <c>Keep</c> (classic caret) unless the styled scene draws the caret (a focused input
/// field), and a grapheme cluster whose cells do not all have the same treatment is drawn classic (<c>Keep</c>)
/// over its whole span: a cluster is never half drawn or half suppressed.</item>
/// </list>
/// </remarks>
internal static class CellTreatmentMask
{
    public const byte Keep = (byte)CellTreatment.Keep;
    public const byte GlyphOnly = (byte)CellTreatment.GlyphOnly;
    public const byte Replace = (byte)CellTreatment.Replace;

    /// <summary>
    /// Writes the model treatment of every cell of <paramref name="snapshot"/> into <paramref name="mask"/>
    /// (<c>Columns * Rows</c> bytes, row-major): the cells no node reaches are <c>Keep</c>. Optionally the owning node
    /// index of each cell (-1 when none), for parity tests. Allocation-free.
    /// </summary>
    public static void BuildModel(SemanticSnapshot snapshot, Span<byte> mask, Span<int> owners = default)
    {
        int width = snapshot.Columns, height = snapshot.Rows;
        if (mask.Length < width * height) throw new ArgumentException("The mask is smaller than the snapshot.", nameof(mask));
        mask[..(width * height)].Clear();
        bool withOwners = !owners.IsEmpty;
        if (withOwners) owners[..(width * height)].Fill(-1);
        ReadOnlySpan<SemanticNode> nodes = snapshot.Nodes;
        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            foreach (CellRect r in snapshot.VisibleOf(node))
                Fill(mask, owners, withOwners, width, height, r, n, (byte)node.Treatment);
            foreach (ref readonly SemanticPart part in snapshot.PartsOf(node))
                foreach (CellRect r in snapshot.VisibleOf(part))
                    Fill(mask, owners, withOwners, width, height, r, n, (byte)part.Treatment);
        }
    }

    /// <summary>
    /// The styled mask: the model mask with <see cref="StyledPolicy(SemanticRole, CellTreatment, bool)"/> applied per node and part, in the same paint
    /// order (so the policy changes only treatments, never ownership).
    /// </summary>
    public static void BuildStyled(SemanticSnapshot snapshot, Span<byte> mask) => BuildStyled(snapshot, mask, textAvailable: false);

    /// <summary>
    /// The styled mask with the policy: with <paramref name="textAvailable"/> (the UI text-run path exists for this
    /// frame) text roles keep their model <c>Replace</c> and the styled scene draws their text once from the model;
    /// without it the policy lowers them to <c>GlyphOnly</c> for the whole frame (never half).
    /// </summary>
    public static void BuildStyled(SemanticSnapshot snapshot, Span<byte> mask, bool textAvailable)
    {
        int width = snapshot.Columns, height = snapshot.Rows;
        if (mask.Length < width * height) throw new ArgumentException("The mask is smaller than the snapshot.", nameof(mask));
        mask[..(width * height)].Clear();
        ReadOnlySpan<SemanticNode> nodes = snapshot.Nodes;
        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            byte t = StyledPolicy(node.Role, node.Treatment, textAvailable);
            foreach (CellRect r in snapshot.VisibleOf(node)) Fill(mask, default, false, width, height, r, n, t);
            foreach (ref readonly SemanticPart part in snapshot.PartsOf(node))
            {
                byte pt = StyledPolicy(part.Role, part.Treatment, textAvailable);
                foreach (CellRect r in snapshot.VisibleOf(part)) Fill(mask, default, false, width, height, r, n, pt);
            }
        }
    }

    /// <summary>Policy (no UI text path): see <see cref="StyledPolicy(SemanticRole, CellTreatment, bool)"/>.</summary>
    public static byte StyledPolicy(SemanticRole role, CellTreatment model) => StyledPolicy(role, model, textAvailable: false);

    /// <summary>
    /// The treatment the styled renderer gives a node or part of <paramref name="role"/> whose model treatment is
    /// <paramref name="model"/>. Without the UI text path it only lowers <c>Replace</c> to <c>GlyphOnly</c> for roles
    /// whose cells carry text the styled scene cannot draw; with it every value is the model's. Never raises a treatment.
    /// </summary>
    public static byte StyledPolicy(SemanticRole role, CellTreatment model, bool textAvailable)
    {
        if (model != CellTreatment.Replace || textAvailable) return (byte)model;
        return role switch
        {
            SemanticRole.Label or SemanticRole.ButtonFace
                or SemanticRole.CheckBox or SemanticRole.RadioButton or SemanticRole.MultiCheckBox
                or SemanticRole.MenuItem or SemanticRole.StatusItem => GlyphOnly,
            _ => Replace,
        };
    }

    /// <summary>
    /// Frame rules against the pinned cells (see the type remarks): caret cell <c>Keep</c>; a cluster (a lead and the
    /// trails that really follow it, never past the row) whose cells disagree becomes <c>Keep</c> over its whole span.
    /// Returns the number of clusters forced to classic.
    /// </summary>
    public static int ApplyFrameRules(Span<byte> mask, ScreenBuffer cells, uint cols, uint rows,
        int cursorX, int cursorY, ushort cursorType) =>
        ApplyFrameRules(mask, cells, cols, rows, cursorX, cursorY, cursorType, styledCaret: false);

    /// <summary>
    /// As above; with <paramref name="styledCaret"/> (the caret is inside a focused input field the styled scene
    /// draws a caret for) the caret cell keeps its treatment, so the field's glyph stays styled under a styled caret.
    /// </summary>
    public static int ApplyFrameRules(Span<byte> mask, ScreenBuffer cells, uint cols, uint rows,
        int cursorX, int cursorY, ushort cursorType, bool styledCaret)
    {
        // Caret first, so a caret on a cluster cell makes that whole cluster classic below.
        if (!styledCaret && cursorType != 0 && cursorX >= 0 && cursorY >= 0 && cursorX < cols && cursorY < rows)
            mask[cursorY * (int)cols + cursorX] = Keep;
        int forced = 0;
        for (uint row = 0; row < rows; row++)
        {
            int rowStart = (int)(row * cols);
            for (uint col = 0; col < cols; col++)
            {
                TScreenChar cell = cells.GetChar(col, row);
                if (cell.Kind == TScreenCellKind.Lead)
                {
                    int width = cell.CellWidth;
                    uint span = 1;
                    while (span < width && col + span < cols && cells.GetChar(col + span, row).Kind == TScreenCellKind.Trail)
                        span++;
                    if (span > 1)
                    {
                        byte first = mask[rowStart + (int)col];
                        bool mixed = false;
                        for (uint i = 1; i < span; i++)
                            if (mask[rowStart + (int)(col + i)] != first) { mixed = true; break; }
                        if (mixed)
                        {
                            mask.Slice(rowStart + (int)col, (int)span).Fill(Keep);
                            forced++;
                        }
                    }
                    col += span - 1;
                }
                // An orphan trail (its lead overwritten) draws no glyph of its own: nothing to unify.
            }
        }
        return forced;
    }

    /// <summary>
    /// Frame rule (<see cref="SemanticState.PanelSurface"/>): inside every visible rectangle of an Unknown node with
    /// that state, a <c>Keep</c> cell whose palette background is index 7, whose foreground is palette index 0 or an
    /// explicit RGB colour and which has no explicit background — the classic "text on the gray window surface" — becomes
    /// <c>GlyphOnly</c>: drawn on the window's styled panel, its glyph in the theme text colour (an explicit foreground as
    /// it is). Exact index equality, no colour matching; every other cell keeps its treatment. Runs before
    /// <see cref="ApplyFrameRules(Span{byte}, ScreenBuffer, uint, uint, int, int, ushort, bool)"/>, so the caret cell and
    /// mixed clusters are made <c>Keep</c> afterwards. Returns the number of cells changed. Allocation-free.
    /// </summary>
    public static int ApplyPanelSurface(Span<byte> mask, SemanticSnapshot snapshot, ScreenBuffer cells, uint cols, uint rows)
    {
        int changed = 0;
        ReadOnlySpan<SemanticNode> nodes = snapshot.Nodes;
        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            if (node.Role != SemanticRole.Unknown || (node.State & SemanticState.PanelSurface) == 0) continue;
            foreach (CellRect r in snapshot.VisibleOf(node))
            {
                CellRect c = r.Intersect(new CellRect(0, 0, (int)cols, (int)rows));
                for (int y = c.Y; y < c.Bottom; y++)
                {
                    int row = y * (int)cols;
                    for (int x = c.X; x < c.Right; x++)
                    {
                        if (mask[row + x] != Keep) continue;
                        TScreenChar cell = cells.GetChar((uint)x, (uint)y);
                        if (IsSurfaceCell(cell)) { mask[row + x] = GlyphOnly; changed++; }
                    }
                }
            }
        }
        return changed;
    }

    /// <summary>Palette background 7, palette foreground 0 or explicit foreground, no explicit background.</summary>
    internal static bool IsSurfaceCell(in TScreenChar cell)
    {
        byte attr = (byte)cell.Attr;
        return (attr & 0xF0) == 0x70 && cell.PackedBackgroundRgb == 0
            && ((attr & 0x0F) == 0 || cell.PackedForegroundRgb != 0);
    }

    private static void Fill(Span<byte> mask, Span<int> owners, bool withOwners, int width, int height,
        CellRect r, int owner, byte treatment)
    {
        CellRect c = r.Intersect(new CellRect(0, 0, width, height));
        for (int y = c.Y; y < c.Bottom; y++)
        {
            int row = y * width;
            mask.Slice(row + c.X, c.Width).Fill(treatment);
            if (withOwners) owners.Slice(row + c.X, c.Width).Fill(owner);
        }
    }
}
