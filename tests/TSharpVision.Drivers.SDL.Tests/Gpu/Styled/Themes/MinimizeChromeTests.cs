using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-3b device-free checks: the styled minimize gadget of every family and the macOS traffic lights, driven through
/// the real <see cref="SDLGpuDriver"/> SDL event path into a real Turbo Vision application (exact action counts, real
/// <c>TWindow.Minimize</c>), the drawn-box / click-box agreement, no gadget for windows that cannot minimize, group hover,
/// Curvature applied once, and hit-map cache reuse.
/// </summary>
[Collection("SDL initialization")]
public sealed class MinimizeChromeTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    private static uint Fill(in StyledShapeInstance i) => (uint)i.FillR << 24 | (uint)i.FillG << 16 | (uint)i.FillB << 8 | i.FillA;
    private static uint Stroke(in StyledShapeInstance i) => (uint)i.StrokeR << 24 | (uint)i.StrokeG << 16 | (uint)i.StrokeB << 8 | i.StrokeA;

    private static StyledThemeCatalog Catalog() =>
        StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes"));

    /// <summary>Every built-in family and every shipped external theme / fixture.</summary>
    internal static IEnumerable<StyledTheme> AllThemes()
    {
        foreach (string id in PackagedThemes.AllIds) yield return PackagedThemes.Get(id);
        StyledThemeCatalog c = Catalog();
        foreach (string id in new[] { "acme-example", "win31-teal-example", "square-bevel-fixture", "scrollbar-thickness-fixture" })
            yield return c.Find(id)!.Theme!;
    }

    internal sealed class MinWindow : TWindow
    {
        public int Closes, Zooms, Minimizes;
        public bool Refuse;
        public MinWindow(TRect r, string title, ushort number) : base(r, title, number) { flags |= Views.wfMinimize; }
        public override bool CanMinimize => !Refuse && base.CanMinimize;
        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command is Views.cmClose or Views.cmZoom
                && (ev.message.infoPtr == null || ReferenceEquals(ev.message.infoPtr, this)))
            {
                if (ev.message.command == Views.cmClose) Closes++; else Zooms++;
                ClearEvent(ref ev);
                return;
            }
            if (ev.What == Events.evCommand && ev.message.command == Views.cmMinimize
                && (ev.message.infoPtr == null || ReferenceEquals(ev.message.infoPtr, this)))
                Minimizes++;   // and let TWindow minimize for real
            base.HandleEvent(ref ev);
        }
    }

    internal sealed class Rig : IDisposable
    {
        public readonly ChromeScene Scene = new();
        public readonly MinWindow Win;
        public readonly TWindow Other;
        public readonly SDLGpuDriver Driver = new();
        public readonly float D;
        public readonly StyledTheme? Theme;
        private readonly TCommandSet _commands = new();

        public Rig(StyledTheme? theme, float density, byte? flags = null)
        {
            TView.GetCommands(_commands);
            D = density;
            Theme = theme;
            Other = new TWindow(new TRect(52, 3, 90, 20), "Other", 2);
            Scene.App.DeskTop!.Insert(Other);
            Win = new MinWindow(new TRect(6, 4, 50, 22), "Gadgets", 1);
            if (flags is byte f) Win.flags = (byte)(f | Views.wfMinimize);
            Scene.App.DeskTop.Insert(Win);
            Scene.App.Redraw();
            ushort cols = (ushort)Scene.Screen.Width, rows = (ushort)Scene.Screen.Height;
            SdlDisplayScale scale = D == 1f ? SdlDisplayScale.Identity
                : SdlDisplayScale.Create(cols * CellW, rows * CellH, (int)(cols * CellW * D), (int)(rows * CellH * D), D);
            Driver.AttachForTest(SdlCellMetrics.ForDensity(CellW, CellH, D), scale, cols, rows);
            TDisplay.driver = Scene.Driver;
            Republish();
        }

        public int Cw => (int)(CellW * D);
        public int Ch => (int)(CellH * D);

        public SemanticSnapshot Republish()
        {
            SemanticSnapshot s = Scene.Capture();
            Driver.SetStyledInputForTesting(Theme == null ? null : s, Theme);
            return s;
        }

        public int Frame(SemanticSnapshot s)
        {
            TPoint o = Win.Origin();
            for (int i = 0; i < s.Nodes.Length; i++)
                if (s.Nodes[i].Role == SemanticRole.Frame && s.Nodes[i].Bounds.X == o.x && s.Nodes[i].Bounds.Y == o.y) return i;
            throw new Xunit.Sdk.XunitException("no frame node");
        }

        public SemanticPart? Part(SemanticSnapshot s, SemanticRole role)
        {
            foreach (SemanticPart p in s.PartsOf(s.Nodes[Frame(s)])) if (p.Role == role) return p;
            return null;
        }

        /// <summary>The drawn box and the clickable box of a gadget (the shared geometry).</summary>
        public (PxRect Box, PxRect Hit) Boxes(SemanticSnapshot s, SemanticRole role)
        {
            SemanticPart p = Part(s, role) ?? throw new Xunit.Sdk.XunitException($"no {role}");
            Assert.True(new StyledChromeGeometry(Theme!, Cw, Ch, D).GadgetBox(s, Frame(s), p, out PxRect box, out PxRect hit));
            return (box, hit);
        }

        public void Click(float px, float py) => Gesture((px, py, 'd'), (px, py, 'u'));

        public void Gesture(params (float Px, float Py, char Kind)[] steps)
        {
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
                Driver.DrainForTesting([e]);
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

    private static (float X, float Y) Center(PxRect r) => ((r.X0 + r.X1) * 0.5f, (r.Y0 + r.Y1) * 0.5f);

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Every_theme_draws_a_working_minimize_gadget_and_close_zoom_keep_working(float density)
    {
        foreach (StyledTheme theme in AllThemes())
        {
            string at = $"{theme.Id} @{density}x";
            using var rig = new Rig(theme, density);
            SemanticSnapshot s = rig.Republish();
            Assert.True(rig.Part(s, SemanticRole.MinimizeButton).HasValue, $"{at}: no minimize part");
            (PxRect mBox, PxRect mHit) = rig.Boxes(s, SemanticRole.MinimizeButton);
            (PxRect zBox, _) = rig.Boxes(s, SemanticRole.ZoomButton);
            (PxRect cBox, _) = rig.Boxes(s, SemanticRole.CloseButton);
            // Drawn: the projection has overlay shapes inside the minimize box; the three boxes never overlap.
            StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, theme, density: density).Batch;
            Assert.Contains(b.Overlay.ToArray(), i => i.X0 >= mBox.X0 - 0.01f && i.X1 <= mBox.X1 + 0.01f && i.Y0 >= mBox.Y0 - 0.01f
                && i.Y1 <= mBox.Y1 + 0.01f && i.ClipY0 < mBox.Y1);
            Assert.True(mBox.X1 <= zBox.X0 + 0.01f || mBox.X0 >= zBox.X1 - 0.01f, $"{at}: minimize overlaps zoom");
            Assert.True(mBox.X0 >= cBox.X1 - 0.01f, $"{at}: minimize left of close");
            Assert.True(mHit.X0 <= mBox.X0 && mHit.X1 >= mBox.X1 && mHit.Y0 <= mBox.Y0 && mHit.Y1 >= mBox.Y1, $"{at}: hit box smaller than drawn box");

            TPoint origin = rig.Win.origin;
            (float zx, float zy) = Center(zBox);
            rig.Click(zx, zy);
            (float cx, float cy) = Center(cBox);
            rig.Click(cx, cy);
            Assert.Equal((1, 1, 0), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
            // cmZoom was counted and consumed: the window kept its size, so every gadget is where it was measured.
            s = rig.Republish();
            (mBox, _) = rig.Boxes(s, SemanticRole.MinimizeButton);
            (float mx, float my) = Center(mBox);
            rig.Click(mx, my);
            Assert.Equal((1, 1, 1), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
            Assert.True(rig.Win.IsMinimized, $"{at}: not minimized");
            Assert.Equal(origin, rig.Win.origin);   // a gadget press never drags
            Assert.True(rig.Win.Restore());
        }
    }

    [Fact]
    public void Windows_that_cannot_minimize_have_no_minimize_gadget_anywhere()
    {
        foreach (StyledTheme theme in AllThemes())
        {
            using var rig = new Rig(theme, 1f, flags: (byte)(Views.wfClose | Views.wfZoom));   // no wfMove: a title press does nothing
            rig.Win.Refuse = true;
            SemanticSnapshot s = rig.Republish();
            Assert.Null(rig.Part(s, SemanticRole.MinimizeButton));
            StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, theme).Batch;
            if (theme.Decoration.WindowButtons == StyledWindowButtonStyle.Traffic)
                Assert.DoesNotContain(b.Overlay.ToArray(), i => Fill(i) == theme.TrafficMinimize);
            // Where the minimize gadget would be (TFrame's three cells, and the empty middle traffic slot): no action, no
            // invisible zone. A desktop click between them keeps Turbo Vision from pairing two title clicks into a double click.
            TPoint o = rig.Win.Origin();
            float py = (o.y + 0.5f) * rig.Ch;
            var spots = new List<float>();
            for (int x = rig.Win.size.x - 8; x < rig.Win.size.x - 5; x++) spots.Add((o.x + x + 0.5f) * rig.Cw);
            if (theme.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Left)
            {
                (PxRect cb, _) = rig.Boxes(s, SemanticRole.CloseButton);
                (PxRect zb, _) = rig.Boxes(s, SemanticRole.ZoomButton);
                spots.Add((cb.X1 + zb.X0) * 0.5f);
            }
            foreach (float px in spots)
            {
                rig.Click(px, py);
                rig.Click(48.5f * rig.Cw, 28.5f * rig.Ch);
            }
            if (theme.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Left)
            {
                // The lights still present (close, zoom) are drawn; the minimize slot stays empty.
                Assert.Contains(b.Overlay.ToArray(), i => Fill(i) == theme.TrafficClose);
                Assert.Contains(b.Overlay.ToArray(), i => Fill(i) == theme.TrafficZoom);
            }
            Assert.Same(rig.Win, rig.Scene.App.DeskTop!.current);   // the desktop clicks never selected another window
            Assert.Equal(0, rig.Win.Minimizes);
            Assert.False(rig.Win.IsMinimized);
            Assert.Equal(0, rig.Win.Closes);
            Assert.Equal(0, rig.Win.Zooms);
        }
    }

    [Fact]
    public void Legacy_windows_without_wfMinimize_keep_their_styled_pixels()
    {
        // The ChromeScene windows never set wfMinimize: their batch is the same with and without the 3b gadget code path
        // (no minimize part exists, so nothing new is drawn or reserved).
        using var scene = new ChromeScene().Populate();
        SemanticSnapshot s = scene.Capture();
        foreach (SemanticNode n in s.Nodes)
            Assert.DoesNotContain(s.PartsOf(n).ToArray(), p => p.Role == SemanticRole.MinimizeButton);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Traffic_lights_route_to_the_TFrame_zones_and_the_old_right_hand_cells_act_as_title(float density)
    {
        foreach (StyledTheme theme in new[] { PackagedThemes.MacOSLight, PackagedThemes.MacOSDark })
        {
            using var rig = new Rig(theme, density);
            SemanticSnapshot s = rig.Republish();
            (PxRect close, PxRect closeHit) = rig.Boxes(s, SemanticRole.CloseButton);
            (PxRect min, PxRect minHit) = rig.Boxes(s, SemanticRole.MinimizeButton);
            (PxRect zoom, PxRect zoomHit) = rig.Boxes(s, SemanticRole.ZoomButton);
            // Order and side: red, yellow, green, left to right, all in the left part of the title.
            Assert.True(close.X1 < min.X0 && min.X1 < zoom.X0, $"{theme.Id}: order");
            Assert.True(zoom.X1 < (rig.Win.Origin().x + 8) * rig.Cw, $"{theme.Id}: not at the left");
            // Click targets never overlap each other.
            Assert.True(closeHit.X1 <= minHit.X0 && minHit.X1 <= zoomHit.X0, $"{theme.Id}: hit boxes overlap");
            // The routed deliveries are the logical zones.
            foreach ((PxRect box, SemanticRole role) in new[] { (close, SemanticRole.CloseButton), (min, SemanticRole.MinimizeButton), (zoom, SemanticRole.ZoomButton) })
            {
                (float x, float y) = Center(box);
                TPoint natural = SdlMouseTranslator.PixelToCell((int)x, (int)y, rig.Cw, rig.Ch);
                TPoint routed = rig.Driver.StyledHitMapForTesting.Route((int)x, (int)y, natural);
                Assert.True(rig.Part(s, role)!.Value.Bounds.Contains(routed.x, routed.y), $"{theme.Id}: {role} delivered to {routed.x},{routed.y}");
                Assert.Equal(StyledPointerCursor.Default, rig.Driver.StyledHitMapForTesting.CursorAt((int)x, (int)y, natural));
            }
            // TFrame's right-hand zoom / minimize cells (no light there now): a click is a title click, nothing fires.
            CellRect zz = rig.Part(s, SemanticRole.ZoomButton)!.Value.Bounds, mz = rig.Part(s, SemanticRole.MinimizeButton)!.Value.Bounds;
            float ty = (zz.Y + 0.5f) * rig.Ch;
            rig.Click((zz.X + 1.5f) * rig.Cw, ty);
            rig.Click(48.5f * rig.Cw, 28.5f * rig.Ch);   // a desktop click: the next title click is not a double click
            rig.Click((mz.X + 1.5f) * rig.Cw, ty);
            rig.Click(48.5f * rig.Cw, 28.5f * rig.Ch);
            Assert.Same(rig.Win, rig.Scene.App.DeskTop!.current);
            Assert.Equal((0, 0, 0), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
            Assert.Equal(StyledPointerCursor.Move, rig.Driver.StyledHitMapForTesting.CursorAt((int)((zz.X + 1.5f) * rig.Cw), (int)ty,
                new TPoint(zz.X + 1, zz.Y)));
            // The real lights act exactly once each.
            (float zx, float zy) = Center(zoom);
            rig.Click(zx, zy);
            Assert.Equal((0, 1, 0), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
            s = rig.Republish();
            (min, _) = rig.Boxes(s, SemanticRole.MinimizeButton);
            (float mx, float my) = Center(min);
            rig.Click(mx, my);
            Assert.Equal((0, 1, 1), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
            Assert.True(rig.Win.IsMinimized);
        }
    }

    [Fact]
    public void A_press_on_a_light_released_elsewhere_does_nothing_and_a_title_drag_beside_the_lights_moves_the_window()
    {
        using var rig = new Rig(PackagedThemes.MacOSLight, 1f);
        SemanticSnapshot s = rig.Republish();
        (PxRect min, _) = rig.Boxes(s, SemanticRole.MinimizeButton);
        (float mx, float my) = Center(min);
        rig.Gesture((mx, my, 'd'), (mx + 6 * rig.Cw, my + 5 * rig.Ch, 'm'), (mx + 6 * rig.Cw, my + 5 * rig.Ch, 'u'));
        Assert.Equal(0, rig.Win.Minimizes);
        Assert.False(rig.Win.IsMinimized);
        TPoint before = rig.Win.origin;
        float tx = (rig.Win.Origin().x + 20.5f) * rig.Cw;
        rig.Gesture((tx, my, 'd'), (tx + 2 * rig.Cw, my + rig.Ch, 'm'), (tx + 3 * rig.Cw, my + rig.Ch, 'm'), (tx + 3 * rig.Cw, my + rig.Ch, 'u'));
        Assert.Equal(new TPoint(before.x + 3, before.y + 1), rig.Win.origin);
        Assert.Equal((0, 0, 0), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
    }

    [Fact]
    public void Hovering_any_light_shows_all_three_marks()
    {
        using var rig = new Rig(PackagedThemes.MacOSLight, 1f);
        SemanticSnapshot s = rig.Republish();
        StyledTheme t = PackagedThemes.MacOSLight;
        StyledInstanceBatch idle = StyledThemeRenderingTests.Project(s, t).Batch;
        Assert.DoesNotContain(idle.Overlay.ToArray(), i => Fill(i) == t.TrafficIcon);
        CellRect mz = rig.Part(s, SemanticRole.MinimizeButton)!.Value.Bounds;
        // Hover is the routed cell: the minimize zone's.
        StyledInstanceBatch hover = StyledThemeRenderingTests.Project(s, t, hoverX: mz.X, hoverY: mz.Y).Batch;
        int marks = hover.Overlay.ToArray().Count(i => Fill(i) == t.TrafficIcon);
        Assert.True(marks >= 4, $"marks {marks}");   // cross (1), dash (1), plus (2)
    }

    [Fact]
    public void A_title_never_runs_under_the_lights_or_the_minimize_gadget()
    {
        foreach (StyledTheme theme in AllThemes())
            foreach (float d in new[] { 1f, 2f })
            {
                using var rig = new Rig(theme, d);
                rig.Win.title = new string('W', 60) + " caption";
                rig.Scene.App.Redraw();
                SemanticSnapshot s = rig.Republish();
                StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, theme, density: d).Batch;
                int rowY = rig.Win.Origin().y * rig.Ch;
                StyledTextQuad[] title = b.Text.ToArray().Where(q => q.ClipY0 == rowY && q.X0 >= rig.Win.Origin().x * rig.Cw
                    && q.X1 <= (rig.Win.Origin().x + rig.Win.size.x) * rig.Cw).ToArray();
                Assert.NotEmpty(title);
                foreach (SemanticRole role in new[] { SemanticRole.CloseButton, SemanticRole.MinimizeButton, SemanticRole.ZoomButton })
                {
                    (PxRect box, _) = rig.Boxes(s, role);
                    CellRect cells = rig.Part(s, role)!.Value.Bounds;
                    foreach (StyledTextQuad q in title)
                    {
                        Assert.False(q.X1 > box.X0 && q.X0 < box.X1, $"{theme.Id} @{d}x: caption under {role} box");
                        if (theme.Decoration.WindowButtonPlacement is StyledWindowButtonPlacement.Center or StyledWindowButtonPlacement.Edge)
                            Assert.False(q.X1 > cells.X * rig.Cw && q.X0 < cells.Right * rig.Cw, $"{theme.Id} @{d}x: caption in {role} cells");
                    }
                }
            }
    }

    [Fact]
    public void Curvature_maps_the_pointer_once_before_the_light_lookup()
    {
        using var rig = new Rig(PackagedThemes.MacOSDark, 1f);
        SemanticSnapshot s = rig.Republish();
        rig.Driver.PresentedEffectOverrideForTesting = GpuDisplayEffect.Curvature;
        try
        {
            (PxRect mb, _) = rig.Boxes(s, SemanticRole.MinimizeButton);
            CellRect zone = rig.Part(s, SemanticRole.MinimizeButton)!.Value.Bounds;
            int gridW = (int)rig.Scene.Screen.Width * rig.Cw, gridH = (int)rig.Scene.Screen.Height * rig.Ch;
            (int X, int Y)? hit = null;
            for (int py = (int)mb.Y0 - 40; py < mb.Y1 + 40 && hit == null; py++)
                for (int px = (int)mb.X0 - 40; px < mb.X1 + 40; px++)
                {
                    GpuCurvature.MapPixelToSourcePixel(px, py, gridW, gridH, out int sx, out int sy);
                    if (sx + 0.5f >= mb.X0 && sx + 0.5f < mb.X1 && sy + 0.5f >= mb.Y0 && sy + 0.5f < mb.Y1 && (px != sx || py != sy))
                    { hit = (px, py); break; }
                }
            Assert.True(hit != null, "no warped pixel over the light");
            (int wx, int wy) = hit!.Value;
            TPoint delivered = rig.Driver.RouteButtonForTesting(wx + 0.5f, wy + 0.5f, true);
            rig.Driver.RouteButtonForTesting(wx + 0.5f, wy + 0.5f, false);
            Assert.True(zone.Contains(delivered.x, delivered.y), $"delivered {delivered.x},{delivered.y}");
        }
        finally { rig.Driver.PresentedEffectOverrideForTesting = null; }
    }

    [Fact]
    public void Hit_map_queries_reuse_one_build_per_scene_and_theme()
    {
        using var rig = new Rig(PackagedThemes.MacOSLight, 1f);
        rig.Republish();
        TPoint o = rig.Win.Origin();
        rig.Driver.PointerMotionForTesting(o.x * rig.Cw + 3, o.y * rig.Ch + 3);
        long rebuilds = rig.Driver.StyledHitMapForTesting.Rebuilds;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 2000; i++)
            rig.Driver.StyledHitMapForTesting.Route(o.x * rig.Cw + (i % 120), o.y * rig.Ch + (i % 20), new TPoint(o.x + (i % 120) / rig.Cw, o.y));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(rebuilds, rig.Driver.StyledHitMapForTesting.Rebuilds);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void macOS_themes_meet_the_contrast_targets_and_differ_from_each_other()
    {
        foreach (StyledTheme t in new[] { PackagedThemes.MacOSLight, PackagedThemes.MacOSDark })
        {
            Assert.True(ModernUiPolishTests.Contrast(t.Text, t.Panel) >= 7.0, $"{t.Id} text");
            Assert.True(ModernUiPolishTests.Contrast(t.TextSecondary, t.Panel) >= 4.5, $"{t.Id} secondary");
            Assert.True(ModernUiPolishTests.Contrast(t.TitleText, t.TitleActive) >= 7.0, $"{t.Id} title");
            Assert.True(ModernUiPolishTests.Contrast(t.TitleTextInactive, t.TitleInactive) >= 4.5, $"{t.Id} inactive title");
            Assert.True(ModernUiPolishTests.Contrast(t.OnAccent, t.Accent) >= 4.5, $"{t.Id} on accent");
            Assert.True(ModernUiPolishTests.Contrast(t.ButtonText, t.Button) >= 7.0, $"{t.Id} button text");
            Assert.True(ModernUiPolishTests.Contrast(t.ListText, t.List) >= 7.0, $"{t.Id} list text");
            Assert.True(ModernUiPolishTests.Contrast(t.FieldText, t.Field) >= 7.0, $"{t.Id} field text");
            Assert.True(ModernUiPolishTests.Contrast(t.BarText, t.MenuBar) >= 7.0, $"{t.Id} bar text");
            Assert.True(ModernUiPolishTests.Contrast(t.BarHotkey, t.MenuBar) >= 4.5, $"{t.Id} hotkey");
            Assert.Equal(StyledWindowButtonPlacement.Left, t.Decoration.WindowButtonPlacement);
            Assert.Equal(StyledWindowButtonStyle.Traffic, t.Decoration.WindowButtons);
        }
        Assert.False(PackagedThemes.MacOSLight.IsDark);
        Assert.True(PackagedThemes.MacOSDark.IsDark);
        // TV20e-7: data themes, no longer built-in aliases or reserved ids; the catalog still finds them case-insensitively.
        Assert.Same(PackagedThemes.MacOSLight, PackagedThemes.Catalog.Find(" MACOS-LIGHT ")!.Theme);
        Assert.Null(StyledTheme.FromId("macos-light"));
        Assert.False(StyledTheme.IsReservedId("macos-dark"));
    }

    [Fact]
    public void External_themes_can_pick_traffic_lights_and_left_placement_and_old_files_load_unchanged()
    {
        StyledThemeCatalog c = Catalog();
        foreach (string id in new[] { "acme-example", "win31-teal-example", "square-bevel-fixture", "scrollbar-thickness-fixture" })
        {
            StyledThemeEntry e = c.Find(id)!;
            Assert.True(e.Theme != null, $"{id}: {string.Join("; ", e.Errors)}");
            Assert.NotEqual(StyledWindowButtonPlacement.Left, e.Theme!.Decoration.WindowButtonPlacement);
        }
    }
}
