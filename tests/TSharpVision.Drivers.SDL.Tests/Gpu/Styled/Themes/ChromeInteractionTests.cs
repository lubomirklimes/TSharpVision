using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2b device-free checks: stable window exterior across activation, scroll-bar slots, per-axis scroll-bar
/// thickness, frame-placed close / zoom gadgets driven through the real <see cref="SDLGpuDriver"/> SDL event path into a
/// real Turbo Vision application (exact action counts), pointer capture, Curvature and hiDPI pointer mapping, and the
/// native cursor decisions.
/// </summary>
[Collection("SDL initialization")]
public sealed class ChromeInteractionTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;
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

    internal static StyledTheme Fixture() =>
        StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes")).Find("scrollbar-thickness-fixture")!.Theme!;

    private static IEnumerable<StyledTheme> Themes()
    {
        foreach (StyledTheme t in ChromeGeometryTests.Themes()) yield return t;
        yield return Fixture();
    }

    // The frame-panel instance (bordered, panel fill, starting half a cell inside the window's left edge) and the window's
    // own underlay shadow, if any.
    private static (StyledShapeInstance Panel, StyledShapeInstance? Shadow) Exterior(StyledInstanceBatch b, StyledTheme t, CellRect w, int cw, int ch)
    {
        StyledShapeInstance? panel = null, shadow = null;
        foreach (StyledShapeInstance i in b.Underlay)
        {
            if (panel == null && i.Kind == (float)StyledShapeKind.RoundedRect && Fill(i) == t.Panel && Stroke(i) == t.PanelBorder
                && Math.Abs(i.X0 - (w.X * cw + cw * 0.5f)) < 0.01f && i.Border > 0 && i.Y0 >= w.Y * ch - 0.01f && i.Y0 <= w.Y * ch + 0.25f * ch
                && i.Y1 > (w.Y + 1) * ch)
                panel = i;
            if (shadow == null && Fill(i) == t.WindowShadow && i.ClipX0 >= w.X * cw && i.ClipX1 <= w.Right * cw && i.ClipY0 >= w.Y * ch
                && i.ClipY1 <= w.Bottom * ch && i.X0 > w.X * cw)
                shadow = i;
        }
        Assert.True(panel != null, $"{t.Id}: no panel");
        return (panel!.Value, shadow);
    }

    // ── Checkpoint B: stable exterior, slots, thickness ─────────────────────────────────────────────────────────────

    [Fact]
    public void The_editor_keeps_its_scroll_bar_slots_while_its_bars_are_hidden_and_titles_say_when_they_drag()
    {
        using var scene = new ChromeScene().Populate();
        foreach (bool active in new[] { true, false })
        {
            if (!active) scene.ActivateThemes();
            SemanticSnapshot s = scene.Capture();
            int win = NodeOf(s, scene.Editor, SemanticRole.Window);
            SemanticNode w = s.Nodes[win];
            Assert.True((w.State & SemanticState.DockedRight) != 0 && (w.State & SemanticState.DockedBottom) != 0, $"active={active}");
            SemanticPart[] slots = s.PartsOf(w).ToArray().Where(p => p.Role == SemanticRole.ScrollBarSlot).ToArray();
            Assert.Equal(2, slots.Length);
            Assert.Contains(slots, p => (p.State & SemanticState.Vertical) != 0 && p.Bounds == Global(scene.Editor.editor!.vScrollBar!));
            Assert.Contains(slots, p => (p.State & SemanticState.Vertical) == 0 && p.Bounds == Global(scene.Editor.editor!.hScrollBar!));
            // A hidden bar is still not a node (no shape, no hit cells).
            Assert.Equal(active, NodeOf(s, scene.Editor.editor!.vScrollBar!, SemanticRole.ScrollBar) >= 0);
            // Movable exactly where TFrame drags: active, enabled frame of a wfMove window.
            SemanticPart title = s.PartsOf(s.Nodes[FrameOf(s, scene.Editor)]).ToArray().Single(p => p.Role == SemanticRole.TitleBar);
            Assert.Equal(active, (title.State & SemanticState.Movable) != 0);
            SemanticPart dialogTitle = s.PartsOf(s.Nodes[FrameOf(s, scene.Themes)]).ToArray().Single(p => p.Role == SemanticRole.TitleBar);
            Assert.Equal(!active, (dialogTitle.State & SemanticState.Movable) != 0);
            // The dialog (no grow) never has a grow handle; windows without docked bars have no slot state.
            Assert.DoesNotContain(s.PartsOf(s.Nodes[FrameOf(s, scene.Themes)]).ToArray(), p => p.Role == SemanticRole.GrowHandle);
            Assert.Equal(SemanticState.None, s.Nodes[NodeOf(s, scene.Themes, SemanticRole.Dialog)].State & (SemanticState.DockedRight | SemanticState.DockedBottom));
            // Cell ownership is unchanged by the slots (same model as without them: the frame and bars own their cells).
            var owners = new int[s.Columns * s.Rows];
            CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
            CellRect vb = Global(scene.Editor.editor!.vScrollBar!);
            int owner = owners[vb.Y * s.Columns + vb.X];
            Assert.Equal(active ? SemanticRole.ScrollBar : SemanticRole.Frame, s.Nodes[owner].Role);
        }
    }

    [Fact]
    public void The_exterior_frame_and_shadow_do_not_move_when_the_editor_deactivates_and_reactivates()
    {
        using var scene = new ChromeScene().Populate();
        SemanticSnapshot activeScene = scene.Capture();
        scene.ActivateThemes();
        SemanticSnapshot inactiveScene = scene.Capture();
        scene.Editor.Select();
        scene.App.Redraw();
        SemanticSnapshot reactivated = scene.Capture();
        CellRect r = Global(scene.Editor);
        foreach (StyledTheme t in Themes())
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                var a = Exterior(StyledThemeRenderingTests.Project(activeScene, t, density: d).Batch, t, r, cw, ch);
                var i = Exterior(StyledThemeRenderingTests.Project(inactiveScene, t, density: d).Batch, t, r, cw, ch);
                var b = Exterior(StyledThemeRenderingTests.Project(reactivated, t, density: d).Batch, t, r, cw, ch);
                string at = $"{t.Id} @{d}x";
                Assert.Equal((a.Panel.X0, a.Panel.Y0, a.Panel.X1, a.Panel.Y1), (i.Panel.X0, i.Panel.Y0, i.Panel.X1, i.Panel.Y1));
                Assert.Equal((a.Panel.X0, a.Panel.Y0, a.Panel.X1, a.Panel.Y1), (b.Panel.X0, b.Panel.Y0, b.Panel.X1, b.Panel.Y1));
                // The seated edges: right and bottom on the outer cell edge in both states.
                Assert.Equal(r.Right * cw, a.Panel.X1, 2);
                Assert.Equal(r.Bottom * ch, a.Panel.Y1, 2);
                Assert.Equal(a.Shadow.HasValue, i.Shadow.HasValue);
                if (a.Shadow is { } sa && i.Shadow is { } si)
                    Assert.True((sa.X0, sa.Y0, sa.X1, sa.Y1) == (si.X0, si.Y0, si.X1, si.Y1), $"{at}: shadow moved");
            }
    }

    [Fact]
    public void Hidden_docked_bars_leave_a_seated_empty_channel_and_the_corner_patch_stays_in_the_grow_cells()
    {
        using var scene = new ChromeScene().Populate();
        scene.ActivateThemes();
        SemanticSnapshot s = scene.Capture();
        CellRect w = Global(scene.Editor), vb = Global(scene.Editor.editor!.vScrollBar!), hb = Global(scene.Editor.editor!.hScrollBar!);
        foreach (StyledTheme t in Themes().Where(x => x.Decoration.ScrollBars == StyledScrollBarStyle.Boxed))
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, t, density: d).Batch;
                var g = new StyledChromeGeometry(t, cw, ch, d);
                string at = $"{t.Id} @{d}x";
                StyledShapeInstance[] channels = b.Underlay.ToArray().Where(i => Fill(i) == t.Panel && Stroke(i) == t.PanelBorder && i.Border > 0
                    && i.X0 >= vb.X * cw - 0.01f && i.X1 <= w.Right * cw + 0.01f && i.Y0 >= vb.Y * ch - ch && i.Y1 <= vb.Bottom * ch + 0.01f).ToArray();
                Assert.True(channels.Length >= 1, $"{at}: no vertical channel");
                StyledShapeInstance v = channels.OrderByDescending(i => i.Y1 - i.Y0).First();
                float inward = t.Decoration.WindowFrame == StyledWindowFrameStyle.Sizing ? 2f * MathF.Max(1f, MathF.Round(d)) : 0f;
                Assert.Equal(MathF.Round(Math.Min(g.VerticalBarThickness, cw - inward)), v.X1 - v.X0, 1);
                // No arrow or thumb shape inside the hidden bar's cells.
                Assert.DoesNotContain(b.Underlay.ToArray(), i => Fill(i) == t.Thumb && i.ClipX0 >= vb.X * cw && i.ClipX1 <= vb.Right * cw
                    && i.ClipY0 >= vb.Y * ch && i.ClipY1 <= vb.Bottom * ch);
                Assert.True(b.Underlay.ToArray().Any(i => Fill(i) == t.Panel && Stroke(i) == t.PanelBorder && i.Y0 >= hb.Y * ch - 0.01f
                    && i.X0 >= hb.X * cw - 0.01f && i.X1 <= hb.Right * cw + 0.01f), $"{at}: no horizontal channel");
                // Corner patch: in the last column, the bottom row, below the vertical channel.
                StyledShapeInstance corner = b.Underlay.ToArray().Single(i => Fill(i) == t.Panel && Stroke(i) == t.PanelBorder
                    && i.Y1 > (w.Bottom - 1) * ch && i.Y0 >= (w.Bottom - 1) * ch - 2f * d - 0.01f && i.X0 >= (w.Right - 1) * cw - 0.01f
                    && i.X1 <= w.Right * cw + 0.01f);
                Assert.True(corner.Y1 <= w.Bottom * ch + 0.01f, at);
            }
    }

    [Fact]
    public void Scroll_bar_thickness_is_set_per_axis_kept_on_the_frame_side_and_limited_to_one_cell()
    {
        using var scene = new ChromeScene().Populate();
        SemanticSnapshot s = scene.Capture();
        StyledTheme fixture = Fixture();
        Assert.Equal(12f, fixture.Metrics.VerticalScrollBarThickness);
        Assert.Equal(7f, fixture.Metrics.HorizontalScrollBarThickness);
        CellRect w = Global(scene.Editor), vb = Global(scene.Editor.editor!.vScrollBar!), hb = Global(scene.Editor.editor!.hScrollBar!);
        CellRect lb = Global(scene.ThemeBar);
        scene.ActivateThemes();
        SemanticSnapshot dialogActive = scene.Capture();
        scene.Editor.Select();
        scene.App.Redraw();
        var huge = PackagedThemes.Windows31 with { Metrics = PackagedThemes.Windows31.Metrics with { VerticalScrollBarThickness = 64f, HorizontalScrollBarThickness = 64f } };
        foreach (StyledTheme t in new[] { fixture, PackagedThemes.Windows31, PackagedThemes.AtariStGem, huge })
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, t, density: d).Batch;
                string at = $"{t.Id} @{d}x";
                // The bar boxes: track fill, panel-border stroke, inside the bar cells.
                StyledShapeInstance vbox = b.Underlay.ToArray().First(i => Fill(i) == t.Track && Stroke(i) == t.PanelBorder
                    && i.ClipX0 >= vb.X * cw && i.ClipX1 <= vb.Right * cw && i.ClipY1 <= vb.Bottom * ch && i.ClipY1 > vb.Y * ch);
                StyledShapeInstance hbox = b.Underlay.ToArray().First(i => Fill(i) == t.Track && Stroke(i) == t.PanelBorder
                    && i.ClipY0 >= hb.Y * ch && i.ClipY1 <= hb.Bottom * ch && i.ClipX0 >= hb.X * cw && i.ClipX1 <= hb.Right * cw);
                // The list's own bar is shown only while its dialog is active (TListViewer hides it otherwise).
                StyledInstanceBatch lbBatch = StyledThemeRenderingTests.Project(dialogActive, t, density: d).Batch;
                StyledShapeInstance lbox = lbBatch.Underlay.ToArray().First(i => Fill(i) == t.Track && Stroke(i) == t.PanelBorder
                    && i.ClipX0 >= lb.X * cw && i.ClipX1 <= lb.Right * cw && i.ClipY0 >= lb.Y * ch && i.ClipY1 <= lb.Bottom * ch);
                float inset = t.Decoration.WindowFrame == StyledWindowFrameStyle.Sizing ? t.Metrics.BorderWidth * d + 2f * MathF.Max(1f, MathF.Round(d)) : t.Metrics.BorderWidth * d;
                float inward = inset - t.Metrics.BorderWidth * d;
                float expectV = MathF.Round(Math.Min(Math.Min((t.Metrics.VerticalScrollBarThickness ?? 999f) * d, cw), cw - inward));
                float expectH = MathF.Round(Math.Min(Math.Min((t.Metrics.HorizontalScrollBarThickness ?? 999f) * d, ch), ch - inward));
                Assert.Equal(expectV, vbox.X1 - vbox.X0, 1);
                Assert.Equal(expectH, hbox.Y1 - hbox.Y0, 1);
                // Docked: the outer border stays on the frame's inner line; the narrowing is on the content side.
                Assert.Equal(w.Right * cw - inward, vbox.X1, 1);
                Assert.Equal(w.Bottom * ch - inward, hbox.Y1, 1);
                // Free (the dialog list's own bar): the leading (list) side stays, never wider than its cell.
                Assert.Equal(lb.X * cw, lbox.X0, 1);
                Assert.True(lbox.X1 - lbox.X0 <= cw + 0.01f, $"{at}: free bar wider than its cell");
                // Never outside the bars' own cells: nothing is drawn over content, no hit region grows.
                Assert.True(vbox.X0 >= vb.X * cw - 0.01f && hbox.Y0 >= hb.Y * ch - 0.01f, at);
            }
        // The thickness is presentation only: the semantic bar parts (the hit cells) are those of the snapshot.
        int vnode = NodeOf(s, scene.Editor.editor!.vScrollBar!, SemanticRole.ScrollBar);
        Assert.Contains(s.PartsOf(s.Nodes[vnode]).ToArray(), p => p.Role == SemanticRole.ScrollArrowBack && p.Bounds == new CellRect(vb.X, vb.Y, 1, 1));
    }

    [Fact]
    public void Thickness_and_inset_keys_are_validated_inherited_and_old_themes_still_load()
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes"));
        foreach (string id in new[] { "acme-example", "square-bevel-fixture", "win31-teal-example", "scrollbar-thickness-fixture" })
            Assert.True(catalog.Find(id)?.Theme != null, id);
        // win31-teal-example inherits the windows-31 values (frame placement; TV20e-2b-1: full-channel horizontal bars).
        StyledTheme teal = catalog.Find("win31-teal-example")!.Theme!;
        Assert.Equal(StyledWindowButtonPlacement.Frame, teal.Decoration.WindowButtonPlacement);
        Assert.Equal(PackagedThemes.Windows31.Metrics.HorizontalScrollBarThickness, teal.Metrics.HorizontalScrollBarThickness);
        Assert.Null(teal.Metrics.VerticalScrollBarThickness);
        // acme-example (modern base) keeps the legacy full-cell bars and centred gadgets.
        StyledTheme acme = catalog.Find("acme-example")!.Theme!;
        Assert.Null(acme.Metrics.HorizontalScrollBarThickness);
        Assert.NotEqual(StyledWindowButtonPlacement.Frame, acme.Decoration.WindowButtonPlacement);
    }

    // ── Checkpoint C: frame gadgets through the real driver event path ─────────────────────────────────────────────

    internal sealed class CountingWindow : TWindow
    {
        public int Closes, Zooms;
        public CountingWindow(TRect r, string title, ushort number) : base(r, title, number) { }
        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command is Views.cmClose or Views.cmZoom
                && (ev.message.infoPtr == null || ReferenceEquals(ev.message.infoPtr, this)))
            {
                if (ev.message.command == Views.cmClose) Closes++; else Zooms++;
                ClearEvent(ref ev);
                return;
            }
            base.HandleEvent(ref ev);
        }
    }

    internal sealed class GadgetRig : IDisposable
    {
        public readonly ChromeScene Scene = new();
        public readonly CountingWindow Win;
        public readonly TWindow Other;
        public readonly SDLGpuDriver Driver = new();
        public readonly float D;
        public readonly StyledTheme? Theme;
        private readonly TCommandSet _commands = new();

        private int _lw = CellW, _lh = CellH;

        public GadgetRig(StyledTheme? theme, float density, bool otherOnTop = false)
        {
            TView.GetCommands(_commands);
            TView.EnableCommand(Views.cmClose);
            TView.EnableCommand(Views.cmZoom);
            D = density;
            Theme = theme;
            Other = new TWindow(new TRect(52, 3, 90, 20), "Other", 2);
            Scene.App.DeskTop!.Insert(Other);
            Win = new CountingWindow(new TRect(6, 4, 50, 22), "Gadgets", 1);
            Win.StandardScrollBar((ushort)(Views.sbVertical | Views.sbHandleKeyboard));
            Win.StandardScrollBar((ushort)(Views.sbHorizontal | Views.sbHandleKeyboard));
            Scene.App.DeskTop.Insert(Win);
            if (otherOnTop) Other.MakeFirst();
            Scene.App.Redraw();
            Reattach(CellW, CellH);
        }

        /// <summary>Attaches the router driver with logical cells of <paramref name="lw"/> x <paramref name="lh"/> (native tests: the renderer's).</summary>
        public void Reattach(int lw, int lh)
        {
            _lw = lw; _lh = lh;
            ushort cols = (ushort)Scene.Screen.Width, rows = (ushort)Scene.Screen.Height;
            SdlDisplayScale scale = D == 1f ? SdlDisplayScale.Identity
                : SdlDisplayScale.Create(cols * lw, rows * lh, (int)(cols * lw * D), (int)(rows * lh * D), D);
            Driver.AttachForTest(SdlCellMetrics.ForDensity(lw, lh, D), scale, cols, rows);
            TDisplay.driver = Scene.Driver;
            Republish();
        }

        public int Cw => (int)(_lw * D);
        public int Ch => (int)(_lh * D);

        public SemanticSnapshot Republish()
        {
            SemanticSnapshot s = Scene.Capture();
            Driver.SetStyledInputForTesting(Theme == null ? null : s, Theme);
            return s;
        }

        public int Frame(SemanticSnapshot s) => FrameOf(s, Win);

        public SemanticPart Part(SemanticSnapshot s, SemanticRole role) =>
            s.PartsOf(s.Nodes[FrameOf(s, Win)]).ToArray().Single(p => p.Role == role);

        public PxRect Box(SemanticSnapshot s, SemanticRole role) =>
            new StyledChromeGeometry(Theme!, Cw, Ch, D).WindowButtonBox(s, FrameOf(s, Win), Part(s, role).Bounds, role == SemanticRole.CloseButton);

        /// <summary>One gesture at drawable pixels through the real SDL event case code, then the application pumps it.</summary>
        public void Gesture(params (float Px, float Py, char Kind)[] steps)
        {
            var events = new List<SDL3.SDL.Event>();
            foreach ((float px, float py, char kind) in steps)
            {
                float x = (px + 0.5f) / D, y = (py + 0.5f) / D;
                SDL3.SDL.Event e = default;
                if (kind == 'm')
                {
                    e.Motion = new SDL3.SDL.MouseMotionEvent { Type = SDL3.SDL.EventType.MouseMotion, X = x, Y = y };
                    e.Type = (uint)SDL3.SDL.EventType.MouseMotion;
                }
                else
                {
                    bool down = kind == 'd';
                    SDL3.SDL.EventType type = down ? SDL3.SDL.EventType.MouseButtonDown : SDL3.SDL.EventType.MouseButtonUp;
                    e.Button = new SDL3.SDL.MouseButtonEvent { Type = type, Button = 1, Down = down, Clicks = 1, X = x, Y = y };
                    e.Type = (uint)type;
                }
                events.Add(e);
                // Motion is coalesced until the drain ends: drain each step so moves interleave with the buttons.
                Driver.DrainForTesting(events.ToArray());
                events.Clear();
            }
            Pump();
        }

        public void Pump()
        {
            TDisplay.driver = Scene.Driver;
            for (int i = 0; i < 256; i++)
            {
                TEvent ev = default;
                Scene.App.GetEvent(ref ev);
                if (ev.What == Events.evNothing) { if (!TEventQueue.HasPendingWork) break; continue; }
                Scene.App.HandleEvent(ref ev);
            }
        }

        public void Dispose()
        {
            Driver.SetStyledInputForTesting(null, null);
            TView.SetCommands(_commands);
            Scene.Dispose();
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_press_on_the_drawn_close_or_zoom_box_at_the_frame_acts_exactly_once(float density)
    {
        foreach (StyledTheme theme in new[] { PackagedThemes.Windows31, PackagedThemes.AtariStGem, Fixture() })
        {
            using var rig = new GadgetRig(theme, density);
            SemanticSnapshot s = rig.Republish();
            CellRect closeZone = rig.Part(s, SemanticRole.CloseButton).Bounds, zoomZone = rig.Part(s, SemanticRole.ZoomButton).Bounds;
            PxRect cb = rig.Box(s, SemanticRole.CloseButton), zb = rig.Box(s, SemanticRole.ZoomButton);
            // The near-edge part of each box lies outside TFrame's old hit cells.
            float cx = cb.X0 + 1f, zx = zb.X1 - 2f, my = (cb.Y0 + cb.Y1) * 0.5f;
            Assert.True(cx < closeZone.X * rig.Cw, $"{theme.Id}: close press not outside the old zone");
            Assert.True(zx >= zoomZone.Right * rig.Cw, $"{theme.Id}: zoom press not outside the old zone");
            TPoint origin = rig.Win.origin;
            rig.Gesture((cx, my, 'd'), (cx, my, 'u'));
            Assert.Equal((1, 0), (rig.Win.Closes, rig.Win.Zooms));
            rig.Gesture((zx, my, 'd'), (zx, my, 'u'));
            Assert.Equal((1, 1), (rig.Win.Closes, rig.Win.Zooms));
            // No drag happened (the presses never reached the title as a drag), focus stays.
            Assert.Equal(origin, rig.Win.origin);
            Assert.Same(rig.Win, rig.Scene.App.DeskTop!.current);
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Old_inboard_zone_cells_the_box_left_drag_the_window_without_a_jump_and_never_close_it(float density)
    {
        using var rig = new GadgetRig(PackagedThemes.Windows31, density);
        SemanticSnapshot s = rig.Republish();
        CellRect closeZone = rig.Part(s, SemanticRole.CloseButton).Bounds, zoomZone = rig.Part(s, SemanticRole.ZoomButton).Bounds;
        PxRect cb = rig.Box(s, SemanticRole.CloseButton);
        float y = (closeZone.Y + 0.5f) * rig.Ch;
        float oldClose = (closeZone.Right - 0.5f) * rig.Cw;   // the last cell of TFrame's close zone
        Assert.True(oldClose > cb.X1, "the old cell must be outside the drawn box");
        // A click there: no close, no zoom.
        rig.Gesture((oldClose, y, 'd'), (oldClose, y, 'u'));
        float oldZoom = (zoomZone.X + 0.5f) * rig.Cw;
        rig.Gesture((oldZoom, y, 'd'), (oldZoom, y, 'u'));
        Assert.Equal((0, 0), (rig.Win.Closes, rig.Win.Zooms));
        // A drag from there moves the window by exactly the pointer delta (five cells right, two down).
        TPoint before = rig.Win.origin;
        rig.Gesture((oldClose, y, 'd'), (oldClose + 2 * rig.Cw, y + rig.Ch, 'm'), (oldClose + 5 * rig.Cw, y + 2 * rig.Ch, 'm'),
            (oldClose + 5 * rig.Cw, y + 2 * rig.Ch, 'u'));
        Assert.Equal(new TPoint(before.x + 5, before.y + 2), rig.Win.origin);
        Assert.Equal((0, 0), (rig.Win.Closes, rig.Win.Zooms));
    }

    [Fact]
    public void Releasing_off_the_box_cancels_and_classic_or_edge_placement_keeps_TFrame_cells()
    {
        using (var rig = new GadgetRig(PackagedThemes.Windows31, 1f))
        {
            SemanticSnapshot s = rig.Republish();
            PxRect cb = rig.Box(s, SemanticRole.CloseButton);
            float cx = cb.X0 + 1f, my = (cb.Y0 + cb.Y1) * 0.5f;
            // Press on the box, move into the window's content, release: nothing (TFrame's own press/release rule).
            rig.Gesture((cx, my, 'd'), (cx + 4 * rig.Cw, my + 4 * rig.Ch, 'm'), (cx + 4 * rig.Cw, my + 4 * rig.Ch, 'u'));
            Assert.Equal(0, rig.Win.Closes);
        }
        // Classic (no styled input): the same pixel is TFrame's title cell: no close.
        using (var rig = new GadgetRig(null, 1f))
        {
            var g = new StyledChromeGeometry(PackagedThemes.Windows31, rig.Cw, rig.Ch, 1f);
            SemanticSnapshot s = rig.Scene.Capture();
            PxRect cb = g.WindowButtonBox(s, FrameOf(s, rig.Win), rig.Part(s, SemanticRole.CloseButton).Bounds, close: true);
            float cx = cb.X0 + 1f, my = (cb.Y0 + cb.Y1) * 0.5f;
            Assert.Equal(SdlMouseTranslator.PixelToCell((int)cx, (int)my, rig.Cw, rig.Ch), rig.Driver.RouteButtonForTesting(cx + 0.5f, my + 0.5f, true));
            rig.Driver.RouteButtonForTesting(cx + 0.5f, my + 0.5f, false);
            Assert.Equal(0, rig.Win.Closes);
        }
        // `edge` and `center` placements never route: their boxes are inside TFrame's cells.
        var edge = PackagedThemes.Windows31 with { Decoration = PackagedThemes.Windows31.Decoration with { WindowButtonPlacement = StyledWindowButtonPlacement.Edge } };
        using (var rig = new GadgetRig(edge, 1f))
        {
            Assert.False(rig.Driver.StyledHitMapForTesting.RoutesGadgets);
            for (int x = 0; x < rig.Cw * 8; x += 3)
            {
                TPoint natural = SdlMouseTranslator.PixelToCell(rig.Win.Origin().x * rig.Cw + x, rig.Win.Origin().y * rig.Ch + 4, rig.Cw, rig.Ch);
                Assert.Equal(natural, rig.Driver.StyledHitMapForTesting.Route(rig.Win.Origin().x * rig.Cw + x, rig.Win.Origin().y * rig.Ch + 4, natural));
            }
        }
    }

    [Fact]
    public void Occluded_or_absent_gadgets_are_neither_drawn_nor_routed_and_modal_scope_is_respected()
    {
        // A non-selectable view over the close zone: the active window's close part is not visible, so no box is drawn and
        // a press at the frame edge stays a title press.
        using (var rig = new GadgetRig(PackagedThemes.Windows31, 1f))
        {
            TPoint r = rig.Win.origin;
            var cover = new TView(new TRect(r.x + 2, r.y, r.x + 5, r.y + 1));
            rig.Scene.App.DeskTop!.Insert(cover);
            rig.Scene.App.Redraw();
            SemanticSnapshot s = rig.Republish();
            TPoint o = rig.Win.Origin();
            Assert.DoesNotContain(s.PartsOf(s.Nodes[FrameOf(s, rig.Win)]).ToArray(), p => p.Role == SemanticRole.CloseButton);
            StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, PackagedThemes.Windows31).Batch;
            Assert.DoesNotContain(b.Overlay.ToArray(), i => Stroke(i) == PackagedThemes.Windows31.ButtonBorder
                && i.ClipY0 == o.y * rig.Ch && i.ClipX1 <= (o.x + 2) * rig.Cw && i.ClipX0 >= o.x * rig.Cw);
            float px = o.x * rig.Cw + rig.Cw * 1.5f, py = o.y * rig.Ch + rig.Ch * 0.5f;
            TPoint natural = SdlMouseTranslator.PixelToCell((int)px, (int)py, rig.Cw, rig.Ch);
            Assert.Equal(natural, rig.Driver.StyledHitMapForTesting.Route((int)px, (int)py, natural));
        }
        // A window without wfClose / wfZoom: no gadget parts, nothing routed.
        using (var rig = new GadgetRig(PackagedThemes.Windows31, 1f))
        {
            rig.Win.flags = Views.wfMove;
            rig.Win.DrawView();
            SemanticSnapshot s = rig.Republish();
            Assert.DoesNotContain(s.PartsOf(s.Nodes[FrameOf(s, rig.Win)]).ToArray(), p => p.Role is SemanticRole.CloseButton or SemanticRole.ZoomButton);
            float px = rig.Win.Origin().x * rig.Cw + rig.Cw * 1.5f, py = rig.Win.Origin().y * rig.Ch + rig.Ch * 0.5f;
            rig.Gesture((px, py, 'd'), (px, py, 'u'));
            Assert.Equal((0, 0), (rig.Win.Closes, rig.Win.Zooms));
        }
        // Inside another view's modal scope the window's frame is not routed and shows no move / resize cursor.
        using (var rig = new GadgetRig(PackagedThemes.Windows31, 1f))
        {
            rig.Other.SetState(Views.sfModal, true);
            SemanticSnapshot s = rig.Republish();
            PxRect cb = rig.Box(s, SemanticRole.CloseButton);
            int cx = (int)(cb.X0 + 1f), my = (int)((cb.Y0 + cb.Y1) * 0.5f);
            TPoint natural = SdlMouseTranslator.PixelToCell(cx, my, rig.Cw, rig.Ch);
            Assert.Equal(natural, rig.Driver.StyledHitMapForTesting.Route(cx, my, natural));
            TPoint title = new(rig.Win.Origin().x + 10, rig.Win.Origin().y);
            Assert.Equal(StyledPointerCursor.Default, rig.Driver.StyledHitMapForTesting.CursorAt(title.x * rig.Cw + 2, title.y * rig.Ch + 2, title));
            rig.Other.SetState(Views.sfModal, false);
        }
    }

    [Fact]
    public void Curvature_maps_the_pointer_once_before_the_gadget_lookup()
    {
        using var rig = new GadgetRig(PackagedThemes.Windows31, 1f);
        SemanticSnapshot s = rig.Republish();
        rig.Driver.PresentedEffectOverrideForTesting = GpuDisplayEffect.Curvature;
        try
        {
            PxRect cb = rig.Box(s, SemanticRole.CloseButton);
            CellRect zone = rig.Part(s, SemanticRole.CloseButton).Bounds;
            int gridW = (int)rig.Scene.Screen.Width * rig.Cw, gridH = (int)rig.Scene.Screen.Height * rig.Ch;
            // Find a window pixel whose warped source lands inside the drawn box but left of TFrame's zone.
            (int X, int Y)? hit = null;
            for (int py = (int)cb.Y0 - 40; py < cb.Y1 + 40 && hit == null; py++)
                for (int px = (int)cb.X0 - 40; px < cb.X1 + 40; px++)
                {
                    GpuCurvature.MapPixelToSourcePixel(px, py, gridW, gridH, out int sx, out int sy);
                    if (sx + 0.5f >= cb.X0 && sx + 0.5f < cb.X1 && sy + 0.5f >= cb.Y0 && sy + 0.5f < cb.Y1 && sx < zone.X * rig.Cw
                        && (px != sx || py != sy)) { hit = (px, py); break; }
                }
            Assert.True(hit != null, "no warped pixel over the box");
            (int wx, int wy) = hit!.Value;
            TPoint delivered = rig.Driver.RouteButtonForTesting(wx + 0.5f, wy + 0.5f, true);
            rig.Driver.RouteButtonForTesting(wx + 0.5f, wy + 0.5f, false);
            Assert.True(zone.Contains(delivered.x, delivered.y), $"delivered {delivered.x},{delivered.y}");
            // Mapping applied a second time would land elsewhere: the source of the source is not in the box.
            GpuCurvature.MapPixelToSourcePixel(wx, wy, gridW, gridH, out int s1x, out int s1y);
            Assert.Equal(delivered, rig.Driver.StyledHitMapForTesting.Route(s1x, s1y, SdlMouseTranslator.PixelToCell(s1x, s1y, rig.Cw, rig.Ch)));
        }
        finally { rig.Driver.PresentedEffectOverrideForTesting = null; }
    }

    // ── Checkpoint D: cursors ──────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void The_cursor_shows_only_real_move_and_resize_operations_and_restores(float density)
    {
        using var rig = new GadgetRig(PackagedThemes.Windows31, density);
        SemanticSnapshot s = rig.Republish();
        SdlSystemCursors cursors = rig.Driver.CursorsForTesting;
        TPoint o = rig.Win.Origin(), other = rig.Other.Origin();
        int cw = rig.Cw, ch = rig.Ch;
        void Move(float px, float py) => rig.Driver.PointerMotionForTesting((px + 0.5f) / density, (py + 0.5f) / density);
        float titleY = o.y * ch + ch * 0.5f;
        Move((o.x + 12) * cw, titleY);
        Assert.Equal(StyledPointerCursor.Move, cursors.Current);
        PxRect cb = rig.Box(s, SemanticRole.CloseButton);
        Move(cb.X0 + 1f, (cb.Y0 + cb.Y1) * 0.5f);
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        // The grow corner (bottom row, last two cells) of the active wfGrow window: NW-SE.
        Move((o.x + rig.Win.size.x - 1) * cw + 1, (o.y + rig.Win.size.y - 1) * ch + ch * 0.5f);
        Assert.Equal(StyledPointerCursor.ResizeNwse, cursors.Current);
        // Other frame edges do not resize: default.
        Move((o.x + rig.Win.size.x - 1) * cw + 2, (o.y + 5) * ch);   // the vertical bar
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        Move(o.x * cw + 2, (o.y + 5) * ch);                           // the left frame column
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        Move((o.x + 10) * cw, (o.y + rig.Win.size.y - 1) * ch + 2);   // bottom frame row, not the corner
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        // The inactive window's title: a click only activates it, so no move cursor.
        Move((other.x + 20) * cw, other.y * ch + ch * 0.5f);
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        // Held button: the cursor stays what it was at the press (capture), then follows again after the release.
        Move((o.x + 12) * cw, titleY);
        Assert.Equal(StyledPointerCursor.Move, cursors.Current);
        rig.Driver.RouteButtonForTesting(((o.x + 12) * cw + 0.5f) / density, (titleY + 0.5f) / density, true);
        Move((o.x + 12) * cw, (o.y + 6) * ch);
        Assert.Equal(StyledPointerCursor.Move, cursors.Current);
        rig.Driver.RouteButtonForTesting(((o.x + 12) * cw + 0.5f) / density, ((o.y + 6) * ch + 0.5f) / density, false);
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        // Leaving the window restores the default.
        Move((o.x + 12) * cw, titleY);
        SDL3.SDL.Event leave = default;
        leave.Type = (uint)SDL3.SDL.EventType.WindowMouseLeave;
        rig.Driver.DrainForTesting(leave);
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        // A still pointer over a title that becomes active: the next scene shows the move cursor.
        Move((other.x + 20) * cw, other.y * ch + ch * 0.5f);
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        rig.Other.Select();
        rig.Scene.App.Redraw();
        rig.Republish();
        Assert.Equal(StyledPointerCursor.Move, cursors.Current);
        // Classic (styled input off): back to default and nothing else.
        rig.Driver.SetStyledInputForTesting(null, null);
        rig.Driver.DrainForTesting(leave);
        Assert.Equal(StyledPointerCursor.Default, cursors.Current);
        Assert.Equal(0, cursors.Creations);   // device-free: no native cursor was created
    }

    [Fact]
    public void Pointer_routing_and_cursor_queries_allocate_nothing_after_the_map_is_built()
    {
        using var rig = new GadgetRig(PackagedThemes.Windows31, 1f);
        SemanticSnapshot s = rig.Republish();
        TPoint o = rig.Win.Origin();
        rig.Driver.PointerMotionForTesting(o.x * rig.Cw + 3, o.y * rig.Ch + 3);   // build
        long rebuilds = rig.Driver.StyledHitMapForTesting.Rebuilds;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 2000; i++)
            rig.Driver.PointerMotionForTesting(o.x * rig.Cw + (i % 400), o.y * rig.Ch + (i % 60));
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);
        Assert.Equal(rebuilds, rig.Driver.StyledHitMapForTesting.Rebuilds);
        Assert.Same(s, rig.Driver.StyledHitMapForTesting.Scene);
    }
}
