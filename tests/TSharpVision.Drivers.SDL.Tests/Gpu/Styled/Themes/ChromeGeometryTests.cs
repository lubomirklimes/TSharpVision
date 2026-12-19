using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2a window chrome, device-free, at density 1 and 2 over <see cref="ChromeScene"/>: seated edge scroll bars for
/// every visibility permutation, four-sided list frames, title gadgets inside their hit cells, long captions between the
/// gadgets, and the real scroll-bar / frame input on the same view tree (styling never takes part in input).
/// </summary>
[Collection("SDL initialization")]
public sealed class ChromeGeometryTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    internal static IEnumerable<StyledTheme> Themes()
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes"));
        foreach (string id in PackagedThemes.AllIds) yield return PackagedThemes.Get(id);
        yield return catalog.Find("acme-example")!.Theme!;
        yield return catalog.Find("win31-teal-example")!.Theme!;
    }

    private static readonly float[] Densities = [1f, 2f];

    private static CellRect Global(TView v) { TPoint o = v.Origin(); return new CellRect(o.x, o.y, v.size.x, v.size.y); }

    private static int NodeOf(SemanticSnapshot s, TView v, SemanticRole role)
    {
        CellRect b = Global(v);
        for (int i = 0; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Role == role && s.Nodes[i].Bounds == b) return i;
        return -1;
    }

    private static int FrameOf(SemanticSnapshot s, TWindow w)
    {
        int win = NodeOf(s, w, w is TDialog ? SemanticRole.Dialog : SemanticRole.Window);
        Assert.True(win >= 0, "window node");
        for (int i = win + 1; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Parent == win && s.Nodes[i].Role == SemanticRole.Frame) return i;
        throw new Xunit.Sdk.XunitException("no frame node");
    }

    private static uint Fill(in StyledShapeInstance i) => (uint)i.FillR << 24 | (uint)i.FillG << 16 | (uint)i.FillB << 8 | i.FillA;
    private static uint Stroke(in StyledShapeInstance i) => (uint)i.StrokeR << 24 | (uint)i.StrokeG << 16 | (uint)i.StrokeB << 8 | i.StrokeA;

    /// <summary>The window panel: the frame's bordered panel-coloured shape that starts half a cell inside the window's left edge.</summary>
    private static StyledShapeInstance PanelOf(StyledInstanceBatch b, StyledTheme t, CellRect w, int cw)
    {
        int ch = cw * CellH / CellW;
        foreach (StyledShapeInstance i in b.Underlay)
            if (i.Kind == (float)StyledShapeKind.RoundedRect && Fill(i) == t.Panel && Stroke(i) == t.PanelBorder
                && Math.Abs(i.X0 - (w.X * cw + cw * 0.5f)) < 0.01f && i.Border > 0
                && i.Y0 >= w.Y * ch - 0.01f && i.Y0 <= w.Y * ch + 0.25f * ch && i.Y1 > (w.Y + 1) * ch)
                return i;
        throw new Xunit.Sdk.XunitException("no panel");
    }

    [Fact]
    public void Docked_scroll_bars_seat_the_frame_edge_for_every_visibility_permutation_and_density()
    {
        using var scene = new ChromeScene().Populate();
        foreach (bool editorActive in new[] { true, false })
        {
            if (!editorActive) scene.ActivateThemes();
            SemanticSnapshot s = scene.Capture();
            // Expected docked edges: TV20e-2b: the editor keeps both slots while inactive (its bars are hidden, not in
            // the snapshot, but the window's scroll-bar slots are), so its frame does not move. Notes: vertical only;
            // Log: horizontal only; the dialog has none of its own.
            var windows = new (TWindow W, bool Right, bool Bottom)[]
            {
                (scene.Editor, true, true), (scene.Notes, true, false), (scene.Log, false, true), (scene.Themes, false, false),
            };
            foreach (StyledTheme t in Themes())
                foreach (float d in Densities)
                {
                    int cw = (int)(CellW * d), ch = (int)(CellH * d);
                    var (b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
                    foreach ((TWindow w, bool right, bool bottom) in windows)
                    {
                        CellRect r = Global(w);
                        StyledShapeInstance p = PanelOf(b, t, r, cw);
                        string at = $"{t.Id} @{d}x {w.GetTitle(80)}";
                        Assert.True(Math.Abs(p.X1 - (right ? r.Right * cw : r.Right * cw - cw * 0.5f)) < 0.01f, $"{at}: panel right {p.X1}");
                        Assert.True(Math.Abs(p.Y1 - (bottom ? r.Bottom * ch : r.Bottom * ch - ch * 0.5f)) < 0.01f, $"{at}: panel bottom {p.Y1}");
                        // The panel never leaves the window's cells.
                        Assert.InRange(p.X0, r.X * cw, r.Right * cw);
                        Assert.InRange(p.X1, r.X * cw, r.Right * cw);
                        Assert.InRange(p.Y1, r.Y * ch, r.Bottom * ch);
                    }
                }
        }
        // Resizing keeps the relationship: the bars move with the frame and stay seated.
        scene.Notes.Select();
        var bounds = new TRect(50, 18, 94, 32);
        scene.Notes.Locate(bounds);
        scene.App.Redraw();
        SemanticSnapshot resized = scene.Capture();
        var (rb, _) = StyledThemeRenderingTests.Project(resized, PackagedThemes.Windows31);
        CellRect nr = Global(scene.Notes);
        Assert.Equal(44, nr.Width);
        Assert.Equal(nr.Right * CellW, PanelOf(rb, PackagedThemes.Windows31, nr, CellW).X1, 2);
    }

    [Fact]
    public void Boxed_docked_bars_share_the_frame_border_and_the_title_separator_without_leaving_their_window()
    {
        using var scene = new ChromeScene().Populate();
        SemanticSnapshot s = scene.Capture();
        int vbar = NodeOf(s, scene.Editor.editor!.vScrollBar!, SemanticRole.ScrollBar);
        int hbar = NodeOf(s, scene.Editor.editor!.hScrollBar!, SemanticRole.ScrollBar);
        Assert.True(vbar >= 0 && hbar >= 0);
        foreach (StyledTheme t in Themes().Where(x => x.Decoration.ScrollBars == StyledScrollBarStyle.Boxed))
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                float dp = MathF.Max(1f, MathF.Round(d)), bw = t.Metrics.BorderWidth * d;
                var (b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
                CellRect w = Global(scene.Editor);
                float inset = t.Decoration.WindowFrame == StyledWindowFrameStyle.Sizing ? bw + 2f * dp : bw;
                CellRect vb = s.Nodes[vbar].Bounds, hb = s.Nodes[hbar].Bounds;
                // The bar outline: track fill, panel-border stroke, starting at the bar's left column.
                StyledShapeInstance vo = b.Underlay.ToArray().Single(i => Fill(i) == t.Track && Stroke(i) == t.PanelBorder && i.X0 == vb.X * cw);
                StyledShapeInstance ho = b.Underlay.ToArray().Single(i => Fill(i) == t.Track && Stroke(i) == t.PanelBorder && i.Y0 == hb.Y * ch);
                string at = $"{t.Id} @{d}x";
                Assert.True(Math.Abs(vo.X1 - (w.Right * cw - (inset - bw))) < 0.01f, $"{at}: vertical outer edge {vo.X1}");
                Assert.True(Math.Abs(vo.Y0 - (vb.Y * ch - dp)) < 0.01f, $"{at}: vertical top on the separator {vo.Y0}");
                Assert.True(Math.Abs(ho.Y1 - (w.Bottom * ch - (inset - bw))) < 0.01f, $"{at}: horizontal outer edge {ho.Y1}");
                // The only stroke outside the bar's cells is the one-unit seat into the window's own title row.
                Assert.Equal(vb.Y * ch - dp, vo.ClipY0);
                Assert.True(vo.ClipY0 >= (w.Y) * ch + ch - dp, at);
                Assert.True(vo.ClipX1 <= vb.Right * cw && ho.ClipY1 <= hb.Bottom * ch, at);
            }
    }

    [Fact]
    public void Every_list_frame_has_four_edges_inside_the_list_cells_and_rows_stay_inside_it()
    {
        using var scene = new ChromeScene().Populate();
        scene.ActivateThemes();
        SemanticSnapshot s = scene.Capture();
        int list = NodeOf(s, scene.ThemeList, SemanticRole.ListBox);
        CellRect lb = s.Nodes[list].Bounds;
        foreach (StyledTheme t in Themes())
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                var (b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
                PxRect cells = Px(lb, cw, ch);
                StyledShapeInstance box = b.Underlay.ToArray().First(i => Fill(i) == t.List && i.ClipX0 == cells.X0 && i.ClipY0 == cells.Y0);
                string at = $"{t.Id} @{d}x";
                // All four edges are inside the painter clip (the list's cells), so none is cut away.
                Assert.True(box.Y0 >= box.ClipY0 && box.Y1 <= box.ClipY1 && box.X0 >= box.ClipX0 && box.X1 <= box.ClipX1, $"{at}: frame clipped");
                // The current row (accent) stays inside the frame's edge.
                StyledShapeInstance row = b.Underlay.ToArray().First(i => Fill(i) == t.Accent && i.ClipX0 == cells.X0 && i.Y0 > box.Y0);
                Assert.True(row.X1 <= box.X1 && row.Y0 > box.Y0 && row.Y1 < box.Y1, $"{at}: row outside the frame");
            }
        // Legacy data (outset) keeps the TV20d geometry: 2 dip outside the cells, top and bottom clipped away.
        var (lb2, _) = StyledThemeRenderingTests.Project(s, StyledTheme.Light with { Decoration = new StyledDecoration() });
        StyledShapeInstance legacy = lb2.Underlay.ToArray().First(i => Fill(i) == StyledTheme.Light.List && i.ClipY0 == lb.Y * CellH);
        Assert.Equal(lb.Y * CellH - 2f, legacy.Y0);
    }

    [Fact]
    public void Title_gadgets_sit_inside_their_hit_cells_in_the_band_and_the_hit_cells_are_TFrame_zones()
    {
        using var scene = new ChromeScene().Populate();
        SemanticSnapshot s = scene.Capture();
        int frame = FrameOf(s, scene.Editor);
        SemanticPart close = s.PartsOf(s.Nodes[frame]).ToArray().Single(p => p.Role == SemanticRole.CloseButton);
        SemanticPart zoom = s.PartsOf(s.Nodes[frame]).ToArray().Single(p => p.Role == SemanticRole.ZoomButton);
        // The semantic gadget cells are exactly TFrame's clickable zones (core input, unchanged).
        TFrame tf = scene.Editor.frame!;
        TPoint origin = scene.Editor.Origin();
        for (int x = close.Bounds.X; x < close.Bounds.Right; x++) Assert.True(TFrame.InCloseZone(new TPoint(x - origin.x, 0)));
        for (int x = zoom.Bounds.X; x < zoom.Bounds.Right; x++) Assert.True(tf.InZoomZone(new TPoint(x - origin.x, 0)));
        Assert.False(TFrame.InCloseZone(new TPoint(close.Bounds.X - origin.x - 1, 0)));
        Assert.False(tf.InZoomZone(new TPoint(zoom.Bounds.Right - origin.x, 0)));

        foreach (StyledTheme t in Themes())
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                var (b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
                if (t.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Left)
                {
                    // TV20e-3b `left` (traffic lights): every light is the geometry's box, inside the title row, at the
                    // left of the window and clear of the right-hand TFrame zones (TrafficLightTests covers routing).
                    var g = new StyledChromeGeometry(t, cw, ch, d);
                    CellRect wr = Global(scene.Editor);
                    foreach (SemanticPart gp in new[] { close, zoom })
                    {
                        Assert.True(g.GadgetBox(s, frame, gp, out PxRect lb, out PxRect lh), $"{t.Id} @{d}x: light fits");
                        StyledShapeInstance light = b.Overlay.ToArray().Single(i => Stroke(i) == t.TrafficBorder
                            && Math.Abs(i.X0 - lb.X0) < 0.01f && Math.Abs(i.Y0 - lb.Y0) < 0.01f);
                        Assert.True(light.Y0 >= wr.Y * ch && light.Y1 <= wr.Y * ch + ch, $"{t.Id} @{d}x: light outside the title row");
                        Assert.True(light.X0 > wr.X * cw && light.X1 < (wr.X + 8) * cw, $"{t.Id} @{d}x: light not at the left");
                        Assert.True(lh.X0 <= lb.X0 && lh.X1 >= lb.X1, $"{t.Id} @{d}x: hit box smaller than the light");
                    }
                    continue;
                }
                // TV20e-2b: a frame-placed gadget may leave its part's cells, inside GadgetReach (the router makes its
                // drawn pixels act); center / edge stay inside the part.
                bool framePlaced = t.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Frame;
                PxRect cp = Px(framePlaced ? StyledChromeGeometry.GadgetReach(close.Bounds) : close.Bounds, cw, ch);
                PxRect zp = Px(framePlaced ? StyledChromeGeometry.GadgetReach(zoom.Bounds) : zoom.Bounds, cw, ch);
                string at = $"{t.Id} @{d}x";
                // Every overlay shape of a gadget is clipped to the gadget's own cells inside the one title row.
                foreach (StyledShapeInstance i in b.Overlay)
                {
                    bool inClose = i.ClipX0 >= cp.X0 && i.ClipX1 <= cp.X1 && i.ClipY0 == cp.Y0 && i.ClipY1 == cp.Y1;
                    bool inZoom = i.ClipX0 >= zp.X0 && i.ClipX1 <= zp.X1 && i.ClipY0 == zp.Y0 && i.ClipY1 == zp.Y1;
                    if (!inClose && !inZoom) continue;
                    Assert.True(i.Y0 >= cp.Y0 - 0.01f && i.Y1 <= cp.Y1 + 0.01f, $"{at}: gadget outside the title row");
                }
                if (t.Decoration.WindowButtons == StyledWindowButtonStyle.Round) continue;
                // Boxed gadgets: the box (button-border stroke) fills the band; edge placement puts it on the frame side.
                StyledShapeInstance cbox = b.Overlay.ToArray().First(i => Stroke(i) == t.ButtonBorder && i.ClipX0 >= cp.X0 && i.ClipX1 <= cp.X1 && i.ClipY0 == cp.Y0);
                StyledShapeInstance zbox = b.Overlay.ToArray().First(i => Stroke(i) == t.ButtonBorder && i.ClipX0 >= zp.X0 && i.ClipX1 <= zp.X1 && i.ClipY0 == zp.Y0);
                Assert.True(cbox.X0 >= cp.X0 && cbox.X1 <= cp.X1 && zbox.X0 >= zp.X0 && zbox.X1 <= zp.X1, $"{at}: box outside its cells");
                if (t.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Edge)
                {
                    Assert.Equal(cp.X0, cbox.X0);
                    Assert.Equal(zp.X1, zbox.X1);
                }
                if (framePlaced)
                {
                    // At the frame: the hit map's box (StyledChromeGeometry) is exactly the drawn box.
                    var g = new StyledChromeGeometry(t, cw, ch, d);
                    PxRect ec = g.WindowButtonBox(s, frame, close.Bounds, close: true), ez = g.WindowButtonBox(s, frame, zoom.Bounds, close: false);
                    Assert.Equal((ec.X0, ec.X1), (cbox.X0, cbox.X1));
                    Assert.Equal((ez.X0, ez.X1), (zbox.X0, zbox.X1));
                    CellRect wr = Global(scene.Editor);
                    Assert.True(cbox.X0 < (close.Bounds.X - 1) * cw && cbox.X0 > wr.X * cw, $"{at}: close box not at the frame");
                    Assert.True(zbox.X1 > (zoom.Bounds.Right + 1) * cw && zbox.X1 <= wr.Right * cw, $"{at}: zoom box not at the frame");
                }
            }
    }

    [Fact]
    public void A_long_title_is_ellipsized_between_the_gadgets_in_every_theme()
    {
        using var scene = new ChromeScene().Populate();
        var w = new TWindow(new TRect(10, 4, 40, 14), new string('W', 60) + " very long caption", 9);
        scene.App.DeskTop!.Insert(w);
        scene.App.Redraw();
        SemanticSnapshot s = scene.Capture();
        int frame = FrameOf(s, w);
        SemanticPart[] parts = s.PartsOf(s.Nodes[frame]).ToArray();
        CellRect close = parts.Single(p => p.Role == SemanticRole.CloseButton).Bounds, zoom = parts.Single(p => p.Role == SemanticRole.ZoomButton).Bounds;
        foreach (StyledTheme t in Themes())
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                var (b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
                int rowY = w.Origin().y * ch;
                StyledTextQuad[] title = b.Text.ToArray().Where(q => q.ClipY0 == rowY && q.X0 >= w.Origin().x * cw && q.X1 <= (w.Origin().x + w.size.x) * cw).ToArray();
                Assert.NotEmpty(title);
                foreach (StyledTextQuad q in title)
                {
                    Assert.True(q.X0 >= close.Right * cw && q.X1 <= zoom.X * cw, $"{t.Id} @{d}x: caption under a gadget ({q.X0}..{q.X1})");
                    Assert.True(q.ClipY0 >= rowY && q.ClipY1 <= rowY + ch, $"{t.Id} @{d}x: caption outside the title row");
                }
            }
    }

    // ── Input parity: the semantic parts are where the real input acts; no theme takes part ─────────────────────────

    private static void Click(TScrollBar bar, TPoint global, params TEvent[] then)
    {
        foreach (TEvent e in then) TEventQueue.Enqueue(e);
        TEvent down = default;
        down.What = Events.evMouseDown;
        down.mouse.where = global;
        down.mouse.buttons = 1;
        bar.HandleEvent(ref down);
    }

    private static TEvent Mouse(ushort what, TPoint at) { TEvent e = default; e.What = what; e.mouse.where = at; e.mouse.buttons = what == Events.evMouseUp ? (byte)0 : (byte)1; return e; }

    [Fact]
    public void Scroll_bar_arrows_track_thumb_drag_and_keys_act_on_the_cells_the_snapshot_reports()
    {
        using var scene = new ChromeScene().Populate();
        TScrollBar bar = scene.NotesBar;
        SemanticSnapshot s = scene.Capture();
        int n = NodeOf(s, bar, SemanticRole.ScrollBar);
        SemanticPart[] parts = s.PartsOf(s.Nodes[n]).ToArray();
        TPoint At(SemanticRole role) { CellRect r = parts.First(p => p.Role == role).Bounds; return new TPoint(r.X, r.Y); }

        int v0 = bar.value;
        Click(bar, At(SemanticRole.ScrollArrowForward), Mouse(Events.evMouseUp, At(SemanticRole.ScrollArrowForward)));
        Assert.Equal(v0 + bar.arStep, bar.value);
        Click(bar, At(SemanticRole.ScrollArrowBack), Mouse(Events.evMouseUp, At(SemanticRole.ScrollArrowBack)));
        Assert.Equal(v0, bar.value);

        // Track below the thumb: one page down.
        CellRect thumb = parts.First(p => p.Role == SemanticRole.ScrollThumb).Bounds;
        CellRect fwd = parts.First(p => p.Role == SemanticRole.ScrollArrowForward).Bounds;
        Assert.True(fwd.Y - thumb.Bottom >= 1, "track below the thumb");
        var track = new TPoint(thumb.X, thumb.Bottom);
        Click(bar, track, Mouse(Events.evMouseUp, track));
        Assert.Equal(v0 + bar.pgStep, bar.value);

        // Thumb drag to the last track cell: the end of the range.
        s = scene.Capture();
        parts = s.PartsOf(s.Nodes[NodeOf(s, bar, SemanticRole.ScrollBar)]).ToArray();
        thumb = parts.First(p => p.Role == SemanticRole.ScrollThumb).Bounds;
        var end = new TPoint(thumb.X, fwd.Y - 1);
        Click(bar, new TPoint(thumb.X, thumb.Y), Mouse(Events.evMouseMove, end), Mouse(Events.evMouseUp, end));
        Assert.Equal(bar.maxVal, bar.value);

        // Keyboard (sbHandleKeyboard): Ctrl+PgUp to the start, PgDn one page.
        TEvent key = default;
        key.What = Events.evKeyDown;
        key.keyDown.keyCode = Keys.kbCtrlPgUp;
        bar.HandleEvent(ref key);
        Assert.Equal(bar.minVal, bar.value);
        key.What = Events.evKeyDown;
        key.keyDown.keyCode = Keys.kbPgDn;
        bar.HandleEvent(ref key);
        Assert.Equal(bar.minVal + bar.pgStep, bar.value);

        // The horizontal bar too (arrow at its right end, in the frame's bottom row).
        TScrollBar h = scene.LogBar;
        s = scene.Capture();
        SemanticPart[] hp = s.PartsOf(s.Nodes[NodeOf(s, h, SemanticRole.ScrollBar)]).ToArray();
        CellRect right = hp.First(p => p.Role == SemanticRole.ScrollArrowForward).Bounds;
        int hv = h.value;
        Click(h, new TPoint(right.X, right.Y), Mouse(Events.evMouseUp, new TPoint(right.X, right.Y)));
        Assert.Equal(hv + h.arStep, h.value);
        StyledTestScene.ResetQueue();
    }
}
