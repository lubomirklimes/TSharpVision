using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// One UI text quad: a rectangle of the text atlas drawn 1:1 at integer device pixels, tinted with
/// <see cref="Color"/> (white for colour glyph spans), clipped on the CPU to <see cref="ClipX0"/>.. (one visible
/// rectangle of the owning node or part).
/// </summary>
internal struct StyledTextQuad
{
    public float X0, Y0, X1, Y1;
    public float U0, V0, U1, V1;
    public float ClipX0, ClipY0, ClipX1, ClipY1;
    public uint Color;
}

/// <summary>
/// Driver-owned instance lists of one styled frame: underlay instances (drawn before the cell background pass), overlay
/// instances (after the cluster and text passes), contiguous in <see cref="Instances"/>, and the UI text quads. Reused
/// between frames; arrays grow geometrically and are never handed to anyone else (the GPU reads
/// transfer-buffer copies). The projection's overlay is followed by at most one per-frame instance (the styled caret).
/// </summary>
internal sealed class StyledInstanceBatch
{
    private StyledShapeInstance[] _items = new StyledShapeInstance[256];
    private StyledShapeInstance[] _overlay = new StyledShapeInstance[64];
    private StyledTextQuad[] _text = new StyledTextQuad[64];
    private StyledTextQuad[] _image = new StyledTextQuad[4];
    private int _count, _overlayCount, _textCount, _imageCount, _projectedOverlay;

    public int UnderlayCount { get; private set; }
    public int OverlayCount { get; private set; }
    public int Count => UnderlayCount + OverlayCount;
    public int TextCount => _textCount;
    public ReadOnlySpan<StyledShapeInstance> Instances => _items.AsSpan(0, Count);
    public ReadOnlySpan<StyledShapeInstance> Underlay => _items.AsSpan(0, UnderlayCount);
    public ReadOnlySpan<StyledShapeInstance> Overlay => _items.AsSpan(UnderlayCount, OverlayCount);
    public ReadOnlySpan<StyledTextQuad> Text => _text.AsSpan(0, _textCount);

    /// <summary>Quads of the theme logo (sampled from the logo texture, drawn before the UI text).</summary>
    public ReadOnlySpan<StyledTextQuad> Image => _image.AsSpan(0, _imageCount);
    public int ImageCount => _imageCount;

    /// <summary>Text runs the projection could not place (atlas full even after a reset). Diagnostics.</summary>
    public int DroppedTextRuns { get; set; }

    /// <summary>True when a run did not fit the text atlas during the last projection (the caller resets and projects again).</summary>
    public bool TextAtlasFull { get; set; }

    public void Clear()
    {
        _count = 0; _overlayCount = 0; _textCount = 0; _imageCount = 0; _projectedOverlay = 0;
        UnderlayCount = 0; OverlayCount = 0; DroppedTextRuns = 0; TextAtlasFull = false;
    }

    public void AddUnderlay(in StyledShapeInstance i)
    {
        if (i.IsClippedAway) return;
        if (_count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
        _items[_count++] = i;
    }

    public void AddOverlay(in StyledShapeInstance i)
    {
        if (i.IsClippedAway) return;
        if (_overlayCount == _overlay.Length) Array.Resize(ref _overlay, _overlay.Length * 2);
        _overlay[_overlayCount++] = i;
    }

    public void AddText(in StyledTextQuad q)
    {
        if (Math.Min(q.X1, q.ClipX1) <= Math.Max(q.X0, q.ClipX0) || Math.Min(q.Y1, q.ClipY1) <= Math.Max(q.Y0, q.ClipY0)) return;
        if (_textCount == _text.Length) Array.Resize(ref _text, _text.Length * 2);
        _text[_textCount++] = q;
    }

    public void AddImage(in StyledTextQuad q)
    {
        if (Math.Min(q.X1, q.ClipX1) <= Math.Max(q.X0, q.ClipX0) || Math.Min(q.Y1, q.ClipY1) <= Math.Max(q.Y0, q.ClipY0)) return;
        if (_imageCount == _image.Length) Array.Resize(ref _image, _image.Length * 2);
        _image[_imageCount++] = q;
    }

    /// <summary>Appends the overlay after the underlay (end of a projection), with room for one per-frame instance.</summary>
    public void Complete()
    {
        UnderlayCount = _count;
        if (_count + _overlayCount + 1 > _items.Length)
            Array.Resize(ref _items, Math.Max(_items.Length * 2, _count + _overlayCount + 1));
        _overlay.AsSpan(0, _overlayCount).CopyTo(_items.AsSpan(_count));
        _projectedOverlay = _overlayCount;
        OverlayCount = _overlayCount;
    }

    /// <summary>Sets (or removes, null) the per-frame overlay instance after the projected overlay (the styled caret).</summary>
    public void SetFrameOverlay(StyledShapeInstance? caret)
    {
        OverlayCount = _projectedOverlay;
        if (caret is { } c && !c.IsClippedAway)
        {
            _items[UnderlayCount + _projectedOverlay] = c;
            OverlayCount++;
        }
    }
}

/// <summary>
/// Inputs and per-scene outputs of one projection (owned by the pipeline's styled cache; never shared).
/// </summary>
internal sealed class StyledProjectionInput
{
    /// <summary>The UI text path, or null: then text roles stay <c>GlyphOnly</c> (the policy) for the whole frame.</summary>
    public IStyledTextLayout? Text;

    /// <summary>Renderer-local hover cell (-1: none). Presentation only: never written back to a view.</summary>
    public int HoverX = -1, HoverY = -1;

    /// <summary>Model owner node of every cell (<see cref="CellTreatmentMask.BuildModel"/>), -1 where none.</summary>
    public int[] Owners = [];

    /// <summary>
    /// The 16-colour table the cell pass uses this frame, for the ring fill under a window's inset panel
    /// (<see cref="SemanticSnapshot.CoverUnder"/>); null: no ring fill.
    /// </summary>
    public StyledCellPalette? CellPalette;

    /// <summary>Output: per-cell glyph colour (straight RGBA) for <c>GlyphOnly</c> cells, 0 = keep the cell's own colour.</summary>
    public uint[] GlyphColors = [];

    /// <summary>
    /// Output: the background (straight RGBA) of the cells whose ink a part of the node chose, 0 elsewhere. A later part
    /// that only colours text finds here what its ink must read on, and the per-frame inks leave these cells alone.
    /// </summary>
    public uint[] Papers = [];

    /// <summary>Output: the cells where a styled caret replaces the classic cursor (focused input fields).</summary>
    public readonly List<CellRect> CaretRegions = new();

    internal CellRect[] PainterClips = [];

    // StyledContentInk's table and what it was made for.
    internal readonly uint[] SyntaxInks = new uint[16];
    internal StyledTheme? SyntaxTheme;
    internal int SyntaxPlain = -1;
    internal uint SyntaxPaper;
}

/// <summary>
/// Render-scene projection: turns a pinned, immutable <see cref="SemanticSnapshot"/> into styled instances and UI
/// text quads. Geometry comes from the snapshot only; cells are converted with the drawable cell
/// size (HiDPI drawable pixels). Colours come only from <see cref="StyledTheme"/> tokens.
/// </summary>
/// <remarks>
/// <para><b>Painter-order compositing.</b> Everything drawn <i>before</i> the cells (the underlay) is clipped
/// to the node's <i>painter clip</i> — its bounds ∩ its ancestors' painter clips ∩ the grid, the region Turbo Vision
/// lets the view write — and drawn back to front over an opaque base fill. A later node therefore covers an earlier one
/// exactly where it paints, and a transparent pixel (a window's or menu's rounded corner) reveals whatever was painted
/// below it: the desktop, or the styled surface of a lower window. Window frames and menu boxes have no surface fill of
/// their own. Everything drawn <i>after</i> the cells (UI text, icons, check marks, window shadows, the caret) is
/// clipped to <b>visible</b> cells, so nothing of a lower view ever lands on a higher one. Below a transparent corner
/// only the lower view's styled surface exists; its glyphs are not in the cell frame (core wrote the top view there).
/// Where that lower view is a <c>Keep</c> view (an editor), its cell background is filled in first
/// (<see cref="SemanticSnapshot.CoverUnder"/>), so the margin shows the editor's colour rather than its window's panel.</para>
/// <para><b>Shadows.</b> A shadowed window's (or menu's) soft shadow is an <i>overlay</i> over the cells
/// painted below it (model owner index lower than the window's), so it darkens lower content — styled text included —
/// uniformly. Styled-owned text never takes its colour from the cell (whose attribute core's classic shadow rewrote):
/// UI text runs use theme colours and <c>GlyphOnly</c> glyphs get per-cell theme colours
/// (<see cref="StyledProjectionInput.GlyphColors"/>). <c>Keep</c> cells under a classic shadow are drawn
/// with their lower window's own attribute (<see cref="SemanticSnapshot.ShadowUnder"/>, applied by the pipeline), so the
/// theme's shadow is the only one.</para>
/// <para><b>No holes.</b> The base fill makes every pixel opaque; every non-frame node with a non-<c>Keep</c> styled
/// treatment additionally gets its container's surface over its painter clip.</para>
/// </remarks>
internal static class StyledSceneProjection
{
    /// <summary>Entry point (no text, no hover): kept for the device-free projection tests.</summary>
    public static void Project(SemanticSnapshot snapshot, int cellWidth, int cellHeight, float density, StyledTheme theme,
        StyledInstanceBatch batch)
    {
        var input = new StyledProjectionInput();
        var owners = new int[snapshot.Columns * snapshot.Rows];
        CellTreatmentMask.BuildModel(snapshot, new byte[owners.Length], owners);
        input.Owners = owners;
        Project(snapshot, cellWidth, cellHeight, density, theme, input, batch);
    }

    public static void Project(SemanticSnapshot snapshot, int cellWidth, int cellHeight, float density, StyledTheme theme,
        StyledProjectionInput input, StyledInstanceBatch batch)
    {
        batch.Clear();
        input.CaretRegions.Clear();
        int cols = snapshot.Columns, rows = snapshot.Rows;
        if (input.GlyphColors.Length != cols * rows) input.GlyphColors = new uint[cols * rows];
        else Array.Clear(input.GlyphColors);
        if (input.Papers.Length != cols * rows) input.Papers = new uint[cols * rows];
        else Array.Clear(input.Papers);
        ReadOnlySpan<SemanticNode> nodes = snapshot.Nodes;
        if (input.PainterClips.Length < nodes.Length) input.PainterClips = new CellRect[Math.Max(nodes.Length, 2 * input.PainterClips.Length)];
        var ctx = new Ctx(snapshot, cellWidth, cellHeight, Math.Max(1f, density), theme, input, batch);
        var grid = new CellRect(0, 0, cols, rows);

        // Opaque base: no pixel of the grid is ever left to the clear colour.
        batch.AddUnderlay(Rect(ctx.Px(grid), ctx.Px(grid), theme.Desktop));

        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            CellRect clip = node.Parent >= 0 && node.Parent < n ? node.Bounds.Intersect(input.PainterClips[node.Parent]) : node.Bounds.Intersect(grid);
            // A bordered group box clips its children to its content rectangle (TGroupBox.ChildClip: one cell in
            // from each side), so nothing a child paints reaches the group's border ring (its fill child spans the group).
            if (node.Parent >= 0 && node.Parent < n && nodes[node.Parent] is { Role: SemanticRole.GroupBox, Treatment: CellTreatment.Replace } box)
                clip = clip.Intersect(new CellRect(box.Bounds.X + 1, box.Bounds.Y + 1, box.Bounds.Width - 2, box.Bounds.Height - 2));
            input.PainterClips[n] = clip;
            if (clip.IsEmpty && node.ShadowCount == 0) continue;
            ctx.Node(n, clip);
        }
        batch.Complete();
    }

    // ── Per-projection context ──────────────────────────────────────────────

    private readonly ref struct Ctx(SemanticSnapshot s, int cw, int ch, float d, StyledTheme t, StyledProjectionInput input,
        StyledInstanceBatch batch)
    {
        private readonly SemanticSnapshot S = s;
        private readonly int Cw = cw, Ch = ch;
        private readonly float D = d;
        private readonly StyledTheme T = t;
        private readonly StyledProjectionInput In = input;
        private readonly StyledInstanceBatch B = batch;
        private bool TextOn => In.Text != null;

        public PxRect Px(CellRect r) => new(r.X * Cw, r.Y * Ch, r.Right * Cw, r.Bottom * Ch);

        // Geometry from the theme's metrics and decoration styles. The defaults are the values exactly
        // (5·d control radius, 1·d borders, 2·d ring 2.5·d away, rounded, flat, soft shadows).
        private StyledMetrics M => T.Metrics;
        private StyledDecoration Deco => T.Decoration;
        private bool Square => Deco.Corners == StyledCornerStyle.Square;
        private float Bw => M.BorderWidth * D;

        private float ControlRadius => Square ? 0f : Math.Min(M.ControlRadius * D, Ch * 0.25f);

        /// <summary>One device pixel per density step (lines, dots and triangle steps of the retro families).</summary>
        private float Dp => Math.Max(1f, MathF.Round(D));

        /// <summary>
        /// Themes using any of the pixel-built decorations (full-row titles, sunken fields, outline buttons,
        /// bordered default buttons, dotted focus) put button faces on whole device pixels; the other themes never do.
        /// A full-row title counts only for square (pixel) themes, so the rounded modern built-ins, which now use
        /// full-row titles, keep their sub-pixel button faces.
        /// </summary>
        private bool PixelSnap => (Deco.TitleBar == StyledTitleBarStyle.FullRow && Square) || Deco.Fields == StyledFieldStyle.Sunken
            || Deco.Buttons == StyledButtonStyle.Outline || Deco.DefaultButton == StyledDefaultButtonStyle.Border
            || Deco.Focus == StyledFocusStyle.Dotted;

        public void Node(int n, CellRect clip)
        {
            ref readonly SemanticNode node = ref S.Nodes[n];
            ReadOnlySpan<SemanticPart> parts = S.PartsOf(node);
            PxRect pc = Px(clip);
            // An indicator places its own surface (it may sit on a window's bottom frame line).
            // A PanelSurface view's qualifying cells become GlyphOnly per frame (CellTreatmentMask.ApplyPanelSurface),
            // so its node always gets the container's surface under it (Keep cells still paint their own background).
            bool panelSurface = node.Role == SemanticRole.Unknown && (node.State & SemanticState.PanelSurface) != 0;
            if (node.Role != SemanticRole.Indicator && (panelSurface || NeedsSurface(node, parts, TextOn)) && SurfaceOf(S, n, T) is { } surface)
                B.AddUnderlay(Rect(node.Role == SemanticRole.ScrollBar ? DockedBarSurface(node, pc) : pc, pc, surface));

            switch (node.Role)
            {
                case SemanticRole.Window:
                case SemanticRole.Dialog:
                    CoverFill(n, node);
                    // A popup (combo dropdown) casts the menu's shadow, with the menu's corner radius.
                    if ((node.State & SemanticState.Shadowed) != 0)
                    {
                        bool popup = (node.State & SemanticState.Popup) != 0;
                        WindowShadow(n, node, pc, popup ? Ch * 0.15f : Ch * 0.3f, popup ? MenuRadius : WindowRadius);
                    }
                    break;
                case SemanticRole.Frame:
                    if (IsPopup(node.Parent)) PopupFrame(node, parts, pc);
                    else Frame(node, parts, pc);
                    break;
                case SemanticRole.GroupBox: GroupBox(n, node, parts, pc); break;
                case SemanticRole.ProgressBar: ProgressBar(node, parts, pc); break;
                case SemanticRole.InfoPane: InfoPane(node, pc); break;
                case SemanticRole.Indicator: Indicator(n, node, parts, pc); break;
                case SemanticRole.Button: Button(node, parts, pc); break;
                case SemanticRole.Label: Label(node); break;
                case SemanticRole.StaticText: GlyphColor(S.VisibleOf(node), Enabled(node) ? T.Text : T.TextDisabled); break;
                case SemanticRole.InputLine:
                case SemanticRole.ComboBoxField: InputLine(node, parts, pc); break;
                case SemanticRole.CheckBoxGroup:
                case SemanticRole.RadioGroup:
                case SemanticRole.MultiCheckGroup: Cluster(node, parts); break;
                case SemanticRole.ListBox: List(node, parts, pc); break;
                case SemanticRole.HelpText: HelpText(node, parts, pc); break;
                case SemanticRole.Memo: Memo(node, parts, pc); break;
                case SemanticRole.Table: Table(node, parts, pc); break;
                case SemanticRole.HexDump: HexDump(node, parts, pc); break;
                case SemanticRole.CodeText: CodeText(node, parts, pc); break;
                case SemanticRole.ScrollBar: ScrollBar(node, parts, pc); break;
                case SemanticRole.MenuBar: MenuBar(node, parts, pc); break;
                case SemanticRole.Menu: CoverFill(n, node); Menu(n, node, parts, pc); break;
                case SemanticRole.DropDownButton:
                    if (ComboOf(node) >= 0) ComboArrow(node, parts, pc);
                    else DropDown(parts, pc);
                    break;
                case SemanticRole.StatusLine: StatusLine(node, parts, pc); break;
                // The ink of a custom view's window-surface cells (used only where the frame mask makes them
                // GlyphOnly; an explicit RGB foreground is never recoloured).
                case SemanticRole.Unknown when panelSurface: GlyphColor(S.VisibleOf(node), T.Text); break;
                case SemanticRole.Background:
                    // A deterministic dither over the desktop (painter clip: windows above paint over it).
                    if (Deco.DesktopPattern == StyledDesktopPattern.Checker)
                        B.AddUnderlay(Pattern(pc, pc, StyledPattern.Checker, Dp, T.Desktop, T.DesktopPattern));
                    Logo(node);
                    break;
                case SemanticRole.CustomPanel:
                case SemanticRole.CustomList:
                case SemanticRole.CustomDocument: CustomSurface(node); break;
            }
            CustomRegions(n, node, parts, pc);
        }

        // ── Views that an application describes ──────────────────────────────

        // The surface itself is there already (SurfaceOf). No border: the view's own characters fill all its cells.
        private void CustomSurface(in SemanticNode node)
        {
            ReadOnlySpan<CellRect> visible = S.VisibleOf(node);
            GlyphColor(visible, Enabled(node) ? TextOf(node.Role, T) : T.TextDisabled);
            if (Enabled(node) && (node.State & SemanticState.Focused) != 0)
                foreach (CellRect r in visible) In.CaretRegions.Add(r);
        }

        /// <summary>
        /// The regions of a view that describes itself (<see cref="SemanticRole.CustomRegion"/>), in their order: over its
        /// surface, or over the parts of the framework control it still is.
        /// </summary>
        private void CustomRegions(int n, in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            uint surface = 0;
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.CustomRegion || part.Treatment == CellTreatment.Keep) continue;
                if (surface == 0) surface = PaperOf(n);
                bool enabled = (part.State & SemanticState.Enabled) != 0;
                bool bar = node.Role is SemanticRole.MenuBar or SemanticRole.StatusLine;
                switch ((SurfaceRegion)part.Value)
                {
                    case SurfaceRegion.Item: CustomItem(part, pc, surface, enabled, bar); break;
                    case SurfaceRegion.Heading: Band(part, pc, T.Panel, enabled ? T.Text : T.TextDisabled); break;
                    case SurfaceRegion.Selection: Band(part, pc, T.Selection, enabled ? T.SelectionText : T.TextDisabled); break;
                    case SurfaceRegion.Separator: Ink(part, surface, enabled: true, T.Separator, decoration: true); break;
                    case SurfaceRegion.SecondaryText: Ink(part, surface, enabled, T.TextSecondary); break;
                    case SurfaceRegion.Hotkey: Ink(part, surface, enabled, bar ? T.BarHotkey : T.Hotkey, T.HotkeyOnAccent); break;
                    case SurfaceRegion.Alert: Ink(part, surface, enabled, 0); break;
                }
            }
        }

        // Current and active: the accent, as in a focused list. Current only: neutral, as in one without the focus. In a bar
        // both look like the open title of a menu bar. A mark is a colour of its own, so it shows together with either.
        private void CustomItem(in SemanticPart part, PxRect pc, uint surface, bool enabled, bool bar)
        {
            bool current = (part.State & SemanticState.Current) != 0, marked = (part.State & SemanticState.Selected) != 0;
            bool accent = current && enabled
                && (bar ? Deco.BarHighlight == StyledBarHighlightStyle.Inverse : (part.State & SemanticState.Focused) != 0);
            if (current)
            {
                (uint fill, uint ink) = accent ? (T.Accent, T.OnAccent) : bar ? (T.BarOpen, T.BarText) : (T.ListSelected, T.ListSelectedText);
                PxRect cell = Px(part.Bounds);
                B.AddUnderlay(Rounded(cell with { Y0 = cell.Y0 + D, Y1 = cell.Y1 - D }, pc, ControlRadius * 0.8f, 0f, fill, 0));
                Put(S.VisibleOf(part), enabled ? ink : T.TextDisabled, fill);
            }
            else if (marked) Band(part, pc, bar ? T.BarHover : T.ListHover, enabled ? bar ? T.BarText : T.ListText : T.TextDisabled);
            else if (!enabled) Ink(part, surface, enabled, T.TextDisabled);
            if (marked && enabled) Ink(part, surface, enabled, T.Link, T.HotkeyOnAccent);
        }

        private void Band(in SemanticPart part, PxRect pc, uint fill, uint ink)
        {
            B.AddUnderlay(Rect(Px(part.Bounds), pc, fill));
            Put(S.VisibleOf(part), ink, fill);
        }

        // Ink on whatever the cells lie on now; it moves towards their present text colour until it reads there.
        // 0: the alert colour of the theme's cell palette. onAccent: the colour for cells on the accent.
        // decoration: nothing to read, the colour stays as it is, like the lines that the theme draws itself.
        private void Ink(in SemanticPart part, uint surface, bool enabled, uint ink, uint onAccent = 0, bool decoration = false)
        {
            int cols = S.Columns;
            uint lastPaper = 0, lastText = 0, color = 0;
            foreach (CellRect r in S.VisibleOf(part))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                    {
                        int at = y * cols + x;
                        uint paper = In.Papers[at] != 0 ? In.Papers[at] : surface, text = In.GlyphColors[at];
                        if (paper != lastPaper || text != lastText)
                        {
                            (lastPaper, lastText) = (paper, text);
                            color = decoration ? ink
                                : !enabled ? T.TextDisabled
                                : ink == 0 ? StyledContentInk.For(T, paper, text, StyledContentInk.LightRed)
                                : StyledContentInk.Readable(paper == T.Accent && onAccent != 0 ? onAccent : ink, paper, text);
                        }
                        In.GlyphColors[at] = color;
                        In.Papers[at] = paper;
                    }
        }

        // The colour and background of cells whose looks a part decides.
        private void Put(ReadOnlySpan<CellRect> visible, uint ink, uint paper)
        {
            GlyphColor(visible, ink);
            foreach (CellRect r in visible)
                for (int y = r.Y; y < r.Bottom; y++) In.Papers.AsSpan(y * S.Columns + r.X, r.Width).Fill(paper);
        }

        // What the text of a node lies on where none of its parts says otherwise.
        private uint PaperOf(int n) => S.Nodes[n].Role switch
        {
            SemanticRole.ListBox or SemanticRole.Table or SemanticRole.HexDump => T.List,
            SemanticRole.InputLine or SemanticRole.ComboBoxField or SemanticRole.Memo or SemanticRole.CodeText => T.Field,
            _ => SurfaceOf(S, n, T) ?? T.Panel,
        };

        private static bool Enabled(in SemanticNode node) => (node.State & SemanticState.Enabled) != 0;

        private bool Hovered(ReadOnlySpan<CellRect> visible)
        {
            if (In.HoverX < 0) return false;
            foreach (CellRect r in visible) if (r.Contains(In.HoverX, In.HoverY)) return true;
            return false;
        }

        // ── Windows ──────────────────────────────────────────────────────────

        private float WindowRadius => Square ? 0f : M.WindowRadius is float w ? w * D : Math.Max(4f * D, Cw * 0.75f);

        private float MenuRadius => Square ? 0f : M.MenuRadius is float m ? m * D : Math.Max(4f * D, Cw * 0.5f);

        /// <summary>
        /// The rounded window panel: the frame's line runs through the middle of its edge cells. On an edge whose
        /// frame cells hold a docked scroll bar (<see cref="DockedBars"/>) the line runs along the cells' outer edge instead,
        /// so the bar sits inside the frame (seated) rather than straddling its line.
        /// </summary>
        private PxRect Panel(CellRect bounds, Docked docked = default) => G.Panel(bounds, docked.Right, docked.Bottom);

        /// <summary>The chrome geometry shared with the pointer hit map.</summary>
        private StyledChromeGeometry G => new(T, Cw, Ch, D);

        /// <summary>Which frame edges of a window hold one of its scroll bars.</summary>
        private readonly record struct Docked(bool Right, bool Bottom);

        /// <summary>
        /// The window's edge-docked scroll bars. Read from the window node's stable slot state
        /// (<see cref="SemanticState.DockedRight"/> / <see cref="SemanticState.DockedBottom"/>), which counts hidden bars
        /// too, so an inactive <c>TEditWindow</c> keeps exactly the frame of the active one.
        /// </summary>
        private Docked DockedBars(int window)
        {
            (bool right, bool bottom) = StyledChromeGeometry.Docked(S, window);
            return new Docked(right, bottom);
        }

        /// <summary>
        /// Distance from the panel's outer edge to the inside of the frame: the border, plus the band and inner line of a
        /// sizing frame (when the panel is large enough to draw them).
        /// </summary>
        private float FrameInset(PxRect panel) => G.FrameInset(panel);

        /// <summary>The thickness of the line below the title band (full-row: one device-pixel unit; panel: a hairline).</summary>
        private float TitleSeparatorWidth => Deco.TitleBar == StyledTitleBarStyle.FullRow ? Dp : Math.Max(1f, D);

        private void WindowShadow(int n, in SemanticNode node, PxRect painterClip, float drop, float radius)
        {
            PxRect panel = node.Role == SemanticRole.Menu ? MenuPanel(n)
                : (node.State & SemanticState.Popup) != 0 ? PopupPanel(n) : Panel(node.Bounds, DockedBars(n));
            float dx = Cw * 0.1f;
            // A theme's shadow offset replaces the drop (the same offset right and down).
            if (M.ShadowOffset is float offset) { dx = MathF.Round(offset * D); drop = dx; }
            var shape = new PxRect(panel.X0 + dx, panel.Y0 + drop, panel.X1 + dx, panel.Y1 + drop);
            if (Deco.Shadows == StyledShadowStyle.None) return;
            bool hard = Deco.Shadows == StyledShadowStyle.Hard;
            float soft = hard ? 0f : Ch * 0.5f;
            // Under the panel, inside the window's own cells (visible through its rounded corners).
            B.AddUnderlay(hard ? Rounded(shape, painterClip, radius, 0f, T.WindowShadow, 0) : Shadow(shape, painterClip, radius, soft, T.WindowShadow));
            // Over the cells painted below the window: the lower views, glyphs included (overlay, after the text).
            int cols = S.Columns, rows = S.Rows;
            int[] owners = In.Owners;
            if (owners.Length < cols * rows) return;
            int spreadX = (int)MathF.Ceiling((soft + dx) / Cw) + 1, spreadY = (int)MathF.Ceiling((soft + drop) / Ch) + 1;
            CellRect area = new CellRect(node.Bounds.X - spreadX, node.Bounds.Y, node.Bounds.Width + 2 * spreadX, node.Bounds.Height + spreadY)
                .Intersect(new CellRect(0, 0, cols, rows));
            for (int y = area.Y; y < area.Bottom; y++)
            {
                int x = area.X;
                while (x < area.Right)
                {
                    while (x < area.Right && owners[y * cols + x] >= n) x++;
                    int start = x;
                    while (x < area.Right && owners[y * cols + x] < n) x++;
                    if (x > start)
                    {
                        PxRect c = Px(new CellRect(start, y, x - start, 1));
                        B.AddOverlay(hard ? Rounded(shape, c, radius, 0f, T.WindowShadow, 0) : Shadow(shape, c, radius, soft, T.WindowShadow));
                    }
                }
            }
        }

        /// <summary>
        /// The ring cells of window (or menu box) <paramref name="n"/> hide lower cells. The window's inset
        /// panel leaves part of each ring cell uncovered, and painter order would show the lower window's panel there,
        /// not its content (core wrote this window into the cell frame). For each ring cell this window's subtree owns
        /// whose topmost lower painter is a <c>Keep</c> view (an editor, a custom view), the cell is first filled with the
        /// background of the lower cell (<see cref="SemanticSnapshot.CoverUnder"/>), in the cell pass's colour table. The
        /// panel then paints over it; the glyph ink of the lower cell is not drawn (it would need a second cell layer).
        /// </summary>
        private void CoverFill(int n, in SemanticNode node)
        {
            ReadOnlySpan<SemanticShadowCell> cover = S.CoverUnder;
            if (cover.IsEmpty || In.CellPalette is not { } palette) return;
            int cols = S.Columns, rows = S.Rows;
            int[] owners = In.Owners;
            if (owners.Length < cols * rows) return;
            ReadOnlySpan<SemanticNode> nodes = S.Nodes;
            int end = n + 1;
            while (end < nodes.Length && nodes[end].Depth > node.Depth) end++;
            ReadOnlySpan<uint> argb = palette.ArgbSpan;
            foreach (SemanticShadowCell c in cover)
            {
                if (!node.Bounds.Contains(c.X, c.Y) || (uint)c.X >= cols || (uint)c.Y >= rows) continue;
                int owner = owners[c.Y * cols + c.X];
                if (owner < n || owner >= end) continue;
                if (!LowerPainterKeeps(n, c.X, c.Y)) continue;
                // The lower cell's explicit RGB background, else its palette background in the cell table.
                uint bg = c.BackgroundRgb != 0 ? c.BackgroundRgb & 0xFFFFFF : argb[(c.Attr >> 4) & 0x0F] & 0xFFFFFF;
                PxRect cell = Px(new CellRect(c.X, c.Y, 1, 1));
                B.AddUnderlay(Rect(cell, cell, (bg << 8) | 0xFF));
            }
        }

        // The topmost node painted before n at (x, y) that is not one of n's owners: is that cell Keep (styled policy)?
        private bool LowerPainterKeeps(int n, int x, int y)
        {
            ReadOnlySpan<SemanticNode> nodes = S.Nodes;
            for (int m = n - 1; m >= 0; m--)
            {
                if (!In.PainterClips[m].Contains(x, y) || IsAncestor(m, n)) continue;
                ref readonly SemanticNode lower = ref nodes[m];
                byte treatment = CellTreatmentMask.StyledPolicy(lower.Role, lower.Treatment, TextOn);
                foreach (ref readonly SemanticPart p in S.PartsOf(lower))
                    if (p.Bounds.Contains(x, y)) treatment = CellTreatmentMask.StyledPolicy(p.Role, p.Treatment, TextOn);
                return treatment == CellTreatmentMask.Keep;
            }
            return false;
        }

        private bool IsAncestor(int m, int n)
        {
            ReadOnlySpan<SemanticNode> nodes = S.Nodes;
            for (int a = nodes[n].Parent; a >= 0 && a < n; a = nodes[a].Parent)
                if (a == m) return true;
            return false;
        }

        private void Frame(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            PxRect panel = Panel(node.Bounds, DockedBars(node.Parent));
            float radius = WindowRadius;
            bool active = (node.State & SemanticState.Active) != 0;
            B.AddUnderlay(Rounded(panel, pc, radius, Bw, T.Panel, T.PanelBorder));
            // Sizing frame: a one-unit band of the panel colour between the outer border and an inner line (kept
            // thin so a full-row title band still fills most of its row: 23 of 27 px at a 12x27 cell).
            float frameInset = FrameInset(panel);
            if (frameInset > Bw)
            {
                float band = Dp;
                var inner = new PxRect(panel.X0 + Bw + band, panel.Y0 + Bw + band, panel.X1 - Bw - band, panel.Y1 - Bw - band);
                B.AddUnderlay(Rounded(inner, pc, 0f, Dp, 0, T.PanelBorder));
            }

            // The reserved channels of hidden docked bars and the corner patch between two docked bars.
            ScrollBarSlots(node, pc);

            float rowTop = node.Bounds.Y * Ch, rowBottom = rowTop + Ch;
            bool fullRow = Deco.TitleBar == StyledTitleBarStyle.FullRow;
            // The vertical region the title band, caption and window buttons share (inside the one title row).
            (float bandTop, float bandBottom) = G.Band(panel, node.Bounds, frameInset);
            foreach (ref readonly SemanticPart part in parts)
            {
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                switch (part.Role)
                {
                    case SemanticRole.TitleBar:
                    {
                        PxRect clip = pc with { Y1 = Math.Min(pc.Y1, rowBottom) };
                        uint surface = active ? T.TitleActive : T.TitleInactive;
                        bool lines = active && Deco.TitleFill == StyledTitleFill.Lines;
                        var band = new PxRect(panel.X0 + frameInset, bandTop, panel.X1 - frameInset, bandBottom);
                        if (fullRow)
                        {
                            // The band fills the title row inside the frame, a separator line below it; nothing
                            // is painted outside the row (clip), so adjacent rows are never touched.
                            if (lines) B.AddUnderlay(Pattern(band, clip, StyledPattern.Lines, Dp, surface, T.TitleSeparator));
                            else if (radius > frameInset)
                                // A rounded window (modern) gets the band with the panel's rounded top corners
                                // (concentric, inside the frame); the shape continues below the row, where the clip ends it.
                                B.AddUnderlay(Rounded(band with { Y1 = rowBottom + radius }, clip, radius - frameInset, 0f, surface, 0));
                            else B.AddUnderlay(Rect(band, clip, surface));
                            B.AddUnderlay(Rect(new PxRect(band.X0, rowBottom - Dp, band.X1, rowBottom), pc, T.TitleSeparator));
                        }
                        else
                        {
                            // Title strip: the panel colour (or a tint for inactive windows), rounded at the top, a hairline below.
                            var bar = new PxRect(panel.X0, panel.Y0, panel.X1, rowBottom + radius);
                            B.AddUnderlay(Rounded(bar, clip, radius, Bw, surface, T.PanelBorder));
                            if (lines) B.AddUnderlay(Pattern(band with { Y0 = band.Y0 + Bw, Y1 = rowBottom - Math.Max(1f, D) }, clip,
                                StyledPattern.Lines, Dp, surface, T.TitleSeparator));
                            B.AddUnderlay(Rect(new PxRect(panel.X0 + D, rowBottom - Math.Max(1f, D), panel.X1 - D, rowBottom), pc, T.TitleSeparator));
                        }
                        string? title = node.Content?.Text;
                        if (!string.IsNullOrEmpty(title))
                        {
                            // Centred between the window icons (three cells kept free at each end). The inactive
                            // title is readable (≥ 4.5:1 on its strip); it differs from the active one by weight and a
                            // contrast step, not by being faint.
                            float x0 = panel.X0 + 3 * Cw, x1 = panel.X1 - 3 * Cw;
                            // A left title starts after the close button's cells (TFrame draws it in columns
                            // 2..4), half a cell past them; a centred title keeps the box.
                            bool left = Deco.TitleAlignment == StyledTitleAlignment.Left;
                            if (left) { x0 = panel.X0 + 5 * Cw; x1 = panel.X1 - 5 * Cw; }
                            uint color = active ? T.TitleText : T.TitleTextInactive;
                            if (T.Typography.HasTitleStyle)
                            {
                                // The caption box never reaches into a window button's cells (the default fixed
                                // three-cell margin lets a long, ellipsized caption run under them). Symmetric for a
                                // centred caption, so it stays centred on the window. (Title-style themes only: the
                                // Themes keep their pixels.)
                                (float needL, float needR) = GadgetNeeds(parts, panel, frameInset, bandTop, bandBottom, x0, x1);
                                if (left) { x0 += Math.Max(0f, needL); x1 -= Math.Max(0f, needR); }
                                else { float need = Math.Max(0f, Math.Max(needL, needR)); x0 += need; x1 -= need; }
                                // The theme's title face, the same weight active and inactive (no width jump),
                                // placed by the theme's centring inside the band (never outside the title row).
                                // ActiveSemibold keeps the weights from the UI faces (modern built-ins).
                                StyledFontWeight weight = T.Typography.HasTitleFace ? StyledFontWeight.Title
                                    : active ? StyledFontWeight.Semibold : StyledFontWeight.Regular;
                                (float tx0, float tx1) = Text(visible, title, weight, x0, x1 - x0, bandTop,
                                    bandBottom - bandTop, left ? Align.Left : Align.Center, color, -1, 0, 0,
                                    title: new TitlePlacement(rowTop, rowBottom, T.Typography.TitleCentering, T.Typography.TitleOffset * D));
                                if (lines && tx1 > tx0)
                                {
                                    // The caption sits on a plate of the title surface over the lines (half a cell margin).
                                    var plate = new PxRect(MathF.Round(Math.Max(band.X0, tx0 - Cw * 0.5f)), band.Y0,
                                        MathF.Round(Math.Min(band.X1, tx1 + Cw * 0.5f)), band.Y1);
                                    B.AddUnderlay(Rect(plate, clip, surface));
                                }
                            }
                            else
                            {
                                // A minimize gadget or `left` gadgets also keep the caption clear (symmetric, so a
                                // centred caption stays centred); without them the box is unchanged.
                                if (HasMinimizeOrLeft(parts))
                                {
                                    (float needL, float needR) = GadgetNeeds(parts, panel, frameInset, bandTop, bandBottom, x0, x1);
                                    float need = Math.Max(0f, Math.Max(needL, needR));
                                    if (left) { x0 += Math.Max(0f, needL); x1 -= Math.Max(0f, needR); }
                                    else { x0 += need; x1 -= need; }
                                }
                                (float tx0, float tx1) = Text(visible, title, active ? StyledFontWeight.Semibold : StyledFontWeight.Regular,
                                    x0, x1 - x0, panel.Y0, rowBottom - panel.Y0, left ? Align.Left : Align.Center, color, -1, 0, 0);
                                if (lines && tx1 > tx0)
                                    B.AddUnderlay(Rect(new PxRect(MathF.Round(Math.Max(band.X0, tx0 - Cw * 0.5f)), band.Y0,
                                        MathF.Round(Math.Min(band.X1, tx1 + Cw * 0.5f)), band.Y1), clip, surface));
                            }
                        }
                        if (!active) InertLights(node, part, panel, frameInset, bandTop, bandBottom);
                        break;
                    }
                    case SemanticRole.CloseButton:
                    case SemanticRole.ZoomButton:
                    case SemanticRole.MinimizeButton:
                        WindowButton(parts, part, G.RoutesGadgets ? S.VisibleOf(node) : visible,
                            visible, panel, frameInset, bandTop, bandBottom, GadgetGroupHovered(parts));
                        break;
                }
            }
        }

        // The room the drawn gadgets take from the caption box [x0, x1] on each side: a gadget's part cells,
        // except a routed minimize box and every `left` gadget, whose drawn (clickable) box decides.
        private (float L, float R) GadgetNeeds(ReadOnlySpan<SemanticPart> parts, PxRect panel, float frameInset, float bandTop,
            float bandBottom, float x0, float x1)
        {
            float needL = 0f, needR = 0f, mid = (panel.X0 + panel.X1) * 0.5f;
            bool leftPlaced = Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Left;
            foreach (ref readonly SemanticPart b in parts)
            {
                if (!StyledChromeGeometry.IsGadget(b.Role)) continue;
                float bx0 = b.Bounds.X * Cw, bx1 = b.Bounds.Right * Cw;
                if (leftPlaced || (b.Role == SemanticRole.MinimizeButton && G.RoutesGadgets))
                {
                    if (!G.GadgetBox(parts, b, panel, frameInset, bandTop, bandBottom, out _, out _, out _, out PxRect hit)) continue;
                    bx0 = hit.X0;
                    bx1 = hit.X1;
                }
                if (bx1 <= mid) needL = Math.Max(needL, bx1 + Cw * 0.5f - x0);
                else needR = Math.Max(needR, x1 - (bx0 - Cw * 0.5f));
            }
            // The inert lights of an inactive traffic-light frame keep the caption where the active one has it.
            if (InertLightsShown)
                foreach (ref readonly SemanticPart t in parts)
                {
                    if (t.Role != SemanticRole.TitleBar) continue;
                    foreach (SemanticRole role in InertRoles)
                    {
                        if ((t.State & InertBit(role)) == 0) continue;
                        if (!G.GadgetBox(parts, new SemanticPart { Role = role, Bounds = t.Bounds }, panel, frameInset, bandTop,
                            bandBottom, out _, out _, out _, out PxRect hit)) continue;
                        needL = Math.Max(needL, hit.X1 + Cw * 0.5f - x0);
                    }
                }
            return (needL, needR);
        }

        // ── Inactive traffic lights (render-only) ───────────────────

        private static readonly SemanticRole[] InertRoles = [SemanticRole.CloseButton, SemanticRole.MinimizeButton, SemanticRole.ZoomButton];

        private static SemanticState InertBit(SemanticRole role) => role switch
        {
            SemanticRole.CloseButton => SemanticState.InertClose,
            SemanticRole.MinimizeButton => SemanticState.InertMinimize,
            _ => SemanticState.InertZoom,
        };

        private const SemanticState AnyInert = SemanticState.InertClose | SemanticState.InertMinimize | SemanticState.InertZoom;

        // Only traffic lights at the left (the macOS families) show an inactive window's controls; every other family
        // keeps the classic rule (no gadgets on an inactive frame).
        private bool InertLightsShown =>
            Deco.WindowButtons == StyledWindowButtonStyle.Traffic && Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Left;

        /// <summary>
        /// The neutral lights of an inactive traffic-light frame, one per gadget the window has (its title bar's
        /// <see cref="SemanticState.InertClose"/> / <see cref="SemanticState.InertMinimize"/> / <see cref="SemanticState.InertZoom"/>),
        /// in the slots the active lights use (<see cref="StyledChromeGeometry.GadgetBox(ReadOnlySpan{SemanticPart}, in SemanticPart, PxRect, float, float, float, out PxRect, out PxRect, out float, out PxRect)"/>),
        /// clipped to the frame's visible title cells. Drawing only: the snapshot has no part for them, so the hit map,
        /// hover, cursor and click routing never see them; no marks, no hover state.
        /// </summary>
        private void InertLights(in SemanticNode frame, in SemanticPart title, PxRect panel, float frameInset, float bandTop, float bandBottom)
        {
            if (!InertLightsShown || (title.State & AnyInert) == 0) return;
            foreach (SemanticRole role in InertRoles)
            {
                if ((title.State & InertBit(role)) == 0) continue;
                // A transient geometry argument (the slot depends only on the role with `left` placement); never stored.
                var slot = new SemanticPart { Role = role, Bounds = title.Bounds };
                if (!G.GadgetBox(default, slot, panel, frameInset, bandTop, bandBottom, out PxRect box, out _, out float side, out PxRect hit))
                    continue;
                CellRect reach = G.Reach(title.Bounds, hit);
                foreach (CellRect r in S.VisibleOf(frame))
                {
                    CellRect v = r.Intersect(reach);
                    if (v.IsEmpty) continue;
                    B.AddOverlay(Rounded(box, Px(v), side * 0.5f, Math.Max(1f, 0.75f * D), T.TrafficInactive, T.TrafficBorder));
                }
            }
        }

        private bool HasMinimizeOrLeft(ReadOnlySpan<SemanticPart> parts)
        {
            bool leftPlaced = Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Left;
            foreach (ref readonly SemanticPart b in parts)
                if (b.Role == SemanticRole.MinimizeButton || (leftPlaced && StyledChromeGeometry.IsGadget(b.Role))
                    || (InertLightsShown && b.Role == SemanticRole.TitleBar && (b.State & AnyInert) != 0)) return true;
            return false;
        }

        // Traffic lights show their marks while the pointer is over any gadget of the frame (macOS group hover).
        private bool GadgetGroupHovered(ReadOnlySpan<SemanticPart> parts)
        {
            if (Deco.WindowButtons != StyledWindowButtonStyle.Traffic) return false;
            foreach (ref readonly SemanticPart b in parts)
                if (StyledChromeGeometry.IsGadget(b.Role) && Hovered(S.VisibleOf(b))) return true;
            return false;
        }

        /// <summary>
        /// A window close, minimize or zoom button inside the title band (default geometry for round/square, bevel
        /// boxes and icons, minimize and traffic lights). Drawn in the part's own visible cells (or, routed, the reach).
        /// </summary>
        private void WindowButton(ReadOnlySpan<SemanticPart> frameParts, in SemanticPart part, ReadOnlySpan<CellRect> drawIn,
            ReadOnlySpan<CellRect> visible, PxRect panel, float frameInset, float bandTop, float bandBottom, bool groupHover)
        {
            StyledWindowButtonStyle style = Deco.WindowButtons;
            bool close = part.Role == SemanticRole.CloseButton, minimize = part.Role == SemanticRole.MinimizeButton;
            // A box of 0.7 cell; a full-row band: the box fills the band's height (square, centred in the part).
            // Bare (round) icons keep the size in a full-row band too (modern), centred in the band;
            // `edge` puts the box flush with the frame side of the part's own cells. `frame` anchors it to the
            // frame's inner line (it may leave the part's cells; the styled pointer router makes the whole drawn box act).
            // Minimize beside zoom, `left` traffic-light slots. One geometry function for the drawing and the
            // hit map (StyledChromeGeometry.GadgetBox).
            if (!G.GadgetBox(frameParts, part, panel, frameInset, bandTop, bandBottom, out PxRect box, out PxRect cell,
                out float side, out PxRect hit))
                return;
            bool hover = Hovered(visible);
            CellRect reach = G.Reach(part.Bounds, hit);
            foreach (CellRect drawRect in drawIn)
            {
                // `frame` / `left`: drawn in the frame's own visible title-row cells the gadget may reach (the box's
                // clickable region is exactly these pixels); otherwise in the part's visible cells, as before.
                CellRect v = drawRect;
                if (G.RoutesGadgets)
                {
                    v = drawRect.Intersect(reach);
                    if (v.IsEmpty) continue;
                }
                PxRect clip = Px(v);
                if (style == StyledWindowButtonStyle.Traffic)
                {
                    TrafficLight(part.Role, box, clip, side, groupHover);
                    continue;
                }
                if (style == StyledWindowButtonStyle.Bevel)
                {
                    // A raised 3D box (overlay: the buttons are drawn above the title band and its caption).
                    B.AddOverlay(Rounded(box, clip, 0f, Bw, hover ? T.ButtonHover : T.Button, T.ButtonBorder));
                    BevelEdges(box, clip, raised: true, overlay: true);
                }
                else if (close)
                {
                    if (style == StyledWindowButtonStyle.Square) B.AddOverlay(Rounded(box, clip, 0f, Bw, hover ? T.CloseButtonHover : T.Button, T.ButtonBorder));
                    else if (hover) B.AddOverlay(Rounded(box, clip, side * 0.5f, 0f, T.CloseButtonHover, 0));
                }
                else
                {
                    if (style == StyledWindowButtonStyle.Square) B.AddOverlay(Rounded(box, clip, 0f, Bw, hover ? T.ButtonHover : T.Button, T.ButtonBorder));
                    else if (hover) B.AddOverlay(Rounded(box, clip, side * 0.5f, 0f, T.BarHover, 0));
                }
                uint icon = style != StyledWindowButtonStyle.Bevel && close && hover ? T.IconOnHover : T.Icon;
                if (close)
                {
                    if (Deco.CloseIcon == StyledCloseIcon.Bar)
                    {
                        // A control-menu box: a short horizontal bar with a one-pixel shade below.
                        float w = MathF.Round(side * 0.5f), h = Math.Max(Dp, MathF.Round(side * 0.12f));
                        PxRect bar = Snap(Centered(box, w, h));
                        B.AddOverlay(Rect(bar with { Y0 = bar.Y1, Y1 = bar.Y1 + Dp }, clip, T.BevelDark));
                        B.AddOverlay(Rect(bar, clip, style == StyledWindowButtonStyle.Bevel ? T.BevelLight : T.Panel));
                        B.AddOverlay(Rounded(bar, clip, 0f, Dp, 0, icon));
                    }
                    else B.AddOverlay(Cross(Centered(cell, side * 0.42f, side * 0.42f), clip, 1.5f * D, icon));
                }
                else if (minimize)
                {
                    // The family's minimize mark, derived from its zoom mark so external themes need no new key.
                    switch (Deco.ZoomIcon)
                    {
                        case StyledZoomIcon.Triangle:
                            Triangle(Centered(box, side * 0.56f, side * 0.56f), clip, StyledChevron.Down, icon);
                            break;
                        case StyledZoomIcon.Nested:
                        {
                            // An "iconifier": an outlined box with a filled bar along its bottom edge.
                            PxRect outer = Snap(Centered(box, side * 0.56f, side * 0.56f));
                            float bar = Math.Max(Dp, MathF.Round(outer.Height * 0.3f));
                            B.AddOverlay(Rounded(outer, clip, 0f, Dp, 0, icon));
                            B.AddOverlay(Rect(new PxRect(outer.X0, outer.Y1 - bar, outer.X1, outer.Y1), clip, icon));
                            break;
                        }
                        default:
                        {
                            // A dash at the height of the zoom square's lower edge.
                            float i = side * 0.4f, t = Math.Max(1f, MathF.Round(1.3f * D));
                            PxRect sq = Centered(cell, i, i);
                            float y1 = MathF.Round(sq.Y1);
                            B.AddOverlay(Rect(new PxRect(MathF.Round(sq.X0), y1 - t, MathF.Round(sq.X1), y1), clip, icon));
                            break;
                        }
                    }
                }
                else
                {
                    switch (Deco.ZoomIcon)
                    {
                        case StyledZoomIcon.Triangle:
                            Triangle(Centered(box, side * 0.56f, side * 0.56f), clip, StyledChevron.Up, icon);
                            break;
                        case StyledZoomIcon.Nested:
                        {
                            // A "fuller": an outlined box with a smaller filled box in its top-left corner.
                            PxRect outer = Snap(Centered(box, side * 0.56f, side * 0.56f));
                            float inner = MathF.Round(outer.Width * 0.5f);
                            B.AddOverlay(Rounded(outer, clip, 0f, Dp, 0, icon));
                            B.AddOverlay(Rect(new PxRect(outer.X0, outer.Y0, outer.X0 + inner, outer.Y0 + inner), clip, icon));
                            break;
                        }
                        default:
                        {
                            float i = side * 0.4f;
                            B.AddOverlay(Rounded(Centered(cell, i, i), clip, Square ? 0f : 1.5f * D, 1.3f * D, 0, icon));
                            break;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// One traffic light: a filled circle with a hairline ring and, while the pointer is over the frame's
        /// lights, its mark (× close, − minimize, + zoom).
        /// </summary>
        private void TrafficLight(SemanticRole role, PxRect box, PxRect clip, float side, bool marks)
        {
            uint fill = role == SemanticRole.CloseButton ? T.TrafficClose : role == SemanticRole.MinimizeButton ? T.TrafficMinimize : T.TrafficZoom;
            B.AddOverlay(Rounded(box, clip, side * 0.5f, Math.Max(1f, 0.75f * D), fill, T.TrafficBorder));
            if (!marks) return;
            float stroke = Math.Max(1f, MathF.Round(1.2f * D));
            float m = MathF.Round(side * 0.5f);
            switch (role)
            {
                case SemanticRole.CloseButton:
                    B.AddOverlay(Cross(Centered(box, side * 0.42f, side * 0.42f), clip, stroke, T.TrafficIcon));
                    break;
                case SemanticRole.MinimizeButton:
                    B.AddOverlay(Rect(Centered(box, m, stroke), clip, T.TrafficIcon));
                    break;
                default:
                    B.AddOverlay(Rect(Centered(box, m, stroke), clip, T.TrafficIcon));
                    B.AddOverlay(Rect(Centered(box, stroke, m), clip, T.TrafficIcon));
                    break;
            }
        }

        // ── Buttons ──────────────────────────────────────────────────────────

        private void Button(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            bool enabled = Enabled(node);
            bool focused = (node.State & SemanticState.Focused) != 0;
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.ButtonFace) continue;
                bool pressed = (node.State & SemanticState.Pressed) != 0 || (part.State & SemanticState.Pressed) != 0;
                bool isDefault = (node.State & SemanticState.Default) != 0 || (part.State & SemanticState.Default) != 0;
                StyledVisualState vs = StyledStates.Resolve(enabled, focused, selected: false, selectionFocused: false,
                    hovered: Hovered(S.VisibleOf(part)), pressed);
                // The face spans the button's cells less half a cell at each side and its classic shadow row mostly.
                PxRect cells = Px(node.Bounds);
                var face = new PxRect(cells.X0 + Cw * 0.4f, cells.Y0 + Ch * 0.12f, cells.X1 - Cw * 0.4f, cells.Y1 - Ch * 0.72f);
                if (face.Height < Ch * 0.6f) face = face with { Y1 = face.Y0 + Ch * 0.76f };
                // Pressed sits one device pixel lower (inset, no lift shadow), so it never reads as hover.
                if (vs.Fill == StyledFill.Pressed) face = face with { Y0 = face.Y0 + D, Y1 = face.Y1 + D };
                float r = ControlRadius;
                uint fill, stroke, text, hotkey;
                bool bevel = Deco.Buttons == StyledButtonStyle.Bevel;
                bool outline = Deco.Buttons == StyledButtonStyle.Outline;
                bool accentDefault = isDefault && Deco.DefaultButton == StyledDefaultButtonStyle.Accent;
                if (PixelSnap) face = Snap(face);
                if (vs.Fill == StyledFill.Disabled) { fill = T.Button; stroke = T.ButtonBorder; text = hotkey = T.TextDisabled; }
                else if (accentDefault)
                {
                    fill = vs.Fill switch { StyledFill.Pressed => T.AccentPressed, StyledFill.Hover => T.AccentHover, _ => T.Accent };
                    stroke = fill; text = T.OnAccent; hotkey = T.HotkeyOnAccent;
                }
                else if (outline && vs.Fill == StyledFill.Pressed)
                {
                    // Outline buttons: pressed is drawn inverted.
                    fill = T.AccentPressed; stroke = T.ButtonBorder; text = T.OnAccent; hotkey = T.HotkeyOnAccent;
                }
                else
                {
                    fill = vs.Fill switch { StyledFill.Pressed => T.ButtonPressed, StyledFill.Hover => T.ButtonHover, _ => T.Button };
                    stroke = vs.Fill is StyledFill.Pressed or StyledFill.Hover ? T.ButtonBorderHover : T.ButtonBorder;
                    text = T.ButtonText; hotkey = T.Hotkey;
                }
                if (!bevel && !outline && vs.Fill is StyledFill.Rest or StyledFill.Hover)
                    B.AddUnderlay(Shadow(face with { Y0 = face.Y0 + D, Y1 = face.Y1 + D }, pc, r,
                        (vs.Fill == StyledFill.Hover ? 2.5f : 1.5f) * D, T.ButtonShadow));
                if (bevel) stroke = vs.Fill == StyledFill.Disabled ? T.ButtonBorder : T.ButtonBorderHover;
                B.AddUnderlay(Rounded(face, pc, r, Bw, fill, stroke));
                if (bevel && vs.Fill != StyledFill.Disabled) Bevel(face, pc, raised: vs.Fill != StyledFill.Pressed);
                if (isDefault && !accentDefault && vs.Fill != StyledFill.Disabled)
                {
                    // The default button carries an extra outline just outside its face.
                    float w = outline ? 2f * Dp : Dp;
                    B.AddUnderlay(Rounded(new PxRect(face.X0 - w, face.Y0 - w, face.X1 + w, face.Y1 + w), pc, r > 0 ? r + w : 0f, w, 0, T.PanelBorder));
                }
                if (vs.FocusRing && Deco.Focus == StyledFocusStyle.Dotted)
                {
                    // A dotted rectangle inside the face, around the caption.
                    float inset = Bw + (bevel ? Math.Max(1f, MathF.Round(2f * D)) : 0f) + Dp;
                    Dotted(new PxRect(face.X0 + inset, face.Y0 + inset, face.X1 - inset, face.Y1 - inset), pc, T.FocusRing);
                }
                else if (vs.FocusRing)
                    B.AddOverlay(FocusRing(face, pc, r));
                if (part.Text is { Length: > 0 } caption)
                    Text(S.VisibleOf(node), caption, StyledFontWeight.Regular, face.X0 + Cw * 0.3f, face.Width - Cw * 0.6f,
                        face.Y0, face.Height, part.Value != 0 ? Align.Left : Align.Center, text, part.HotkeyOffset, part.HotkeyLength, hotkey);
            }
        }

        private StyledShapeInstance FocusRing(PxRect around, PxRect clip, float radius)
        {
            float g = M.FocusRingGap * D;
            return Rounded(new PxRect(around.X0 - g, around.Y0 - g, around.X1 + g, around.Y1 + g), clip, Square ? 0f : radius + g,
                M.FocusRingWidth * D, 0, T.FocusRing);
        }

        /// <summary>
        /// <see cref="StyledButtonStyle.Bevel"/>: lit top/left and shaded bottom/right edges inside the face border
        /// (swapped when pressed), the classic raised 3D button. Underlay rectangles only: no shader change.
        /// </summary>
        private void Bevel(PxRect face, PxRect pc, bool raised)
        {
            float t = Math.Max(1f, MathF.Round(2f * D));
            var inner = new PxRect(face.X0 + Bw, face.Y0 + Bw, face.X1 - Bw, face.Y1 - Bw);
            if (inner.Width <= 2 * t || inner.Height <= 2 * t) return;
            uint lit = raised ? T.BevelLight : T.BevelDark, shade = raised ? T.BevelDark : T.BevelLight;
            B.AddUnderlay(Rect(inner with { Y1 = inner.Y0 + t }, pc, lit));
            B.AddUnderlay(Rect(inner with { X1 = inner.X0 + t }, pc, lit));
            B.AddUnderlay(Rect(inner with { Y0 = inner.Y1 - t }, pc, shade));
            B.AddUnderlay(Rect(inner with { X0 = inner.X1 - t }, pc, shade));
        }

        // ── Drop-down button ─────────────────────────────────────────────────

        /// <summary>
        /// A history drop-down (<see cref="SemanticRole.DropDownButton"/>): a button face in the theme's button
        /// vocabulary (fill, border, bevel, pixel snap), as tall as the input field box beside it, with a down arrow in
        /// the theme's arrow style. Hover shares the button hover; disabled uses the disabled text colour and no bevel.
        /// </summary>
        private void DropDown(ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.DropDownButton) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (visible.IsEmpty) continue;
                bool enabled = (part.State & SemanticState.Enabled) != 0;
                StyledVisualState vs = StyledStates.Resolve(enabled, focused: false, selected: false, selectionFocused: false,
                    hovered: Hovered(visible), pressed: false);
                PxRect cells = Px(part.Bounds);
                var face = new PxRect(cells.X0 + Cw * 0.2f, cells.Y0 + 1.5f * D, cells.X1 - Cw * 0.2f, cells.Y1 - 1.5f * D);
                if (PixelSnap) face = Snap(face);
                bool bevel = Deco.Buttons == StyledButtonStyle.Bevel;
                bool hover = vs.Fill == StyledFill.Hover;
                uint fill = hover ? T.ButtonHover : T.Button;
                uint stroke = bevel ? (enabled ? T.ButtonBorderHover : T.ButtonBorder) : hover ? T.ButtonBorderHover : T.ButtonBorder;
                B.AddUnderlay(Rounded(face, pc, ControlRadius, Bw, fill, stroke));
                if (bevel && enabled) Bevel(face, pc, raised: true);
                float side = MathF.Round(Math.Min(face.Width, face.Height) * 0.55f);
                uint arrow = enabled ? T.ButtonText : T.TextDisabled;
                foreach (CellRect v in visible)
                    Arrow(Centered(face, side, side), Px(v), StyledChevron.Down, 1.4f * D, arrow);
            }
        }

        // ── Labels ───────────────────────────────────────────────────────────

        private void Label(in SemanticNode node)
        {
            SemanticContent? c = node.Content;
            if (c?.Text is not { Length: > 0 } text) return;
            PxRect cells = Px(node.Bounds);
            // TLabel writes its text from column 1.
            float x0 = cells.X0 + Cw;
            uint color = Enabled(node) ? T.Text : T.TextDisabled;
            Text(S.VisibleOf(node), text, StyledFontWeight.Regular, x0, cells.X1 - x0, cells.Y0, Ch, Align.Left, color,
                c.HotkeyOffset, c.HotkeyLength, Enabled(node) ? T.Hotkey : T.TextDisabled);
        }

        // ── Input line ───────────────────────────────────────────────────────

        /// <summary>
        /// An input line, or the field of a combo box: the read-only <see cref="SemanticRole.ComboBoxField"/> or
        /// the editable combo's input line. Inside a combo box the field box is the <b>combo's</b> box
        /// (<see cref="ComboBoxRect"/>, over the field and the arrow), clipped to the field's cells; its focus, hover and
        /// enabled state are the combo box's. The arrow node draws the rest of the same box (<see cref="ComboArrow"/>).
        /// </summary>
        private void InputLine(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            int combo = ComboOf(node);
            ref readonly SemanticNode owner = ref combo >= 0 ? ref S.Nodes[combo] : ref node;
            bool enabled = Enabled(node);
            bool focused = (node.State & SemanticState.Focused) != 0;
            ReadOnlySpan<CellRect> visible = S.VisibleOf(node);
            // Focus = accent border (the field's keyboard indicator), hover = darker neutral border only.
            StyledVisualState vs = StyledStates.Resolve(enabled, combo >= 0 ? (owner.State & SemanticState.Focused) != 0 : focused,
                false, false, Hovered(S.VisibleOf(owner)), false);
            PxRect box = combo >= 0 ? ComboBoxRect(owner) : FieldRect(node.Bounds);
            FieldBox(box, pc, enabled, vs);
            GlyphColor(visible, enabled ? T.FieldText : T.TextDisabled);
            SemanticContent? c = node.Content;
            if (c != null && c.SelectionEnd > c.SelectionStart)
            {
                var sel = new CellRect(node.Bounds.X + c.SelectionStart, node.Bounds.Y, c.SelectionEnd - c.SelectionStart, node.Bounds.Height);
                PxRect sp = Px(sel);
                B.AddUnderlay(Rect(new PxRect(sp.X0, box.Y0 + 2f * D, sp.X1, box.Y1 - 2f * D), pc, T.Selection));
                foreach (CellRect v in visible) GlyphColorRect(v.Intersect(sel), T.SelectionText);
            }
            foreach (ref readonly SemanticPart part in parts)
            {
                switch (part.Role)
                {
                    case SemanticRole.InputField:
                        if (focused && c is { CaretColumn: >= 0 })
                        {
                            foreach (CellRect v in S.VisibleOf(part)) In.CaretRegions.Add(v);
                            // Behind the end of a scrolled text the caret is in the cell after the text columns.
                            if (c.CaretColumn == node.Bounds.Width - 1)
                                foreach (CellRect v in visible)
                                    if (v.Right == node.Bounds.Right) In.CaretRegions.Add(v);
                        }
                        break;
                    case SemanticRole.ScrollBack:
                    case SemanticRole.ScrollForward:
                    {
                        PxRect cell = Px(part.Bounds);
                        float side = Math.Min(Cw, Ch) * 0.7f;
                        var dir = part.Role == SemanticRole.ScrollBack ? StyledChevron.Left : StyledChevron.Right;
                        foreach (CellRect v in S.VisibleOf(part))
                            Arrow(Centered(cell, side, side), Px(v), dir, 1.4f * D, T.Arrow);
                        break;
                    }
                }
            }
        }

        // ── Combo box composite and popups ──────────────────────────

        /// <summary>The index of the <see cref="SemanticRole.ComboBox"/> node that owns <paramref name="node"/>, or -1.</summary>
        private int ComboOf(in SemanticNode node)
        {
            int p = node.Parent;
            return (uint)p < (uint)S.Nodes.Length && S.Nodes[p].Role == SemanticRole.ComboBox ? p : -1;
        }

        /// <summary>Whether node <paramref name="window"/> is a popup window (<see cref="SemanticState.Popup"/>).</summary>
        private bool IsPopup(int window) =>
            (uint)window < (uint)S.Nodes.Length && (S.Nodes[window].State & SemanticState.Popup) != 0;

        /// <summary>The box of an input field in its cells (default geometry; sunken fields on whole device pixels).</summary>
        private PxRect FieldRect(CellRect bounds)
        {
            PxRect cells = Px(bounds);
            var box = new PxRect(cells.X0 + Cw * 0.2f, cells.Y0 + 1.5f * D, cells.X1 - Cw * 0.2f, cells.Y1 - 1.5f * D);
            return Deco.Fields == StyledFieldStyle.Sunken ? Snap(box) : box;
        }

        /// <summary>
        /// The one field box of a combo box, over all its cells (field and arrow). The field node and the arrow
        /// node each draw it clipped to their own cells, so the composite reads as one control without a seam.
        /// </summary>
        private PxRect ComboBoxRect(in SemanticNode combo) => FieldRect(combo.Bounds);

        /// <summary>An input field's box in the theme's field style (states: focus accent border, hover border).</summary>
        private void FieldBox(PxRect box, PxRect pc, bool enabled, StyledVisualState vs)
        {
            uint border = vs.FocusRing ? T.Accent : vs.Fill == StyledFill.Hover ? T.FieldBorderHover : T.FieldBorder;
            if (Deco.Fields == StyledFieldStyle.Sunken)
            {
                B.AddUnderlay(Rect(box, pc, enabled ? T.Field : T.Panel));
                Sunken(box, pc, vs.FocusRing);
            }
            else B.AddUnderlay(Rounded(box, pc, ControlRadius, FieldEdge(vs.FocusRing), enabled ? T.Field : T.Panel, border));
        }

        /// <summary>The width of a field box's edge: sunken 3D edge, focused accent border, or the border width.</summary>
        private float FieldEdge(bool focusRing) =>
            Deco.Fields == StyledFieldStyle.Sunken ? 2f * Dp : focusRing ? Math.Max(1.6f * D, Bw) : Bw;

        /// <summary>
        /// A combo box's arrow (<c>TComboBoxButton</c>): its part of the combo's field box, then a segment at the
        /// box's right end inside its edge, divided from the text by a line: bevel themes a raised button (sunken while the
        /// dropdown is open), outline themes inverted while open, flat themes the button hover / pressed fill on hover /
        /// open; the theme's down arrow in the button text colour (disabled: the disabled text colour).
        /// </summary>
        private void ComboArrow(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            ref readonly SemanticNode combo = ref S.Nodes[ComboOf(node)];
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.DropDownButton) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (visible.IsEmpty) continue;
                bool enabled = (part.State & SemanticState.Enabled) != 0;
                bool open = (part.State & SemanticState.Pressed) != 0;
                StyledVisualState field = StyledStates.Resolve(enabled, (combo.State & SemanticState.Focused) != 0, false, false,
                    Hovered(S.VisibleOf(combo)), false);
                PxRect box = ComboBoxRect(combo);
                FieldBox(box, pc, enabled, field);
                float edge = FieldEdge(field.FocusRing);
                PxRect cells = Px(part.Bounds);
                var seg = new PxRect(MathF.Round(cells.X0), box.Y0 + edge, box.X1 - edge, box.Y1 - edge);
                if (seg.Width < 2f || seg.Height < 2f) continue;
                bool hover = enabled && Hovered(visible);
                bool bevel = Deco.Buttons == StyledButtonStyle.Bevel, outline = Deco.Buttons == StyledButtonStyle.Outline;
                uint arrow = enabled ? T.ButtonText : T.TextDisabled;
                float line = Math.Max(1f, MathF.Round(D));
                if (bevel)
                {
                    B.AddUnderlay(Rect(seg, pc, hover ? T.ButtonHover : T.Button));
                    if (enabled) Bevel(seg with { X0 = seg.X0 + line - Bw }, pc, raised: !open);
                    B.AddUnderlay(Rect(seg with { X1 = seg.X0 + line }, pc, T.ButtonBorder));
                }
                else
                {
                    if (outline && open && enabled) { B.AddUnderlay(Rect(seg, pc, T.AccentPressed)); arrow = T.OnAccent; }
                    else if (enabled && (open || hover))
                    {
                        float r = Math.Max(0f, ControlRadius - edge);
                        B.AddUnderlay(Rounded(seg with { X0 = seg.X0 + line }, pc, r, 0f, open ? T.ButtonPressed : T.ButtonHover, 0));
                    }
                    uint divider = outline ? T.ButtonBorder : T.FieldBorder;
                    float inset = outline ? 0f : MathF.Round(seg.Height * 0.2f);
                    B.AddUnderlay(Rect(new PxRect(seg.X0, seg.Y0 + inset, seg.X0 + line, seg.Y1 - inset), pc, divider));
                }
                float side = MathF.Round(Math.Min(seg.Width, seg.Height) * 0.55f);
                var face = seg with { X0 = seg.X0 + line };
                foreach (CellRect v in visible)
                    Arrow(Centered(face, side, side), Px(v), StyledChevron.Down, 1.4f * D, arrow);
            }
        }

        /// <summary>
        /// The frame of a popup window (<see cref="SemanticState.Popup"/>, a combo dropdown): a menu-like panel —
        /// the list surface, a list border, the menu radius — with no title band and no gadgets (it has none to act).
        /// Docked scroll-bar slots are seated as in any window.
        /// </summary>
        private void PopupFrame(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            B.AddUnderlay(Rounded(PopupPanel(node.Parent), pc, MenuRadius, Bw, T.List, T.ListBorder));
            ScrollBarSlots(node, pc);
            // A popup whose frame has a working gadget (the history list's close box, the only mouse way to
            // cancel it) still shows it, drawn by the window-button function in the window geometry the pointer hit map
            // clicks with (StyledChromeGeometry), so the drawn box and the clickable box stay one. No title band.
            bool any = false;
            foreach (ref readonly SemanticPart p in parts) any |= StyledChromeGeometry.IsGadget(p.Role);
            if (!any) return;
            PxRect panel = Panel(node.Bounds, DockedBars(node.Parent));
            float frameInset = FrameInset(panel);
            (float bandTop, float bandBottom) = G.Band(panel, node.Bounds, frameInset);
            bool groupHover = GadgetGroupHovered(parts);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (!StyledChromeGeometry.IsGadget(part.Role)) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                WindowButton(parts, part, G.RoutesGadgets ? S.VisibleOf(node) : visible, visible, panel, frameInset, bandTop,
                    bandBottom, groupHover);
            }
        }

        /// <summary>
        /// The panel of popup window <paramref name="w"/> (also its shadow's shape), by the theme's
        /// <see cref="StyledMenuAttachment"/> like a menu box: <c>Floating</c> = the frame line through the middle of the
        /// edge cells on all four sides (a symmetric half-row margin, detached from the control above it); attached modes =
        /// exactly the popup's cells (it touches the control it drops from). A docked scroll bar keeps its seated edge.
        /// </summary>
        private PxRect PopupPanel(int w)
        {
            CellRect b = S.Nodes[w].Bounds;
            PxRect panel = Panel(b, DockedBars(w));
            if (Deco.MenuAttachment != StyledMenuAttachment.Floating)
                return new PxRect(b.X * Cw, b.Y * Ch, panel.X1, b.Bottom * Ch);
            float margin = b.Bottom * Ch - panel.Y1;
            return panel with { Y0 = b.Y * Ch + margin };
        }

        // ── Group box, progress bar, information pane, indicator ───

        /// <summary>
        /// A group box (<see cref="SemanticRole.GroupBox"/>) with its border: the box line through the middle of its border
        /// cells (where <c>TGroupBox</c> draws its box characters), in the family's vocabulary — an etched groove for bevel
        /// themes, a one-unit square line for square themes, a rounded hairline otherwise — and the caption on a plate of the
        /// group's surface that interrupts the top line. Everything stays in the group's own cells (its border ring: the
        /// children are clipped inside it); the caption plate only in the title block's cells. Disabled: the caption in the
        /// disabled colour. Without the UI text path the title block keeps its cell glyphs (<c>GlyphOnly</c>).
        /// </summary>
        private void GroupBox(int n, in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            if (node.Treatment != CellTreatment.Replace || S.VisibleOf(node).IsEmpty) return;
            bool enabled = Enabled(node);
            uint surface = SurfaceOf(S, n, T) ?? T.Panel;
            CellRect b = node.Bounds;
            PxRect cells = Px(b);
            bool bevel = Deco.Buttons == StyledButtonStyle.Bevel;
            float t = bevel || Square ? Dp : Math.Max(1f, Bw);
            var box = new PxRect(cells.X0 + Cw * 0.5f - t * 0.5f, cells.Y0 + Ch * 0.5f - t * 0.5f,
                cells.X1 - Cw * 0.5f + t * 0.5f, cells.Y1 - Ch * 0.5f + t * 0.5f);
            if (Square || bevel || PixelSnap) box = Snap(box);
            if (b.Width < 2 || b.Height < 2 || box.Width <= 2f * t || box.Height <= 2f * t)
            {
                // A one-row or one-column group: the line its box characters make, through the middle.
                PxRect line = b.Height < 2 || box.Height <= 2f * t
                    ? new PxRect(box.X0, MathF.Round(box.Y0 + (box.Height - t) * 0.5f), box.X1, MathF.Round(box.Y0 + (box.Height - t) * 0.5f) + t)
                    : new PxRect(MathF.Round(box.X0 + (box.Width - t) * 0.5f), box.Y0, MathF.Round(box.X0 + (box.Width - t) * 0.5f) + t, box.Y1);
                B.AddUnderlay(Rect(line, pc, bevel ? T.BevelDark : T.PanelBorder));
            }
            else if (bevel)
            {
                // Etched: a shaded line and a lit line one unit right and below it.
                B.AddUnderlay(Rounded(box with { X0 = box.X0 + t, Y0 = box.Y0 + t, X1 = box.X1 + t, Y1 = box.Y1 + t }, pc, 0f, t, 0, T.BevelLight));
                B.AddUnderlay(Rounded(box, pc, 0f, t, 0, T.BevelDark));
            }
            else B.AddUnderlay(Rounded(box, pc, Square ? 0f : ControlRadius, t, 0, T.PanelBorder));

            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.Label) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (visible.IsEmpty) continue;
                PxRect block = Px(part.Bounds);
                uint color = enabled ? T.Text : T.TextDisabled;
                PxRect plate = block;
                if (TextOn && part.Text is { Length: > 0 } text)
                {
                    // TGroupBox writes the title from the block's column 1; a proportional caption keeps its alignment.
                    Align align = part.Value switch { 1 => Align.Center, 2 => Align.Right, _ => Align.Left };
                    float x0 = block.X0 + Cw, width = block.Width - 2f * Cw;
                    (float tx0, float tx1) = Text(visible, text, StyledFontWeight.Regular, x0, width, block.Y0, Ch, align, color, -1, 0, 0);
                    if (tx1 > tx0)
                        plate = block with { X0 = Math.Max(block.X0, MathF.Floor(tx0 - Cw * 0.5f)), X1 = Math.Min(block.X1, MathF.Ceiling(tx1 + Cw * 0.5f)) };
                }
                else GlyphColor(visible, color);
                foreach (CellRect v in visible) B.AddUnderlay(Rect(plate, Px(v), surface));
            }
        }

        /// <summary>
        /// A progress gauge (<see cref="SemanticRole.ProgressBar"/>): a track over the bar's cells and the filled whole cells
        /// <c>TProgressBar</c> draws (or its activity block), in the field vocabulary — sunken field with an accent fill for
        /// sunken themes, a square outlined field for square themes, a slim rounded track otherwise. The fill is the cells
        /// Core filled (its own rounding), so the styled and classic gauges agree and change together. The percentage column
        /// keeps its cell glyphs. No hover or press state: the control takes no input.
        /// </summary>
        private void ProgressBar(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            bool enabled = Enabled(node);
            CellRect track = default, fill = default;
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role == SemanticRole.ProgressBar) { if (part.Index == 0) track = part.Bounds; else fill = part.Bounds; }
                else if (part.Role == SemanticRole.StaticText) GlyphColor(S.VisibleOf(part), enabled ? T.Text : T.TextDisabled);
            }
            if (track.IsEmpty) return;
            PxRect cells = Px(track);
            bool sunken = Deco.Fields == StyledFieldStyle.Sunken;
            PxRect box, inner;
            float radius = 0f;
            if (sunken || Square)
            {
                box = Snap(new PxRect(cells.X0 + Cw * 0.2f, cells.Y0 + 1.5f * D, cells.X1 - Cw * 0.2f, cells.Y1 - 1.5f * D));
                if (sunken)
                {
                    B.AddUnderlay(Rect(box, pc, T.Field));
                    Sunken(box, pc, focused: false);
                    inner = new PxRect(box.X0 + 3f * Dp, box.Y0 + 3f * Dp, box.X1 - 3f * Dp, box.Y1 - 3f * Dp);
                }
                else
                {
                    B.AddUnderlay(Rounded(box, pc, 0f, Dp, T.Field, T.FieldBorder));
                    inner = new PxRect(box.X0 + 2f * Dp, box.Y0 + 2f * Dp, box.X1 - 2f * Dp, box.Y1 - 2f * Dp);
                }
            }
            else
            {
                float h = MathF.Round(Math.Max(4f * D, Ch * 0.3f)), cy = (cells.Y0 + cells.Y1) * 0.5f;
                box = new PxRect(cells.X0 + Cw * 0.2f, MathF.Round(cy - h * 0.5f), cells.X1 - Cw * 0.2f, MathF.Round(cy - h * 0.5f) + h);
                radius = h * 0.5f;
                B.AddUnderlay(Rounded(box, pc, radius, Bw, T.Track, T.FieldBorder));
                inner = box;
            }
            if (fill.IsEmpty || inner.Width <= 0f || inner.Height <= 0f) return;
            float per = inner.Width / track.Width;
            var bar = new PxRect(inner.X0 + (fill.X - track.X) * per, inner.Y0, inner.X0 + (fill.Right - track.X) * per, inner.Y1);
            if (radius == 0f) bar = Snap(bar);
            if (bar.Width <= 0f) return;
            B.AddUnderlay(Rounded(bar, pc, Math.Min(radius, bar.Width * 0.5f), 0f, enabled ? T.Accent : T.TextDisabled, 0));
        }

        /// <summary>
        /// The file information pane (<see cref="SemanticRole.InfoPane"/>): a read-only well in the list vocabulary (list
        /// surface and border; sunken edges for sunken themes) under its grid-exact text, the file name in the list text
        /// colour and the path and details rows in the secondary colour. No hover or selection: it takes no input.
        /// </summary>
        private void InfoPane(in SemanticNode node, PxRect pc)
        {
            PxRect cells = Px(node.Bounds);
            var box = new PxRect(cells.X0 + Cw * 0.15f, cells.Y0 + D, cells.X1 - Cw * 0.15f, cells.Y1 - D);
            if (Deco.Fields == StyledFieldStyle.Sunken)
            {
                box = Snap(box);
                B.AddUnderlay(Rect(box, pc, T.List));
                Sunken(box, pc, focused: false);
            }
            else B.AddUnderlay(Rounded(PixelSnap || Square ? Snap(box) : box, pc, ControlRadius, Bw, T.List, T.ListBorder));
            bool enabled = Enabled(node);
            foreach (CellRect v in S.VisibleOf(node))
                for (int y = v.Y; y < v.Bottom; y++)
                    GlyphColorRect(new CellRect(v.X, y, v.Width, 1),
                        !enabled ? T.TextDisabled : y - node.Bounds.Y == 1 ? T.ListText : T.TextSecondary);
        }

        /// <summary>
        /// A help topic (<see cref="SemanticRole.HelpText"/>): the document well in the list vocabulary (list
        /// surface and border; sunken for sunken themes) under the grid-exact topic text in the list text colour. A link is
        /// drawn in the theme's <c>link</c> colour; the selected link (the one Enter follows) on the accent with the
        /// on-accent text while the viewer has the focus, on the neutral selection otherwise. Only colours change: glyphs,
        /// wrapping and positions are the cells <c>THelpViewer.Draw</c> wrote.
        /// </summary>
        private void HelpText(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            // Help text starts in the viewer's first column, so the well fills whole cells (an inset would put its line
            // and the surface behind it into the first glyph): a flat document surface, framed by its window, in sunken
            // themes, and like a memo a surface with its line on the outermost pixels, below the glyphs, in the others.
            PxRect cells = Px(node.Bounds);
            if (Deco.Fields == StyledFieldStyle.Sunken) B.AddUnderlay(Rect(Snap(cells), pc, T.List));
            else
            {
                bool pixel = PixelSnap || Square;
                B.AddUnderlay(Rounded(cells, pc, pixel ? 0f : ControlRadius, pixel ? Math.Min(Bw, Dp) : Bw, T.List, T.ListBorder));
            }
            bool enabled = Enabled(node);
            GlyphColor(S.VisibleOf(node), enabled ? T.ListText : T.TextDisabled);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.HelpLink) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (!enabled) { GlyphColor(visible, T.TextDisabled); continue; }
                if ((part.State & SemanticState.Current) == 0) { GlyphColor(visible, T.Link); continue; }
                bool focused = (part.State & SemanticState.Focused) != 0;
                PxRect cell = Px(part.Bounds);
                var plate = new PxRect(cell.X0 - Cw * 0.15f, cell.Y0 + D, cell.X1 + Cw * 0.15f, cell.Y1 - D);
                B.AddUnderlay(Rounded(PixelSnap || Square ? Snap(plate) : plate, pc, ControlRadius * 0.6f, 0f,
                    focused ? T.Accent : T.ListSelected, 0));
                GlyphColor(visible, focused ? T.OnAccent : T.ListSelectedText);
            }
        }

        /// <summary>
        /// A multi-line text field (<see cref="SemanticRole.Memo"/>). A theme whose memo cell pairs both read
        /// (<see cref="StyledContrastRules.MemoUsesCellPalette"/>) keeps the colours of its own attributes on whole cells,
        /// as the cell pass draws them. Any other theme draws the memo with its input-field tokens, as a field that fills its cells: text
        /// starts in the first column, so the border is in the underlay, below the glyphs. Only colours change.
        /// </summary>
        private void Memo(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            PxRect box = Px(node.Bounds);
            ReadOnlySpan<CellRect> visible = S.VisibleOf(node);
            uint ink, selection, selectionInk;
            if (StyledContrastRules.MemoUsesCellPalette(T))
            {
                StyledCellPalette cells = In.CellPalette ?? T.CellPalette;
                int attributes = node.Content?.Number ?? 0;
                B.AddUnderlay(Rect(box, pc, Cell(cells, attributes >> 4 & 15)));
                ink = Cell(cells, attributes & 15);
                selection = Cell(cells, attributes >> 12 & 15);
                selectionInk = Cell(cells, attributes >> 8 & 15);
            }
            else
            {
                bool focused = Enabled(node) && (node.State & SemanticState.Focused) != 0;
                uint border = focused ? T.Accent : Enabled(node) && Hovered(visible) ? T.FieldBorderHover : T.FieldBorder;
                bool pixel = PixelSnap || Square || Deco.Fields == StyledFieldStyle.Sunken;
                float edge = pixel ? Dp : focused ? Math.Max(1.6f * D, Bw) : Bw;
                B.AddUnderlay(Rounded(box, pc, pixel ? 0f : ControlRadius, edge, T.Field, border));
                ink = T.FieldText;
                selection = T.Selection;
                selectionInk = T.SelectionText;
                if (focused)
                    foreach (CellRect r in visible) In.CaretRegions.Add(r);
            }
            GlyphColor(visible, ink);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.TextSelection) continue;
                B.AddUnderlay(Rect(Px(part.Bounds), pc, selection));
                GlyphColor(S.VisibleOf(part), selectionInk);
            }

            static uint Cell(StyledCellPalette palette, int index) => palette[index] << 8 | 0xFF;
        }

        /// <summary>
        /// An editor's position indicator (<see cref="SemanticRole.Indicator"/>). Its line fill is not drawn: on a window's
        /// bottom frame row the window's own frame line shows through, and the <c>line:column</c> run (and the modified
        /// mark) sit on a plate of the window surface that interrupts that line exactly under the run's cells, never below
        /// the panel's edge and, on a docked edge, never over the frame lines; elsewhere a hairline in the frame colour
        /// stands for the line. The run keeps its cell glyphs (grid-exact), in the secondary text colour; the mark in the accent.
        /// </summary>
        private void Indicator(int n, in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            uint surface = SurfaceOf(S, n, T) ?? T.Panel;
            int w = node.Parent;
            bool frameRow = (uint)w < (uint)S.Nodes.Length && S.Nodes[w].Role is SemanticRole.Window or SemanticRole.Dialog
                && node.Bounds.Y == S.Nodes[w].Bounds.Bottom - 1 && node.Bounds.Height == 1;
            float plateBottom;
            if (frameRow)
            {
                Docked docked = DockedBars(w);
                PxRect panel = Panel(S.Nodes[w].Bounds, docked);
                float inside = panel.Y1 - FrameInset(panel);
                if (inside > pc.Y0) B.AddUnderlay(Rect(pc with { Y1 = Math.Min(pc.Y1, inside) }, pc, surface));
                plateBottom = docked.Bottom ? inside : panel.Y1;
            }
            else
            {
                B.AddUnderlay(Rect(pc, pc, surface));
                PxRect cells = Px(node.Bounds);
                float t = Math.Max(1f, MathF.Round(D)), y = MathF.Round(cells.Y0 + (Ch - t) * 0.5f);
                B.AddUnderlay(Rect(new PxRect(cells.X0, y, cells.X1, y + t), pc, T.PanelBorder));
                plateBottom = cells.Y0 + Ch;
            }
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.StaticText) continue;
                PxRect plate = Px(part.Bounds) with { Y1 = Math.Min(Px(part.Bounds).Y1, plateBottom) };
                if (plate.Height > 0f) B.AddUnderlay(Rect(plate, pc, surface));
                GlyphColor(S.VisibleOf(part), part.Index == 1 ? T.Accent : T.TextSecondary);
            }
        }

        // ── Check boxes and radio buttons ────────────────────────────────────

        private void Cluster(in SemanticNode node, ReadOnlySpan<SemanticPart> parts)
        {
            bool viewEnabled = Enabled(node);
            bool radio = node.Role == SemanticRole.RadioGroup;
            float side = MathF.Round(Math.Min(Ch * 0.6f, Cw * 2.4f));
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role is not (SemanticRole.CheckBox or SemanticRole.RadioButton or SemanticRole.MultiCheckBox)) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (visible.IsEmpty) continue;
                bool enabled = viewEnabled && (part.State & SemanticState.Enabled) != 0;
                bool isChecked = (part.State & SemanticState.Checked) != 0;
                // More than two states: the control's own character says which one. It is text, which overlays cover, so
                // its box goes under the cells. Without UI text a check mark stands for every state but the first.
                string? state = TextOn ? part.Detail : null;
                if (state == " ") isChecked = false;
                bool focused = (part.State & SemanticState.Focused) != 0;
                bool hover = enabled && Hovered(visible);
                PxRect cells = Px(part.Bounds);
                // TCluster draws " [x] text": the mark sits in the item's column 2; the text starts at column 5.
                float cx = cells.X0 + 2.5f * Cw, cy = (cells.Y0 + cells.Y1) * 0.5f;
                var box = new PxRect(MathF.Round(cx - side * 0.5f), MathF.Round(cy - side * 0.5f),
                    MathF.Round(cx - side * 0.5f) + side, MathF.Round(cy - side * 0.5f) + side);
                float r = radio ? side * 0.5f : Square ? 0f : Math.Min(4f * D, side * 0.25f);
                // Plain check boxes: the box keeps its surface and the mark is drawn in the text colour.
                bool plain = Deco.CheckBoxes == StyledCheckBoxStyle.Plain;
                bool dotted = Deco.Focus == StyledFocusStyle.Dotted;
                foreach (CellRect v in visible)
                {
                    PxRect clip = Px(v);
                    StyledShapeInstance face = isChecked && enabled && !plain
                        ? Rounded(box, clip, r, 0f, hover ? T.AccentHover : T.Accent, 0)
                        : Rounded(box, clip, r, plain ? Bw : 1.3f * D, hover ? T.CheckHover : enabled ? T.CheckBox : T.Panel,
                            enabled ? T.CheckBorder : T.TextDisabled);
                    if (state != null) B.AddUnderlay(face);
                    else B.AddOverlay(face);
                    if (state == null && isChecked)
                    {
                        uint mark = plain ? (enabled ? T.Text : T.TextDisabled) : enabled ? T.OnAccent : T.TextDisabled;
                        if (radio)
                        {
                            float dot = side * 0.38f;
                            B.AddOverlay(Rounded(Centered(box, dot, dot), clip, dot * 0.5f, 0f, mark, 0));
                        }
                        else
                            B.AddOverlay(Deco.CheckMark switch
                            {
                                StyledCheckMarkStyle.Cross => Cross(Centered(box, side * 0.5f, side * 0.5f), clip, 1.8f * D, mark),
                                StyledCheckMarkStyle.Fill => Rect(Snap(Centered(box, side * 0.5f, side * 0.5f)), clip, mark),
                                _ => Check(Centered(box, side * 0.8f, side * 0.8f), clip, 1.8f * D, mark),
                            });
                    }
                    if (focused && enabled && !dotted) B.AddOverlay(FocusRing(box, clip, r));
                }
                if (state is not (null or " "))
                {
                    uint mark = !enabled ? T.TextDisabled : isChecked && !plain ? T.OnAccent : T.Text;
                    // The classic mark's three cells, so that a wide character is not cut.
                    Text(visible, state, StyledFontWeight.Regular, cells.X0 + Cw, 3f * Cw, box.Y0, side, Align.Center, mark, -1, 0, mark,
                        new TitlePlacement(cells.Y0 - Ch, cells.Y1 + Ch, StyledTitleCentering.Ink, -D));
                }
                if (part.Text is { Length: > 0 } text)
                {
                    float x0 = box.X1 + Cw * 0.6f;
                    (float tx0, float tx1) = Text(visible, text, StyledFontWeight.Regular, x0, cells.X1 - x0, cells.Y0, Ch, Align.Left,
                        enabled ? T.Text : T.TextDisabled, part.HotkeyOffset, part.HotkeyLength, enabled ? T.Hotkey : T.TextDisabled);
                    // Dotted focus: around the item's text (inside the item's own cells).
                    if (focused && enabled && dotted && tx1 > tx0)
                        foreach (CellRect v in visible)
                            Dotted(Snap(new PxRect(tx0 - Cw * 0.25f, cells.Y0 + 2f * D, tx1 + Cw * 0.25f, cells.Y1 - 2f * D)), Px(v), T.FocusRing);
                }
            }
        }

        // ── Tables, hex dumps, source text ───────────────────────────────────

        // The surface of a view whose text starts in its first column: whole cells, its line on the outermost pixels
        // below the glyphs. Returns the area inside the line.
        private PxRect GridWell(in SemanticNode node, PxRect pc, uint fill, uint line)
        {
            PxRect box = Snap(Px(node.Bounds));
            if (Deco.Fields == StyledFieldStyle.Sunken)
            {
                B.AddUnderlay(Rect(box, pc, fill));
                return box;
            }
            float edge = PixelSnap || Square ? Math.Min(Bw, Dp) : Bw;
            B.AddUnderlay(Rounded(box, pc, 0f, edge, fill, line));
            return new PxRect(box.X0 + edge, box.Y0 + edge, box.X1 - edge, box.Y1 - edge);
        }

        /// <summary>
        /// A data table (<see cref="SemanticRole.Table"/>): titles on the panel colour, the current row in the neutral
        /// selection, the current cell in the accent while the table has the focus and outlined otherwise. Only colours
        /// and lines change; the text keeps its cells.
        /// </summary>
        private void Table(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            bool enabled = Enabled(node);
            PxRect inner = GridWell(node, pc, T.List, T.ListBorder);
            float hairline = Math.Max(1f, MathF.Floor(D));
            uint alert = 0;
            GlyphColor(S.VisibleOf(node), enabled ? T.ListText : T.TextDisabled);
            foreach (ref readonly SemanticPart part in parts)
            {
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                PxRect cell = Px(part.Bounds);
                bool current = (part.State & SemanticState.Current) != 0;
                switch (part.Role)
                {
                    case SemanticRole.TableHeader:
                        // Down to the line, which runs through the middle of the row below.
                        B.AddUnderlay(Rect(Within(cell with { Y1 = cell.Y1 + Ch * 0.5f }, inner), pc, T.Panel));
                        GlyphColor(visible, enabled ? T.Text : T.TextDisabled);
                        break;
                    case SemanticRole.ListRow when enabled && (current || Hovered(visible)):
                        B.AddUnderlay(Rect(Within(cell, inner), pc, current ? T.ListSelected : T.ListHover));
                        if (current) GlyphColor(visible, T.ListSelectedText);
                        break;
                    case SemanticRole.TableRowHeader when enabled && !RowIsCurrent(parts, part.Bounds.Y):
                        GlyphColor(visible, T.TextSecondary);
                        break;
                    case SemanticRole.TableCell when enabled && current:
                        bool focused = (part.State & SemanticState.Focused) != 0;
                        B.AddUnderlay(Rounded(Within(cell, inner), pc, 0f, focused ? 0f : hairline,
                            focused ? T.Accent : T.ListSelected, T.ListSelectedText));
                        GlyphColor(visible, focused ? T.OnAccent : T.ListSelectedText);
                        break;
                    case SemanticRole.TableCell when enabled && !RowIsCurrent(parts, part.Bounds.Y):
                        if (part.Value == (int)ContentTone.Muted) GlyphColor(visible, T.TextSecondary);
                        else if (part.Value == (int)ContentTone.Alert)
                        {
                            if (alert == 0) alert = StyledContentInk.For(T, T.List, T.ListText, StyledContentInk.LightRed);
                            GlyphColor(visible, alert);
                        }
                        break;
                    case SemanticRole.TableLine:
                        bool vertical = (part.State & SemanticState.Vertical) != 0;
                        float x = MathF.Floor((cell.X0 + cell.X1 - hairline) * 0.5f), y = MathF.Floor((cell.Y0 + cell.Y1 - hairline) * 0.5f);
                        PxRect line = vertical ? cell with { X0 = x, X1 = x + hairline } : cell with { Y0 = y, Y1 = y + hairline };
                        B.AddUnderlay(Rect(Within(line, inner), pc, vertical ? T.Separator : T.ListBorder));
                        break;
                }
            }
        }

        private static bool RowIsCurrent(ReadOnlySpan<SemanticPart> parts, int y)
        {
            foreach (ref readonly SemanticPart part in parts)
                if (part.Role == SemanticRole.ListRow && (part.State & SemanticState.Current) != 0) return part.Bounds.Y == y;
            return false;
        }

        /// <summary>A hex dump (<see cref="SemanticRole.HexDump"/>): offsets on a quiet gutter, a line before the characters.</summary>
        private void HexDump(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            bool enabled = Enabled(node);
            PxRect inner = GridWell(node, pc, T.List, T.ListBorder);
            float hairline = Math.Max(1f, MathF.Floor(D));
            GlyphColor(S.VisibleOf(node), enabled ? T.ListText : T.TextDisabled);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.HexColumn || part.Index == 1) continue;
                PxRect cell = Px(part.Bounds);
                // Both lines stand in a blank column, over the whole height of the view.
                float x = MathF.Round(part.Index == 0 ? cell.X1 + Cw * 0.5f : cell.X0 - Cw * 0.5f);
                if (part.Index == 0)
                {
                    B.AddUnderlay(Rect(Within(inner with { X1 = x }, inner), pc, T.Panel));
                    if (enabled) GlyphColor(S.VisibleOf(part), T.TextSecondary);
                }
                B.AddUnderlay(Rect(Within(inner with { X0 = x, X1 = x + hairline }, inner), pc, T.Separator));
            }
        }

        /// <summary>
        /// Source text (<see cref="SemanticRole.CodeText"/>) on the input-field surface with the field's selection and
        /// caret. The syntax colours of the unselected cells are put on every frame, from the cells
        /// (<see cref="StyledContentInk.ApplySyntax"/>): highlighting that arrives later changes cells, not the scene.
        /// </summary>
        private void CodeText(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            GridWell(node, pc, T.Field, T.FieldBorder);
            ReadOnlySpan<CellRect> visible = S.VisibleOf(node);
            GlyphColor(visible, Enabled(node) ? T.FieldText : T.TextDisabled);
            if (Enabled(node) && (node.State & SemanticState.Focused) != 0)
                foreach (CellRect r in visible) In.CaretRegions.Add(r);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.TextSelection) continue;
                B.AddUnderlay(Rect(Px(part.Bounds), pc, T.Selection));
                Put(S.VisibleOf(part), T.SelectionText, T.Selection); // not a syntax colour
            }
        }

        // ── Lists ────────────────────────────────────────────────────────────

        private void List(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            bool enabled = Enabled(node);
            bool focusedView = (node.State & SemanticState.Focused) != 0;
            PxRect box = Px(node.Bounds);
            // Inset = the frame inside the list's own cells (four edges); outset = the geometry, 2 dip
            // outside the cells, whose top and bottom the painter clip (the list's cells) removes.
            bool inset = Deco.ListFrame == StyledListFrameStyle.Inset;
            box = inset ? box with { X0 = box.X0 + Cw * 0.15f } : box with { X0 = box.X0 + Cw * 0.15f, Y0 = box.Y0 - 2f * D, Y1 = box.Y1 + 2f * D };
            bool listFocus = focusedView && enabled;
            bool sunken = Deco.Fields == StyledFieldStyle.Sunken;
            float edge = sunken ? 2f * Dp : listFocus ? Math.Max(1.6f * D, Bw) : Bw;
            // The focused list's keyboard indicator: accent border (like a focused field) plus the accent current row.
            // The list of a popup (combo dropdown) has no frame of its own: its rows lie on the popup's surface,
            // whose border is the popup's (PopupFrame); the current row's accent is the keyboard indicator.
            bool popupList = IsPopup(node.Parent);
            if (popupList)
            {
                box = Px(node.Bounds);
                B.AddUnderlay(Rect(box, pc, T.List));
                edge = 0f;
            }
            else if (sunken)
            {
                box = Snap(box);
                B.AddUnderlay(Rect(box, pc, T.List));
                Sunken(box, pc, listFocus);
            }
            else B.AddUnderlay(Rounded(box, pc, ControlRadius, edge, T.List, listFocus ? T.Accent : T.ListBorder));
            // Inset: row highlights and separators stay inside the frame's edge.
            PxRect inner = inset || popupList ? new PxRect(box.X0 + edge, box.Y0 + edge, box.X1 - edge, box.Y1 - edge)
                : new PxRect(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue);
            GlyphColor(S.VisibleOf(node), enabled ? T.ListText : T.TextDisabled);
            foreach (ref readonly SemanticPart part in parts)
            {
                PxRect cell = Px(part.Bounds);
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (part.Role == SemanticRole.ListRow)
                {
                    // Current = keyboard position; Selected = persistent data selection. Accent only for the current row
                    // of the focused list; a selected row elsewhere, or the current row of an unfocused list, is neutral.
                    bool current = (part.State & SemanticState.Current) != 0;
                    bool rowFocused = (part.State & SemanticState.Focused) != 0 || (focusedView && current);
                    bool selected = (part.State & SemanticState.Selected) != 0 || current;
                    StyledVisualState vs = StyledStates.Resolve(enabled, rowFocused, selected, rowFocused, Hovered(visible), false);
                    var pill = new PxRect(cell.X0 + Cw * 0.3f, Math.Max(cell.Y0 + D, inner.Y0), Math.Min(cell.X1 - Cw * 0.15f, inner.X1),
                        Math.Min(cell.Y1 - D, inner.Y1));
                    switch (vs.Fill)
                    {
                        case StyledFill.Disabled: GlyphColor(visible, T.TextDisabled); break;
                        case StyledFill.SelectedFocused:
                            B.AddUnderlay(Rounded(pill, pc, ControlRadius * 0.8f, 0f, T.Accent, 0));
                            Put(visible, T.OnAccent, T.Accent);
                            break;
                        case StyledFill.Selected:
                            B.AddUnderlay(Rounded(pill, pc, ControlRadius * 0.8f, 0f, T.ListSelected, 0));
                            Put(visible, T.ListSelectedText, T.ListSelected);
                            break;
                        case StyledFill.Hover:
                            B.AddUnderlay(Rounded(pill, pc, ControlRadius * 0.8f, 0f, T.ListHover, 0));
                            break;
                    }
                }
                else if (part.Role == SemanticRole.TreeGraph)
                {
                    // An outline row's tree connectors, after its row: quieter than the row text, on the accent
                    // row the accent text colour.
                    bool rowFocused = (part.State & SemanticState.Focused) != 0
                        || (focusedView && (part.State & SemanticState.Current) != 0);
                    GlyphColor(visible, !enabled ? T.TextDisabled : rowFocused ? T.OnAccent : T.TextSecondary);
                }
                else if (part.Role == SemanticRole.ListSeparator)
                {
                    PxRect line = Centered(cell, Math.Max(1f, D), cell.Height);
                    line = line with { Y0 = Math.Max(line.Y0, inner.Y0), Y1 = Math.Min(line.Y1, inner.Y1) };
                    B.AddUnderlay(Rect(line, pc, T.Separator));
                }
            }
        }

        private void ScrollBar(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            bool vertical = (node.State & SemanticState.Vertical) != 0;
            bool enabled = Enabled(node);
            if (Deco.ScrollBars == StyledScrollBarStyle.Boxed) { BoxedScrollBar(node, parts, pc, vertical, enabled); return; }
            // The track runs between the arrow cells; every shape stays inside the bar's own cell strip.
            CellRect inner = node.Bounds;
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role == SemanticRole.ScrollArrowBack)
                    inner = vertical ? inner with { Y = part.Bounds.Bottom, Height = inner.Bottom - part.Bounds.Bottom }
                        : inner with { X = part.Bounds.Right, Width = inner.Right - part.Bounds.Right };
                else if (part.Role == SemanticRole.ScrollArrowForward)
                    inner = vertical ? inner with { Height = part.Bounds.Y - inner.Y } : inner with { Width = part.Bounds.X - inner.X };
            }
            // The theme's per-axis thickness narrows every shape to a strip of the bar's cells (docked: on the
            // frame side; free: on the leading side); without one the strip is the whole cell.
            bool alignEnd = DockedOnEdge(node, vertical);
            bool thin = G.HasBarThickness(vertical);
            // A docked strip stops at the frame inside, like the bar surface (DockedBarSurface): the frame lines stay visible.
            PxRect bar = G.BarStrip(thin ? DockedBarSurface(node, Px(inner)) : Px(inner), vertical, alignEnd);
            float across = thin ? (vertical ? G.VerticalBarThickness : G.HorizontalBarThickness) : vertical ? Cw : Ch;
            PxRect track = vertical
                ? Centered(bar, across * 0.34f, bar.Height - 2f * D)
                : Centered(bar, bar.Width - 2f * D, across * 0.34f);
            float trackRadius = Square ? 0f : Math.Min(track.Width, track.Height) * 0.5f;
            if (!inner.IsEmpty) B.AddUnderlay(Rounded(track, pc, trackRadius, 0f, T.Track, 0));
            foreach (ref readonly SemanticPart part in parts)
            {
                PxRect cell = G.BarStrip(thin ? DockedBarSurface(node, Px(part.Bounds)) : Px(part.Bounds), vertical, alignEnd);
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                switch (part.Role)
                {
                    case SemanticRole.ScrollThumb:
                    {
                        bool hover = enabled && Hovered(visible);
                        float thick = Math.Max(5f * D, across * 0.5f);
                        PxRect thumb = vertical
                            ? Centered(cell, Math.Min(thick, across - 2f * D), cell.Height - 2f * D)
                            : Centered(cell, cell.Width - 2f * D, Math.Min(thick, across - 2f * D));
                        float r = Square ? 0f : Math.Min(thumb.Width, thumb.Height) * 0.5f;
                        B.AddUnderlay(Rounded(thumb, pc, r, 0f, hover ? T.ThumbHover : enabled ? T.Thumb : T.Track, 0));
                        break;
                    }
                    case SemanticRole.ScrollArrowBack:
                    case SemanticRole.ScrollArrowForward:
                    {
                        bool back = part.Role == SemanticRole.ScrollArrowBack;
                        StyledChevron dir = vertical ? back ? StyledChevron.Up : StyledChevron.Down
                            : back ? StyledChevron.Left : StyledChevron.Right;
                        float side = (thin ? Math.Min(Math.Min(Cw, Ch), across) : Math.Min(Cw, Ch)) * 0.8f;
                        uint color = !enabled ? T.TextDisabled : Hovered(visible) ? T.Text : T.Arrow;
                        foreach (CellRect v in visible)
                            Arrow(Centered(cell, side, side), Px(v), dir, 1.4f * D, color);
                        break;
                    }
                }
            }
        }

        // ── Menus and bars ───────────────────────────────────────────────────

        /// <summary>
        /// The panel of menu box <paramref name="n"/> (also its shadow's shape), by the theme's
        /// <see cref="StyledMenuAttachment"/>: <c>Floating</c> = the panel inset inside the box's cells (a gap under
        /// the bar); <c>Attached</c> / <c>OverlappingBorder</c> = exactly the box's cells. A box whose top row lies directly
        /// below a menu bar then starts above its cells, by its border (<c>OverlappingBorder</c>: the bar's bottom line is
        /// the box's top border) and by its corner radius (rounded corners never notch the join); the painter clip (the
        /// box's own cells) removes what lies above, so nothing is drawn outside the box's cells and the drawn box is the
        /// clickable box.
        /// </summary>
        private PxRect MenuPanel(int n)
        {
            CellRect b = S.Nodes[n].Bounds;
            StyledMenuAttachment attachment = Deco.MenuAttachment;
            if (attachment == StyledMenuAttachment.Floating)
                return new(b.X * Cw + Cw * 0.35f, b.Y * Ch + Ch * 0.3f, b.Right * Cw - Cw * 0.35f, b.Bottom * Ch - Ch * 0.3f);
            PxRect cells = Px(b);
            if (!UnderMenuBar(b)) return cells;
            float up = (attachment == StyledMenuAttachment.OverlappingBorder ? Bw : 0f) + MenuRadius;
            return cells with { Y0 = cells.Y0 - up };
        }

        /// <summary>The box's top row is the row right below a menu bar, inside the bar's columns.</summary>
        private bool UnderMenuBar(CellRect box)
        {
            foreach (ref readonly SemanticNode bar in S.Nodes)
                if (bar.Role == SemanticRole.MenuBar && bar.Bounds.Bottom == box.Y && box.X >= bar.Bounds.X && box.X < bar.Bounds.Right)
                    return true;
            return false;
        }

        /// <summary>
        /// A one-device-pixel hairline along the bar's edge that faces the desktop (menu bar: bottom, status
        /// line: top), inside the bar's own cells, so the one-row bars read as bars in both themes.
        /// </summary>
        private void BarEdge(in SemanticNode node, PxRect pc, bool bottom)
        {
            PxRect cells = Px(node.Bounds);
            float t = Math.Max(1f, MathF.Round(D));
            PxRect line = bottom ? cells with { Y0 = cells.Y1 - t } : cells with { Y1 = cells.Y0 + t };
            B.AddUnderlay(Rect(line, pc, T.BarBorder));
        }

        /// <summary>
        /// A bar item's highlight. In the <b>underlay</b> (painter clip), not the overlay: the overlay is drawn
        /// after the UI text pass, so an opaque pill there covered the item's own text; a higher menu box still paints
        /// over the underlay in painter order.
        /// </summary>
        private void BarPill(PxRect cell, PxRect pc, uint fill) =>
            B.AddUnderlay(Rounded(new PxRect(cell.X0 + D, cell.Y0 + 2f * D, cell.X1 - D, cell.Y1 - 2f * D), pc,
                ControlRadius, 0f, fill, 0));

        private void MenuBar(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            BarEdge(node, pc, bottom: true);
            // A bar that draws its own characters (a described subclass): the pills are the same, the text is in the cells.
            bool glyphs = node.Treatment == CellTreatment.GlyphOnly;
            if (glyphs) GlyphColor(S.VisibleOf(node), Enabled(node) ? T.BarText : T.TextDisabled);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role != SemanticRole.MenuItem) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                bool enabled = (part.State & SemanticState.Enabled) != 0;
                bool current = (part.State & SemanticState.Current) != 0;
                PxRect cell = Px(part.Bounds);
                // Current (the open title, or the keyboard position in the bar) is one step stronger than hover; a
                // disabled current title still shows where the keyboard is, neutrally.
                StyledVisualState vs = StyledStates.Resolve(enabled, false, current, false, Hovered(visible), false);
                uint textColor = enabled ? T.BarText : T.TextDisabled;
                uint hotkeyColor = enabled ? T.BarHotkey : T.TextDisabled;
                // Inverse: the open title's cells in the accent, its text on-accent.
                if (current && Deco.BarHighlight == StyledBarHighlightStyle.Inverse && enabled)
                {
                    B.AddUnderlay(Rect(cell with { Y1 = cell.Y1 - Dp }, pc, T.Accent));
                    textColor = T.OnAccent;
                    hotkeyColor = T.HotkeyOnAccent;
                }
                else if (current) BarPill(cell, pc, T.BarOpen);
                else if (vs.Fill == StyledFill.Hover) BarPill(cell, pc, T.BarHover);
                // The other cells get the inks of the bar's own attributes on every frame (StyledContentInk.ApplySyntax).
                if (glyphs && !enabled) Put(visible, T.TextDisabled, current ? T.BarOpen : T.MenuBar);
                else if (glyphs && current && Deco.BarHighlight == StyledBarHighlightStyle.Inverse) Put(visible, T.OnAccent, T.Accent);
                if (part.Text is { Length: > 0 } text)
                    Text(visible, text, StyledFontWeight.Regular, cell.X0, cell.Width, cell.Y0, cell.Height, Align.Center,
                        textColor, part.HotkeyOffset, part.HotkeyLength, hotkeyColor);
            }
        }

        private void Menu(int n, in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            PxRect panel = MenuPanel(n);
            float radius = MenuRadius;
            if ((node.State & SemanticState.Shadowed) != 0) WindowShadow(n, node, pc, Ch * 0.15f, radius);
            B.AddUnderlay(Rounded(panel, pc, radius, Bw, T.Menu, T.MenuBorder));
            foreach (ref readonly SemanticPart part in parts)
            {
                PxRect cell = Px(part.Bounds);
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                if (part.Role == SemanticRole.MenuSeparator)
                {
                    // The menu border colour (the list separator token was invisible on the dark menu surface).
                    B.AddUnderlay(Rect(Centered(cell with { X0 = panel.X0 + Cw * 0.5f, X1 = panel.X1 - Cw * 0.5f },
                        panel.Width - Cw, Math.Max(1f, D)), pc, T.MenuBorder));
                    continue;
                }
                if (part.Role != SemanticRole.MenuItem) continue;
                bool enabled = (part.State & SemanticState.Enabled) != 0;
                bool current = (part.State & SemanticState.Current) != 0;
                PxRect row = new(panel.X0 + Cw * 0.25f, cell.Y0 + D, panel.X1 - Cw * 0.25f, cell.Y1 - D);
                // The open box is the focused menu: its current item is the accent selection; hover is the lightest step
                // and never covers the current item; a disabled current item stays visible as a neutral pill.
                StyledVisualState vs = StyledStates.Resolve(enabled, false, current, true, Hovered(visible), false);
                uint text = vs.Fill switch { StyledFill.Disabled => T.TextDisabled, StyledFill.SelectedFocused => T.OnAccent, _ => T.Text };
                if (vs.Fill == StyledFill.SelectedFocused) B.AddUnderlay(Rounded(row, pc, ControlRadius, 0f, T.Accent, 0));
                else if (current) B.AddUnderlay(Rounded(row, pc, ControlRadius, 0f, T.BarOpen, 0));
                else if (vs.Fill == StyledFill.Hover) B.AddUnderlay(Rounded(row, pc, ControlRadius, 0f, T.BarHover, 0));
                // TMenuBox writes the name from the item's column 1 and the shortcut up to one column before its end;
                // text stays inside the item's own cells (its visible rectangles clip it).
                float x0 = cell.X0 + Cw * 0.75f, x1 = cell.X1 - Cw * 0.75f;
                bool hasDetail = part.Detail is { Length: > 0 };
                if (part.Text is { Length: > 0 } name)
                    Text(visible, name, StyledFontWeight.Regular, x0, (x1 - x0) * (hasDetail ? 0.68f : 1f), cell.Y0, cell.Height,
                        Align.Left, text, part.HotkeyOffset, part.HotkeyLength,
                        vs.Fill switch { StyledFill.Disabled => T.TextDisabled, StyledFill.SelectedFocused => T.HotkeyOnAccent, _ => T.Hotkey });
                if (hasDetail)
                    Text(visible, part.Detail!, StyledFontWeight.Regular, x0 + (x1 - x0) * 0.4f, (x1 - x0) * 0.6f, cell.Y0, cell.Height,
                        Align.Right, current && enabled ? T.OnAccent : T.TextSecondary, -1, 0, 0);
                if ((part.State & SemanticState.HasSubmenu) != 0)
                {
                    float side = Math.Min(Cw, Ch) * 0.6f;
                    PxRect icon = Centered(new PxRect(x1 - Cw, cell.Y0, x1, cell.Y1), side, side);
                    foreach (CellRect v in visible) Arrow(icon, Px(v), StyledChevron.Right, 1.4f * D, text);
                }
            }
        }

        private void StatusLine(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc)
        {
            BarEdge(node, pc, bottom: false);
            bool glyphs = node.Treatment == CellTreatment.GlyphOnly; // as in MenuBar
            if (glyphs) GlyphColor(S.VisibleOf(node), Enabled(node) ? T.BarText : T.TextDisabled);
            foreach (ref readonly SemanticPart part in parts)
            {
                if (part.Role == SemanticRole.Label && part.Text is { } hint)
                {
                    PxRect area = Px(part.Bounds);
                    float line = Math.Max(1f, MathF.Floor(D)), at = MathF.Round(area.X0 - 1.5f * Cw);
                    B.AddUnderlay(Rect(new PxRect(at, area.Y0 + Ch * 0.2f, at + line, area.Y1 - Ch * 0.2f), pc, T.BarBorder));
                    Text(S.VisibleOf(part), hint, StyledFontWeight.Regular, area.X0, area.Width, area.Y0, area.Height, Align.Left, T.BarText, -1, 0, T.BarText);
                    continue;
                }
                if (part.Role != SemanticRole.StatusItem || !glyphs && string.IsNullOrEmpty(part.Text)) continue;
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                bool enabled = (part.State & SemanticState.Enabled) != 0;
                PxRect cell = Px(part.Bounds);
                if (StyledStates.Resolve(enabled, false, false, false, Hovered(visible), false).Fill == StyledFill.Hover)
                    BarPill(cell, pc, T.BarHover);
                if (glyphs)
                {
                    if (!enabled) Put(visible, T.TextDisabled, T.StatusBar);
                    continue;
                }
                // The key (hotkey run) emphasised in the bar key colour (≥ 4.5:1, as TV highlights it), the
                // action in the bar text colour; disabled items are wholly disabled-coloured.
                Text(visible, part.Text!, StyledFontWeight.Regular, cell.X0, cell.Width, cell.Y0, cell.Height, Align.Center,
                    enabled ? T.BarText : T.TextDisabled, part.HotkeyOffset, part.HotkeyLength, enabled ? T.BarHotkey : T.TextDisabled);
            }
        }

        // ── Theme logo ─────────────────────────────────────────────

        /// <summary>
        /// The theme's desktop logo inside the desktop background: natural size (image pixels x density), scaled down to
        /// fit its cell box and the background less a one-cell margin, never up; placed by the theme; clipped to the
        /// background's <b>visible</b> cells, so windows, menus and bars always cover it. Drawn with straight alpha.
        /// </summary>
        private void Logo(in SemanticNode node)
        {
            if (T.Logo is not { } logo || !TextOn) return;
            ReadOnlySpan<CellRect> visible = S.VisibleOf(node);
            if (visible.IsEmpty) return;
            PxRect area = Px(node.Bounds);
            area = new PxRect(area.X0 + Cw, area.Y0 + Ch, area.X1 - Cw, area.Y1 - Ch);
            if (area.Width < 4f || area.Height < 4f) return;
            StyledThemeImage img = logo.Image;
            float scale = Math.Min(D, Math.Min(logo.MaxWidthCells * Cw / (float)img.Width, logo.MaxHeightCells * Ch / (float)img.Height));
            scale = Math.Min(scale, Math.Min(area.Width / img.Width, area.Height / img.Height));
            float w = MathF.Round(img.Width * scale), h = MathF.Round(img.Height * scale);
            if (w < 1f || h < 1f) return;
            float x = logo.Placement switch
            {
                StyledLogoPlacement.BottomLeft or StyledLogoPlacement.TopLeft => area.X0,
                StyledLogoPlacement.Center => MathF.Round((area.X0 + area.X1 - w) * 0.5f),
                _ => area.X1 - w,
            };
            float y = logo.Placement switch
            {
                StyledLogoPlacement.TopLeft or StyledLogoPlacement.TopRight => area.Y0,
                StyledLogoPlacement.Center => MathF.Round((area.Y0 + area.Y1 - h) * 0.5f),
                _ => area.Y1 - h,
            };
            uint color = 0xFFFFFF00 | (uint)Math.Clamp((int)MathF.Round(logo.Opacity * 255f), 0, 255);
            foreach (CellRect v in visible)
            {
                PxRect clip = Px(v);
                B.AddImage(new StyledTextQuad
                {
                    X0 = x, Y0 = y, X1 = x + w, Y1 = y + h, U0 = 0f, V0 = 0f, U1 = 1f, V1 = 1f,
                    ClipX0 = clip.X0, ClipY0 = clip.Y0, ClipX1 = clip.X1, ClipY1 = clip.Y1, Color = color,
                });
            }
        }

        // ── Text runs ────────────────────────────────────────────────────────

        private enum Align { Left, Center, Right }

        /// <summary>
        /// Vertical placement of a window caption: centred by the line box or the cap height, nudged by the
        /// theme's offset, and clamped so the raster never leaves the title row.
        /// </summary>
        private readonly record struct TitlePlacement(float RowTop, float RowBottom, StyledTitleCentering Centering, float Offset);

        /// <summary>
        /// Draws one text run; returns the device-pixel x range of the drawn run ((0, 0) when nothing was drawn).
        /// The caller gives the hotkey run's emphasis colour for the run's state (<paramref name="hotkeyColor"/>,
        /// 0 = none); the theme's one <see cref="StyledHotkeyEmphasis"/> policy decides how it shows (tint, underline, both).
        /// </summary>
        private (float X0, float X1) Text(ReadOnlySpan<CellRect> visible, string text, StyledFontWeight weight, float x0, float width,
            float boxTop, float boxHeight, Align align, uint color, int hotkeyOffset, int hotkeyLength, uint hotkeyColor,
            TitlePlacement? title = null)
        {
            StyledHotkeyEmphasis emphasis = Deco.HotkeyEmphasis;
            bool underline = hotkeyOffset >= 0 && emphasis != StyledHotkeyEmphasis.Color;
            uint lineColor = emphasis == StyledHotkeyEmphasis.ColorAndUnderline && hotkeyColor != 0 ? hotkeyColor : color;
            if (emphasis == StyledHotkeyEmphasis.Underline) hotkeyColor = 0;
            IStyledTextLayout? layout = In.Text;
            if (layout == null || visible.IsEmpty || width < 1f) return default;
            int maxWidth = (int)MathF.Floor(width);
            if (!layout.TryGet(text, weight, maxWidth, hotkeyOffset, hotkeyLength, out StyledTextSlot slot))
            {
                B.TextAtlasFull = true;
                B.DroppedTextRuns++;
                return default;
            }
            if (slot.Empty) return default;
            float left = align switch
            {
                Align.Center => x0 + (width - slot.Width) * 0.5f,
                Align.Right => x0 + width - slot.Width,
                _ => x0,
            };
            float dx = MathF.Round(left);
            float dy = MathF.Round(boxTop + (boxHeight - slot.Height) * 0.5f);
            if (title is { } tp)
            {
                float y = boxTop + (boxHeight - slot.Height) * 0.5f;
                if (tp.Centering == StyledTitleCentering.Ink)
                {
                    // The cap height's centre on the band's centre (the face's ascent/descent padding does not matter).
                    StyledTextMetrics m = layout.TextMetrics;
                    int capTop = weight == StyledFontWeight.Title ? m.TitleCapTop : m.CapTop;
                    y = boxTop + boxHeight * 0.5f - (capTop + slot.Baseline) * 0.5f;
                }
                dy = MathF.Round(y + tp.Offset);
                if (slot.Height <= tp.RowBottom - tp.RowTop) dy = Math.Clamp(dy, tp.RowTop, tp.RowBottom - slot.Height);
            }
            float uPerPx = slot.Width > 0 ? (slot.U1 - slot.U0) / slot.Width : 0f;

            // Split the run where the tint changes: colour spans untinted, the hotkey run in its colour.
            Span<int> cuts = stackalloc int[4 + 2 * Math.Min(slot.ColorSpans.Length, 8)];
            int nc = 0;
            cuts[nc++] = 0;
            cuts[nc++] = slot.Width;
            bool hotkeyTint = hotkeyColor != 0 && slot.HotkeyX0 >= 0;
            if (hotkeyTint) { cuts[nc++] = slot.HotkeyX0; cuts[nc++] = slot.HotkeyX1; }
            for (int i = 0; i < slot.ColorSpans.Length && i < 8; i++) { cuts[nc++] = slot.ColorSpans[i].X0; cuts[nc++] = slot.ColorSpans[i].X1; }
            cuts[..nc].Sort();
            for (int i = 0; i + 1 < nc; i++)
            {
                int a = cuts[i], b = cuts[i + 1];
                if (b <= a) continue;
                uint tint = color;
                if (hotkeyTint && a >= slot.HotkeyX0 && b <= slot.HotkeyX1) tint = hotkeyColor;
                foreach (StyledColorSpan span in slot.ColorSpans) if (a >= span.X0 && b <= span.X1) tint = 0xFFFFFFFF;
                foreach (CellRect v in visible)
                {
                    PxRect clip = Px(v);
                    B.AddText(new StyledTextQuad
                    {
                        X0 = dx + a, Y0 = dy, X1 = dx + b, Y1 = dy + slot.Height,
                        U0 = slot.U0 + a * uPerPx, V0 = slot.V0, U1 = slot.U0 + b * uPerPx, V1 = slot.V1,
                        ClipX0 = clip.X0, ClipY0 = clip.Y0, ClipX1 = clip.X1, ClipY1 = clip.Y1,
                        Color = tint,
                    });
                }
            }
            if (underline && slot.HotkeyX0 >= 0 && slot.HotkeyX1 > slot.HotkeyX0)
            {
                float thickness = Math.Max(1f, MathF.Round(D));
                float y = dy + Math.Min(slot.Height - thickness, slot.Baseline + Math.Max(1f, MathF.Round(1.5f * D)));
                var line = new PxRect(dx + slot.HotkeyX0, y, dx + slot.HotkeyX1, y + thickness);
                foreach (CellRect v in visible) B.AddOverlay(Rect(line, Px(v), lineColor));
            }
            return (dx, dx + slot.Width);
        }

        // ── Retro primitives (generic: selected by decoration enums, never by theme id) ──────────────

        /// <summary>A scroll/submenu arrow: a chevron or a stepped filled triangle.</summary>
        private void Arrow(PxRect box, PxRect clip, StyledChevron dir, float stroke, uint color)
        {
            if (Deco.Arrows == StyledArrowStyle.Triangle) Triangle(box, clip, dir, color);
            else B.AddOverlay(Chevron(box, clip, dir, stroke, color));
        }

        /// <summary>
        /// A filled triangle stepped on whole device-pixel units (<see cref="Dp"/>): an odd base and one unit less per
        /// side per row, centred in <paramref name="box"/>. Overlay rectangles only (at most a handful per arrow).
        /// </summary>
        private void Triangle(PxRect box, PxRect clip, StyledChevron dir, uint color)
        {
            float u = Dp;
            bool horizontal = dir is StyledChevron.Left or StyledChevron.Right;
            int along = (int)MathF.Floor((horizontal ? box.Height : box.Width) / u);   // base length in units
            int across = (int)MathF.Floor((horizontal ? box.Width : box.Height) / u);  // available rows
            int n = Math.Min(along, 2 * across - 1);
            if (n % 2 == 0) n--;
            if (n < 3) n = Math.Min(3, Math.Max(1, along));
            int rows = (n + 1) / 2;
            float cx = MathF.Round((box.X0 + box.X1) * 0.5f), cy = MathF.Round((box.Y0 + box.Y1) * 0.5f);
            float baseStart = MathF.Round((horizontal ? cy : cx) - n * u * 0.5f);
            float rowStart = MathF.Round((horizontal ? cx : cy) - rows * u * 0.5f);
            for (int k = 0; k < rows; k++)
            {
                // k = 0 is the tip row; the base is the last row.
                int len = 2 * k + 1;
                int row = dir is StyledChevron.Up or StyledChevron.Left ? k : rows - 1 - k;
                float a0 = baseStart + (rows - 1 - k) * u, a1 = a0 + len * u;
                float b0 = rowStart + row * u, b1 = b0 + u;
                B.AddOverlay(Rect(horizontal ? new PxRect(b0, a0, b1, a1) : new PxRect(a0, b0, a1, b1), clip, color));
            }
        }

        /// <summary>Lines inside <paramref name="r"/>: top and left in <paramref name="tl"/>, bottom and right in <paramref name="br"/>.</summary>
        private void Edges(PxRect r, PxRect clip, uint tl, uint br, float t, bool overlay)
        {
            if (r.Width <= 2 * t || r.Height <= 2 * t) return;
            StyledShapeInstance top = Rect(r with { Y1 = r.Y0 + t }, clip, tl), left = Rect(r with { X1 = r.X0 + t }, clip, tl);
            StyledShapeInstance bottom = Rect(r with { Y0 = r.Y1 - t }, clip, br), right = Rect(r with { X0 = r.X1 - t }, clip, br);
            if (overlay) { B.AddOverlay(top); B.AddOverlay(left); B.AddOverlay(bottom); B.AddOverlay(right); }
            else { B.AddUnderlay(top); B.AddUnderlay(left); B.AddUnderlay(bottom); B.AddUnderlay(right); }
        }

        /// <summary>One-unit raised (or sunken) 3D edges inside a box's border.</summary>
        private void BevelEdges(PxRect box, PxRect clip, bool raised, bool overlay)
        {
            var inner = new PxRect(box.X0 + Bw, box.Y0 + Bw, box.X1 - Bw, box.Y1 - Bw);
            Edges(inner, clip, raised ? T.BevelLight : T.BevelDark, raised ? T.BevelDark : T.BevelLight, Dp, overlay);
        }

        /// <summary>
        /// A sunken field edge (<see cref="StyledFieldStyle.Sunken"/>): outer <c>bevelDark</c>/<c>bevelLight</c>, inner
        /// <c>fieldBorder</c>/<c>panel</c>; focused: the inner line in the accent all round (the keyboard indicator).
        /// </summary>
        private void Sunken(PxRect box, PxRect clip, bool focused)
        {
            Edges(box, clip, T.BevelDark, T.BevelLight, Dp, overlay: false);
            var inner = new PxRect(box.X0 + Dp, box.Y0 + Dp, box.X1 - Dp, box.Y1 - Dp);
            if (focused) B.AddUnderlay(Rounded(inner, clip, 0f, Dp, 0, T.Accent));
            else Edges(inner, clip, T.FieldBorder, T.Panel, Dp, overlay: false);
        }

        /// <summary>A one-unit dotted rectangle (overlay), four pattern strips anchored to device pixels.</summary>
        private void Dotted(PxRect r, PxRect clip, uint color)
        {
            float t = Dp;
            if (r.Width <= 2 * t || r.Height <= 2 * t) return;
            B.AddOverlay(Pattern(r with { Y1 = r.Y0 + t }, clip, StyledPattern.Checker, t, 0, color));
            B.AddOverlay(Pattern(r with { Y0 = r.Y1 - t }, clip, StyledPattern.Checker, t, 0, color));
            B.AddOverlay(Pattern(new PxRect(r.X0, r.Y0 + t, r.X0 + t, r.Y1 - t), clip, StyledPattern.Checker, t, 0, color));
            B.AddOverlay(Pattern(new PxRect(r.X1 - t, r.Y0 + t, r.X1, r.Y1 - t), clip, StyledPattern.Checker, t, 0, color));
        }

        /// <summary>
        /// <see cref="StyledScrollBarStyle.Boxed"/>: the bar's cells outlined over the track colour; each arrow cell and
        /// the thumb a box in the theme's button style (bevel edges when buttons are bevelled), arrows as glyphs.
        /// </summary>
        private void BoxedScrollBar(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, PxRect pc, bool vertical, bool enabled)
        {
            // Seated bar: a bar docked in its window's frame edge (DockedBars) puts its outer border on the
            // frame's inner line (the border of a hairline frame, the inner line of a sizing frame, which keeps its band)
            // and, when it starts right below the title row, its top border on the title separator: one shared stroke,
            // no seam. That one-unit stroke lies in the frame's own title row (a non-interactive extension, underlay: a
            // higher window still paints over it); arrows, thumb and their hit cells are unchanged.
            // The theme's per-axis thickness narrows the bar to a strip of its cells: a docked bar keeps its
            // outer border on the frame's inner line, a free bar its leading edge (next to the list it scrolls).
            Seat seat = SeatOf(node.Parent, node.Bounds, vertical);
            bool alignEnd = DockedOnEdge(node, vertical), thin = G.HasBarThickness(vertical);
            PxRect clip = seat.ExtendUp > 0f && pc.Y0 == seat.Top ? pc with { Y0 = pc.Y0 - seat.ExtendUp } : pc;
            B.AddUnderlay(Rounded(G.BarStrip(seat.Apply(Px(node.Bounds)), vertical, alignEnd), clip, 0f, Bw, T.Track, T.PanelBorder));
            bool bevel = Deco.Buttons == StyledButtonStyle.Bevel;
            float across = vertical ? G.VerticalBarThickness : G.HorizontalBarThickness;
            foreach (ref readonly SemanticPart part in parts)
            {
                PxRect cell = G.BarStrip(seat.Apply(Px(part.Bounds)), vertical, alignEnd);
                ReadOnlySpan<CellRect> visible = S.VisibleOf(part);
                bool hover = enabled && Hovered(visible);
                switch (part.Role)
                {
                    case SemanticRole.ScrollThumb:
                        B.AddUnderlay(Rounded(cell, clip, 0f, Bw, hover ? T.ThumbHover : enabled ? T.Thumb : T.Track, T.ButtonBorder));
                        if (bevel && enabled) BevelEdges(cell, clip, raised: true, overlay: false);
                        break;
                    case SemanticRole.ScrollArrowBack:
                    case SemanticRole.ScrollArrowForward:
                    {
                        B.AddUnderlay(Rounded(cell, clip, 0f, Bw, hover ? T.ButtonHover : T.Button, T.ButtonBorder));
                        if (bevel && enabled) BevelEdges(cell, clip, raised: true, overlay: false);
                        cell = cell with { Y0 = Math.Max(cell.Y0, part.Bounds.Y * Ch) };   // the glyph centres in its own cells
                        bool back = part.Role == SemanticRole.ScrollArrowBack;
                        StyledChevron dir = vertical ? back ? StyledChevron.Up : StyledChevron.Down
                            : back ? StyledChevron.Left : StyledChevron.Right;
                        float side = (thin ? Math.Min(Math.Min(Cw, Ch), across) : Math.Min(Cw, Ch)) * 0.7f;
                        foreach (CellRect v in visible)
                            Arrow(Centered(cell, side, side), Px(v), dir, 1.4f * D, enabled ? T.Arrow : T.TextDisabled);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// How a boxed bar docked in its window's frame is seated (<see cref="Seat.None"/> for any other bar):
        /// the outer edge moves in to the frame's inner line, and a vertical bar starting below the title row reaches up
        /// over the title separator.
        /// </summary>
        private readonly record struct Seat(float MaxX1, float MaxY1, float Top, float ExtendUp)
        {
            public static readonly Seat None = new(float.MaxValue, float.MaxValue, float.NaN, 0f);

            public PxRect Apply(PxRect r) => new(r.X0, ExtendUp > 0f && r.Y0 == Top ? r.Y0 - ExtendUp : r.Y0,
                Math.Min(r.X1, MaxX1), Math.Min(r.Y1, MaxY1));
        }

        private Seat SeatOf(int w, CellRect b, bool vertical)
        {
            if ((uint)w >= (uint)S.Nodes.Length) return Seat.None;
            Docked docked = DockedBars(w);
            ref readonly SemanticNode win = ref S.Nodes[w];
            CellRect wb = win.Bounds;
            bool onRight = vertical && docked.Right && b.X == wb.Right - 1;
            bool onBottom = !vertical && docked.Bottom && b.Y == wb.Bottom - 1;
            if (!onRight && !onBottom) return Seat.None;
            float inward = FrameInset(Panel(wb, docked)) - Bw;
            if (onBottom) return new Seat(float.MaxValue, wb.Bottom * Ch - inward, float.NaN, 0f);
            // Up over the title separator only where the window's painter clip lets the frame row show there.
            float top = b.Y * Ch, up = b.Y == wb.Y + 1 ? TitleSeparatorWidth : 0f;
            if (up > 0f && Px(In.PainterClips[w]).Y0 > top - up) up = 0f;
            return new Seat(wb.Right * Cw - inward, float.MaxValue, top, up);
        }

        /// <summary>
        /// The surface under a docked bar stops at the frame's inside (border, and a sizing frame's band and
        /// inner line), so the seated frame lines stay visible over a shown bar exactly as over its empty slot: the
        /// window's exterior does not change when the bar is shown or hidden. Any other bar: its painter clip.
        /// </summary>
        private PxRect DockedBarSurface(in SemanticNode bar, PxRect pc)
        {
            bool vertical = (bar.State & SemanticState.Vertical) != 0;
            if (!DockedOnEdge(bar, vertical)) return pc;
            CellRect wb = S.Nodes[bar.Parent].Bounds;
            float inset = FrameInset(Panel(wb, DockedBars(bar.Parent)));
            return vertical ? pc with { X1 = Math.Min(pc.X1, wb.Right * Cw - inset) } : pc with { Y1 = Math.Min(pc.Y1, wb.Bottom * Ch - inset) };
        }

        /// <summary>Whether a bar node lies in its window's docked right column / bottom row.</summary>
        private bool DockedOnEdge(in SemanticNode bar, bool vertical)
        {
            int w = bar.Parent;
            if ((uint)w >= (uint)S.Nodes.Length) return false;
            Docked docked = DockedBars(w);
            CellRect wb = S.Nodes[w].Bounds, b = bar.Bounds;
            return vertical ? docked.Right && b.X == wb.Right - 1 : docked.Bottom && b.Y == wb.Bottom - 1;
        }

        /// <summary>
        /// On the frame (drawn before the window's other children): for every scroll-bar slot of the window whose
        /// bar is hidden, the empty channel — boxed bars: the channel's border on the seated frame geometry, so the frame
        /// keeps its lines while only the bar's interior (arrows, thumb, track) disappears; flat bars: the frame surface,
        /// nothing to draw. With slots on both edges (boxed), the corner patch below the vertical bar: in the grow-corner
        /// cells only, never over an arrow, thumb or track.
        /// </summary>
        private void ScrollBarSlots(in SemanticNode frame, PxRect pc)
        {
            if (Deco.ScrollBars != StyledScrollBarStyle.Boxed) return;
            int w = frame.Parent;
            if ((uint)w >= (uint)S.Nodes.Length) return;
            ref readonly SemanticNode win = ref S.Nodes[w];
            Docked docked = DockedBars(w);
            if (!docked.Right && !docked.Bottom) return;
            CellRect wb = win.Bounds;
            foreach (ref readonly SemanticPart slot in S.PartsOf(win))
            {
                if (slot.Role != SemanticRole.ScrollBarSlot) continue;
                bool vertical = (slot.State & SemanticState.Vertical) != 0;
                if (HasShownBar(w, slot.Bounds)) continue;
                Seat seat = SeatOf(w, slot.Bounds, vertical);
                // The frame's painter clip covers the title row, so the seat's stroke over the separator is inside it.
                B.AddUnderlay(Rounded(G.BarStrip(seat.Apply(Px(slot.Bounds)), vertical, alignEnd: true), pc, 0f, Bw, T.Panel, T.PanelBorder));
            }
            if (!docked.Right || !docked.Bottom) return;
            // Corner patch: the vertical channel's column, the whole bottom row (one shared top stroke with the bar above).
            float inward = FrameInset(Panel(wb, docked)) - Bw;
            float x1 = wb.Right * Cw - inward, y1 = wb.Bottom * Ch - inward;
            var column = new PxRect((wb.Right - 1) * Cw, (wb.Bottom - 1) * Ch - Bw, x1, y1);
            B.AddUnderlay(Rounded(G.BarStrip(column, vertical: true, alignEnd: true), pc, 0f, Bw, T.Panel, T.PanelBorder));
        }

        // A shown bar node of window `w` exactly on `bounds` (then it draws itself).
        private bool HasShownBar(int w, CellRect bounds)
        {
            ReadOnlySpan<SemanticNode> nodes = S.Nodes;
            for (int i = w + 1; i < nodes.Length; i++)
            {
                ref readonly SemanticNode c = ref nodes[i];
                if (c.Depth <= nodes[w].Depth) break;
                if (c.Parent == w && c.Role == SemanticRole.ScrollBar && c.Bounds == bounds) return true;
            }
            return false;
        }

        // ── Glyph colours of GlyphOnly cells ─────────────────────────────────

        private void GlyphColor(ReadOnlySpan<CellRect> rects, uint color)
        {
            foreach (CellRect r in rects) GlyphColorRect(r, color);
        }

        private void GlyphColorRect(CellRect r, uint color)
        {
            int cols = S.Columns;
            CellRect c = r.Intersect(new CellRect(0, 0, cols, S.Rows));
            for (int y = c.Y; y < c.Bottom; y++) In.GlyphColors.AsSpan(y * cols + c.X, c.Width).Fill(color);
        }
    }

    // ── Surfaces ─────────────────────────────────────────────────────────────

    private static bool NeedsSurface(in SemanticNode node, ReadOnlySpan<SemanticPart> parts, bool textOn)
    {
        if (CellTreatmentMask.StyledPolicy(node.Role, node.Treatment, textOn) != CellTreatmentMask.Keep) return true;
        foreach (ref readonly SemanticPart p in parts)
            if (CellTreatmentMask.StyledPolicy(p.Role, p.Treatment, textOn) != CellTreatmentMask.Keep) return true;
        return false;
    }

    /// <summary>The text colour of a surface that an application describes.</summary>
    internal static uint TextOf(SemanticRole role, StyledTheme theme) => role switch
    {
        SemanticRole.CustomList => theme.ListText,
        SemanticRole.CustomPanel => theme.Text,
        _ => theme.FieldText,
    };

    /// <summary>
    /// The colour a node's suppressed cells get: its container's surface; null for window frames and menu boxes, which
    /// are transparent outside their rounded panels (painter order shows what lies below).
    /// </summary>
    internal static uint? SurfaceOf(SemanticSnapshot s, int index, StyledTheme theme)
    {
        ReadOnlySpan<SemanticNode> nodes = s.Nodes;
        switch (nodes[index].Role)
        {
            case SemanticRole.Frame: case SemanticRole.Menu: return null;
            case SemanticRole.Background: return theme.Desktop;
        }
        for (int i = index; i >= 0 && i < nodes.Length; i = nodes[i].Parent)
        {
            switch (nodes[i].Role)
            {
                // Inside a popup window (combo dropdown) the surface is the list's, like its panel.
                case SemanticRole.Window: case SemanticRole.Dialog:
                    return (nodes[i].State & SemanticState.Popup) != 0 ? theme.List : theme.Panel;
                case SemanticRole.Menu: return theme.Menu;
                case SemanticRole.MenuBar: return theme.MenuBar;
                case SemanticRole.StatusLine: return theme.StatusBar;
                case SemanticRole.CustomPanel: return theme.Panel;
                case SemanticRole.CustomList: return theme.List;
                case SemanticRole.CustomDocument: return theme.Field;
            }
            if (nodes[i].Parent == i) break;
        }
        return theme.Desktop;
    }

    // ── Geometry helpers ─────────────────────────────────────────────────────

    internal readonly record struct PxRect(float X0, float Y0, float X1, float Y1)
    {
        public float Width => X1 - X0;
        public float Height => Y1 - Y0;
    }

    internal static PxRect Px(CellRect r, int cw, int ch) => new(r.X * cw, r.Y * ch, r.Right * cw, r.Bottom * ch);

    internal static PxRect Centered(PxRect r, float w, float h)
    {
        float cx = (r.X0 + r.X1) * 0.5f, cy = (r.Y0 + r.Y1) * 0.5f;
        return new PxRect(cx - w * 0.5f, cy - h * 0.5f, cx + w * 0.5f, cy + h * 0.5f);
    }

    /// <summary>The part of <paramref name="r"/> inside <paramref name="area"/> (empty, never inverted).</summary>
    internal static PxRect Within(PxRect r, PxRect area)
    {
        float x0 = Math.Clamp(r.X0, area.X0, Math.Max(area.X0, area.X1)), y0 = Math.Clamp(r.Y0, area.Y0, Math.Max(area.Y0, area.Y1));
        return new PxRect(x0, y0, Math.Max(x0, Math.Min(r.X1, area.X1)), Math.Max(y0, Math.Min(r.Y1, area.Y1)));
    }

    /// <summary>The rectangle with its edges on whole device pixels (crisp 1-pixel lines and bevels).</summary>
    internal static PxRect Snap(PxRect r) => new(MathF.Round(r.X0), MathF.Round(r.Y0), MathF.Round(r.X1), MathF.Round(r.Y1));

    /// <summary>Kind 5: <paramref name="fill"/> with pattern dots of <paramref name="dot"/> device pixels in <paramref name="ink"/>.</summary>
    internal static StyledShapeInstance Pattern(PxRect shape, PxRect clip, StyledPattern pattern, float dot, uint fill, uint ink) =>
        Make(shape, clip, (float)pattern, dot, 0f, StyledShapeKind.Pattern, fill, ink);

    internal static StyledShapeInstance Rect(PxRect shape, PxRect clip, uint fill) =>
        Make(shape, clip, 0f, 0f, 0f, StyledShapeKind.RoundedRect, fill, 0);

    internal static StyledShapeInstance Rounded(PxRect shape, PxRect clip, float radius, float border, uint fill, uint stroke) =>
        Make(shape, clip, radius, border, 0f, StyledShapeKind.RoundedRect, fill, stroke);

    internal static StyledShapeInstance Shadow(PxRect shape, PxRect clip, float radius, float soft, uint fill) =>
        Make(shape, clip, radius, 0f, soft, StyledShapeKind.Shadow, fill, 0);

    internal static StyledShapeInstance Cross(PxRect shape, PxRect clip, float stroke, uint fill) =>
        Make(shape, clip, 0f, stroke, 0f, StyledShapeKind.Cross, fill, 0);

    internal static StyledShapeInstance Check(PxRect shape, PxRect clip, float stroke, uint fill) =>
        Make(shape, clip, 0f, stroke, 0f, StyledShapeKind.Check, fill, 0);

    internal static StyledShapeInstance Chevron(PxRect shape, PxRect clip, StyledChevron direction, float stroke, uint fill) =>
        Make(shape, clip, (float)direction, stroke, 0f, StyledShapeKind.Chevron, fill, 0);

    private static StyledShapeInstance Make(PxRect shape, PxRect clip, float radius, float border, float soft,
        StyledShapeKind kind, uint fill, uint stroke) => new()
    {
        X0 = shape.X0, Y0 = shape.Y0, X1 = shape.X1, Y1 = shape.Y1,
        // Clips are cell rectangles in device pixels: integers by construction (cell sizes are integers).
        ClipX0 = MathF.Floor(clip.X0), ClipY0 = MathF.Floor(clip.Y0), ClipX1 = MathF.Ceiling(clip.X1), ClipY1 = MathF.Ceiling(clip.Y1),
        Radius = radius, Border = border, Soft = soft, Kind = (float)kind,
        FillR = (byte)(fill >> 24), FillG = (byte)(fill >> 16), FillB = (byte)(fill >> 8), FillA = (byte)fill,
        StrokeR = (byte)(stroke >> 24), StrokeG = (byte)(stroke >> 16), StrokeB = (byte)(stroke >> 8), StrokeA = (byte)stroke,
    };
}
