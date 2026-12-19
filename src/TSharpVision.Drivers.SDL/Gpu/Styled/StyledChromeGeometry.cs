using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// The window-chrome geometry shared by the styled projection (render thread, what is drawn) and the styled
/// pointer hit map (UI thread, what is clicked): window panel, frame inset, title band, close / zoom boxes and scroll-bar
/// thickness, all from one immutable snapshot, one theme and one cell size. Because both sides call these functions with
/// the same inputs, the drawn gadget and its clickable region cannot diverge. Pure, allocation-free.
/// </summary>
internal readonly struct StyledChromeGeometry
{
    private readonly StyledTheme _t;
    public readonly int Cw, Ch;
    public readonly float D;

    public StyledChromeGeometry(StyledTheme theme, int cellWidth, int cellHeight, float density)
    {
        _t = theme;
        Cw = cellWidth;
        Ch = cellHeight;
        D = Math.Max(1f, density);
    }

    private StyledDecoration Deco => _t.Decoration;
    private StyledMetrics M => _t.Metrics;
    public float Bw => M.BorderWidth * D;
    public float Dp => Math.Max(1f, MathF.Round(D));
    public bool FullRow => Deco.TitleBar == StyledTitleBarStyle.FullRow;

    public PxRect Px(CellRect r) => new(r.X * Cw, r.Y * Ch, r.Right * Cw, r.Bottom * Ch);

    /// <summary>
    /// Which frame edges of window <paramref name="window"/> hold a scroll-bar slot (a docked bar, shown or
    /// hidden), from the window node's stable <see cref="SemanticState.DockedRight"/> / <see cref="SemanticState.DockedBottom"/>.
    /// </summary>
    public static (bool Right, bool Bottom) Docked(SemanticSnapshot s, int window)
    {
        ReadOnlySpan<SemanticNode> nodes = s.Nodes;
        if ((uint)window >= (uint)nodes.Length) return default;
        ref readonly SemanticNode w = ref nodes[window];
        if (w.Role is not (SemanticRole.Window or SemanticRole.Dialog)) return default;
        return ((w.State & SemanticState.DockedRight) != 0, (w.State & SemanticState.DockedBottom) != 0);
    }

    /// <summary>
    /// The window panel: the frame line runs through the middle of its edge cells; on an edge with a scroll-bar slot it
    /// runs along the cells' outer edge (also while the bar is hidden).
    /// </summary>
    public PxRect Panel(CellRect bounds, bool dockedRight, bool dockedBottom) =>
        new(bounds.X * Cw + Cw * 0.5f, bounds.Y * Ch + (FullRow ? 0f : Ch * 0.2f),
            dockedRight ? bounds.Right * Cw : bounds.Right * Cw - Cw * 0.5f,
            dockedBottom ? bounds.Bottom * Ch : bounds.Bottom * Ch - Ch * 0.5f);

    /// <summary>Distance from the panel's outer edge to the inside of the frame (sizing frames: border, band and inner line).</summary>
    public float FrameInset(PxRect panel)
    {
        if (Deco.WindowFrame != StyledWindowFrameStyle.Sizing) return Bw;
        float band = Dp;
        float w = panel.Width - 2f * (Bw + band), h = panel.Height - 2f * (Bw + band);
        return w > 2f * Dp && h > 2f * Dp ? Bw + band + Dp : Bw;
    }

    /// <summary>The vertical extent the title band, caption and window buttons share (inside the one title row).</summary>
    public (float Top, float Bottom) Band(PxRect panel, CellRect frameBounds, float frameInset)
    {
        float rowBottom = frameBounds.Y * Ch + Ch;
        return FullRow ? (Math.Min(panel.Y0 + frameInset, rowBottom - Dp), rowBottom - Dp) : (panel.Y0, rowBottom);
    }

    /// <summary>
    /// A close or zoom box (<paramref name="box"/>) and the rectangle its icon centres in (<paramref name="iconCell"/>).
    /// <c>center</c> and <c>edge</c> keep the pixels exactly (inside the part's cells); <c>frame</c>
    /// anchors the box to the frame's inner line, <c>windowCloseInset</c> / <c>windowZoomInset</c> inside it.
    /// </summary>
    public void WindowButtonBox(CellRect part, PxRect panel, float frameInset, float bandTop, float bandBottom, bool close,
        out PxRect box, out PxRect iconCell, out float side)
    {
        PxRect cell = Px(part) with { Y0 = bandTop, Y1 = bandBottom };
        StyledWindowButtonStyle style = Deco.WindowButtons;
        bool boxFillsBand = FullRow && style != StyledWindowButtonStyle.Round;
        side = boxFillsBand ? Math.Min(cell.Height, cell.Width) : Math.Min(cell.Height - 2f * D, Ch * 0.7f);
        box = boxFillsBand ? Snap(Centered(cell, side, side)) : Centered(cell, side, side);
        switch (Deco.WindowButtonPlacement)
        {
            case StyledWindowButtonPlacement.Edge:
            {
                float shift = close ? cell.X0 - box.X0 : cell.X1 - box.X1;
                box = box with { X0 = box.X0 + shift, X1 = box.X1 + shift };
                cell = box with { Y0 = cell.Y0, Y1 = cell.Y1 };
                break;
            }
            case StyledWindowButtonPlacement.Frame:
            {
                float target = close ? panel.X0 + frameInset + M.WindowCloseInset * D : panel.X1 - frameInset - M.WindowZoomInset * D;
                if (boxFillsBand) target = MathF.Round(target);
                float shift = close ? target - box.X0 : target - box.X1;
                box = box with { X0 = box.X0 + shift, X1 = box.X1 + shift };
                cell = box with { Y0 = cell.Y0, Y1 = cell.Y1 };
                break;
            }
        }
        iconCell = cell;
    }

    /// <summary>
    /// The cells a <c>frame</c>-placed gadget box may be drawn (and clicked) in: its part's row, three cells either side of
    /// the part (the box is about two cells wide and starts at most 2.5 cells from the part); always intersected with the
    /// frame's own visible cells.
    /// </summary>
    public static CellRect GadgetReach(CellRect part) => new(part.X - 3, part.Y, part.Width + 6, 1);

    /// <summary>The gadget box of a close or zoom part of frame node <paramref name="frame"/> (shared projection / hit map).</summary>
    public PxRect WindowButtonBox(SemanticSnapshot s, int frame, CellRect part, bool close)
    {
        ref readonly SemanticNode f = ref s.Nodes[frame];
        (bool right, bool bottom) = Docked(s, f.Parent);
        PxRect panel = Panel(f.Bounds, right, bottom);
        float inset = FrameInset(panel);
        (float top, float bot) = Band(panel, f.Bounds, inset);
        WindowButtonBox(part, panel, inset, top, bot, close, out PxRect box, out _, out _);
        return box;
    }

    /// <summary>True for the roles drawn as window title gadgets (close, minimize, zoom).</summary>
    public static bool IsGadget(SemanticRole role) =>
        role is SemanticRole.CloseButton or SemanticRole.ZoomButton or SemanticRole.MinimizeButton;

    /// <summary>Placements whose drawn box may leave the part's cells (the styled pointer router makes it act).</summary>
    public bool RoutesGadgets => Deco.WindowButtonPlacement is StyledWindowButtonPlacement.Frame or StyledWindowButtonPlacement.Left;

    /// <summary>
    /// The drawn box, the icon rectangle, the box side and the clickable box of title gadget
    /// <paramref name="part"/> (close, minimize or zoom) among <paramref name="frameParts"/>, the one function the
    /// projection draws and the hit map clicks with. Close and zoom are <see cref="WindowButtonBox(CellRect, PxRect, float, float, float, bool, out PxRect, out PxRect, out float)"/>
    /// unchanged except with <c>left</c> placement. Minimize: in its own cells like zoom (<c>center</c> / <c>edge</c>);
    /// with <c>frame</c> directly left of the drawn zoom box (touching for bevel boxes) or in the zoom box's place without
    /// zoom; with <c>left</c> in the middle of the three fixed traffic-light slots (close, minimize, zoom). Returns false,
    /// with empty boxes, when a <c>left</c> slot does not fit inside the frame (never drawn, never clicked).
    /// </summary>
    public bool GadgetBox(ReadOnlySpan<SemanticPart> frameParts, in SemanticPart part, PxRect panel, float frameInset,
        float bandTop, float bandBottom, out PxRect box, out PxRect iconCell, out float side, out PxRect hit)
    {
        if (Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Left)
            return LeftSlot(part.Role == SemanticRole.CloseButton ? 0 : part.Role == SemanticRole.MinimizeButton ? 1 : 2,
                panel, frameInset, bandTop, bandBottom, out box, out iconCell, out side, out hit);
        if (part.Role != SemanticRole.MinimizeButton)
        {
            WindowButtonBox(part.Bounds, panel, frameInset, bandTop, bandBottom, part.Role == SemanticRole.CloseButton,
                out box, out iconCell, out side);
            hit = box;
            return true;
        }
        // Minimize: sized like zoom in its own cells; `edge` keeps it flush with the frame side of its cells as zoom.
        WindowButtonBox(part.Bounds, panel, frameInset, bandTop, bandBottom, close: false, out box, out iconCell, out side);
        if (Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Frame)
        {
            float target = panel.X1 - frameInset - M.WindowZoomInset * D;
            foreach (ref readonly SemanticPart z in frameParts)
            {
                if (z.Role != SemanticRole.ZoomButton) continue;
                WindowButtonBox(z.Bounds, panel, frameInset, bandTop, bandBottom, close: false, out PxRect zoomBox, out _, out _);
                target = zoomBox.X0 - (Deco.WindowButtons == StyledWindowButtonStyle.Bevel ? 0f : 2f * D);
                break;
            }
            bool boxFillsBand = FullRow && Deco.WindowButtons != StyledWindowButtonStyle.Round;
            if (boxFillsBand) target = MathF.Round(target);
            float shift = target - box.X1;
            box = box with { X0 = box.X0 + shift, X1 = box.X1 + shift };
            iconCell = box with { Y0 = iconCell.Y0, Y1 = iconCell.Y1 };
        }
        hit = box;
        return true;
    }

    /// <summary>A <c>left</c> (traffic-light) slot: a circle's bounding box and its clickable box.</summary>
    private bool LeftSlot(int slot, PxRect panel, float frameInset, float bandTop, float bandBottom,
        out PxRect box, out PxRect iconCell, out float side, out PxRect hit)
    {
        float band = bandBottom - bandTop;
        side = MathF.Round(Math.Clamp(band * 0.52f, 8f * D, 14f * D));
        float pitch = MathF.Round(side * 1.62f);
        float x0 = MathF.Round(panel.X0 + frameInset + M.WindowCloseInset * D) + slot * pitch;
        float y0 = MathF.Round(bandTop + (band - side) * 0.5f);
        box = new PxRect(x0, y0, x0 + side, y0 + side);
        iconCell = box;
        // A usable target: half the gap on each side and the band's height, never reaching a neighbour slot.
        float pad = MathF.Floor((pitch - side) * 0.5f);
        hit = new PxRect(box.X0 - pad, bandTop, box.X1 + pad, bandBottom);
        if (box.X1 > panel.X1 - frameInset - Cw * 0.5f)
        {
            box = iconCell = hit = default;
            return false;
        }
        return true;
    }

    /// <summary>The snapshot form of <see cref="GadgetBox(ReadOnlySpan{SemanticPart}, in SemanticPart, PxRect, float, float, float, out PxRect, out PxRect, out float, out PxRect)"/> for frame node <paramref name="frame"/>.</summary>
    public bool GadgetBox(SemanticSnapshot s, int frame, in SemanticPart part, out PxRect box, out PxRect hit)
    {
        ref readonly SemanticNode f = ref s.Nodes[frame];
        (bool right, bool bottom) = Docked(s, f.Parent);
        PxRect panel = Panel(f.Bounds, right, bottom);
        float inset = FrameInset(panel);
        (float top, float bot) = Band(panel, f.Bounds, inset);
        return GadgetBox(s.PartsOf(f), part, panel, inset, top, bot, out box, out _, out _, out hit);
    }

    /// <summary>
    /// The cells a routed gadget is drawn and clicked in: <see cref="GadgetReach(CellRect)"/> for <c>frame</c>
    /// (unchanged for close and zoom, whose boxes stay inside it) widened to the cells under the clickable box; for
    /// <c>left</c> exactly the cells under the clickable box.
    /// </summary>
    public CellRect Reach(CellRect part, PxRect hit)
    {
        CellRect reach = GadgetReach(part);
        if (hit.X1 <= hit.X0) return Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Left ? default : reach;
        int c0 = (int)MathF.Floor(hit.X0 / Cw), c1 = (int)MathF.Ceiling(hit.X1 / Cw);
        var cells = new CellRect(c0, part.Y, Math.Max(1, c1 - c0), 1);
        if (Deco.WindowButtonPlacement == StyledWindowButtonPlacement.Left) return cells;
        int x0 = Math.Min(reach.X, cells.X), x1 = Math.Max(reach.Right, cells.Right);
        return new CellRect(x0, part.Y, x1 - x0, 1);
    }

    /// <summary>The across size of a vertical bar's shapes: the theme thickness, at most one cell width.</summary>
    public float VerticalBarThickness => M.VerticalScrollBarThickness is float t ? Math.Min(t * D, Cw) : Cw;

    /// <summary>The across size of a horizontal bar's shapes: the theme thickness, at most one cell height.</summary>
    public float HorizontalBarThickness => M.HorizontalScrollBarThickness is float t ? Math.Min(t * D, Ch) : Ch;

    public bool HasBarThickness(bool vertical) =>
        (vertical ? M.VerticalScrollBarThickness : M.HorizontalScrollBarThickness) != null;

    /// <summary>
    /// The strip of a bar rectangle its shapes use: <paramref name="r"/> narrowed across to the axis thickness, kept on its
    /// outer side (<paramref name="alignEnd"/>: right / bottom, a bar docked in a frame) or its leading side (left / top,
    /// a free bar next to the view it scrolls). Unchanged when the theme sets no thickness.
    /// </summary>
    public PxRect BarStrip(PxRect r, bool vertical, bool alignEnd)
    {
        if (!HasBarThickness(vertical)) return r;
        if (vertical)
        {
            float t = Math.Min(VerticalBarThickness, r.Width);
            if (PixelAligned) t = MathF.Round(t);
            return alignEnd ? r with { X0 = r.X1 - t } : r with { X1 = r.X0 + t };
        }
        float h = Math.Min(HorizontalBarThickness, r.Height);
        if (PixelAligned) h = MathF.Round(h);
        return alignEnd ? r with { Y0 = r.Y1 - h } : r with { Y1 = r.Y0 + h };
    }

    // Boxed (pixel) bars keep whole device pixels.
    private bool PixelAligned => Deco.ScrollBars == StyledScrollBarStyle.Boxed;
}
