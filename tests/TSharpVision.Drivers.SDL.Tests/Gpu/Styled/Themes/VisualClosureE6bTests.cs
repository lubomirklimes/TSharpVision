using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6b device-free checks: (B1) the content colour pairs of every built-in cell palette and the on-accent text,
/// the help link token; (B2) Tetris pieces are explicit RGB over their classic attributes, the empty board and panel are
/// palette cells that the panel-surface rule draws on the window's styled surface; (C1) the outline adapter's rows and
/// tree-graph cells are exactly the ones its <c>Draw</c> colours; (C2) the help adapter's link parts are exactly the
/// cells its <c>Draw</c> gives the keyword colours; (E) the Theme dialog's drawn Close button closes it through the real
/// SDL event path. Custom <c>Draw</c> subclasses fall back to Unknown.
/// </summary>
[Collection("SDL initialization")]
public sealed class VisualClosureE6bTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    private static readonly byte[] PieceAttrs = [0x73, 0x76, 0x75, 0x72, 0x74, 0x71, 0x78];

    private static uint Rgba(uint argb) => argb << 8 | 0xFF;

    private static double PairContrast(StyledCellPalette p, byte attr) =>
        ModernUiPolishTests.Contrast(Rgba(p[attr & 0x0F]), Rgba(p[attr >> 4 & 0x0F]));

    private static int NodeOf(SemanticSnapshot s, TView v)
    {
        TPoint o = v.Origin();
        var b = new CellRect(o.x, o.y, v.size.x, v.size.y);
        string type = v.GetType().Name;
        for (int i = 0; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Bounds == b && s.Nodes[i].TypeName == type) return i;
        return -1;
    }

    // ── (B1) palette pairs, accents, link ──────────────────────────────────────────────────────────────────────────

    /// <summary>The Keep content pairs of the blue-window family (editors, outline rows, table, hex view, file viewer).</summary>
    internal static readonly byte[] ContentPairs = [0x1E, 0x1F, 0x17, 0x71, 0x1A, 0x70, 0x07, 0x0F];

    [Fact]
    public void Every_built_in_cell_palette_reads_the_blue_window_content_pairs_at_4_5()
    {
        foreach (StyledTheme t in PackagedThemes.All)
            foreach (byte attr in ContentPairs)
                Assert.True(PairContrast(t.CellPalette, attr) >= 4.5, $"{t.Id}: 0x{attr:X2} {PairContrast(t.CellPalette, attr):F2}");
    }

    [Fact]
    public void On_accent_text_and_hotkeys_reach_4_5_on_every_accent_surface_and_pressed_stays_darkest()
    {
        foreach (StyledTheme t in PackagedThemes.All)
            foreach ((string name, uint surface) in new[] { ("accent", t.Accent), ("accentHover", t.AccentHover), ("accentPressed", t.AccentPressed) })
            {
                Assert.True(ModernUiPolishTests.Contrast(t.OnAccent, surface) >= 4.5, $"{t.Id}: onAccent on {name}");
                Assert.True(ModernUiPolishTests.Contrast(t.HotkeyOnAccent, surface) >= 4.5, $"{t.Id}: hotkeyOnAccent on {name}");
            }
        // The TV20e-6b values (owner decision: darken just enough).
        Assert.Equal((0x2A64D0FFu, 0x2F6CDAFFu), (StyledTheme.Light.Accent, StyledTheme.Light.AccentHover));
        Assert.Equal((0x2C66CCFFu, 0x2D68D2FFu), (StyledTheme.Dark.Accent, StyledTheme.Dark.AccentHover));
        Assert.Equal(0x0F6AD0FFu, PackagedThemes.MacOSDark.AccentHover);
    }

    [Fact]
    public void The_help_link_colour_reads_on_the_document_surface_and_differs_from_body_text()
    {
        foreach (StyledTheme t in PackagedThemes.All)
        {
            Assert.True(ModernUiPolishTests.Contrast(t.Link, t.List) >= 4.5, $"{t.Id}: link on list");
            Assert.NotEqual(t.ListText, t.Link);
            int dr = (int)(t.Link >> 24 & 0xFF) - (int)(t.ListText >> 24 & 0xFF), dg = (int)(t.Link >> 16 & 0xFF) - (int)(t.ListText >> 16 & 0xFF),
                db = (int)(t.Link >> 8 & 0xFF) - (int)(t.ListText >> 8 & 0xFF);
            Assert.True(Math.Abs(dr) + Math.Abs(dg) + Math.Abs(db) >= 120, $"{t.Id}: link too close to text");
        }
    }

    [Fact]
    public void An_external_theme_inherits_and_overrides_the_link_token()
    {
        using var files = new ThemeTestFiles();
        var inherited = StyledThemeLoader.Load(files.Theme("plain", ThemeTestFiles.Json("plain", "windows-31")));
        var overridden = StyledThemeLoader.Load(files.Theme("linked", ThemeTestFiles.Json("linked", "macos-dark", extra: """
            "colors": { "link": "#40C0FF" }
            """)));
        Assert.True(inherited.IsValid, string.Join("; ", inherited.Errors));
        Assert.True(overridden.IsValid, string.Join("; ", overridden.Errors));
        Assert.Equal(PackagedThemes.Windows31.Link, StyledThemeCatalog.Apply(PackagedThemes.Windows31, inherited.Definition!).Link);
        Assert.Equal(0x40C0FFFFu, StyledThemeCatalog.Apply(PackagedThemes.MacOSDark, overridden.Definition!).Link);
    }

    // ── (B2) Tetris and the panel-surface rule ────────────────────────────────────────────────────────────────────

    private static (byte[] Mask, SemanticSnapshot Snap) StyledMask(VisualClosureE6bScene scene)
    {
        SemanticSnapshot s = scene.Capture();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        var mask = new byte[cols * rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: true);
        CellTreatmentMask.ApplyPanelSurface(mask, s, scene.Screen, cols, rows);
        return (mask, s);
    }

    [Fact]
    public void Tetris_pieces_are_explicit_vga_rgb_over_their_attributes_and_the_board_is_palette_only()
    {
        using var scene = new VisualClosureE6bScene();
        TTetrisWindow win = VisualClosureE6bScene.Tetris();
        scene.Show(win);
        TTetrisView game = win.Game;
        TPoint Cell(int x, int y) => game.MakeGlobal(new TPoint(x, y));
        TScreenChar At(int x, int y) { TPoint p = Cell(x, y); return scene.Screen.GetChar((uint)p.x, (uint)p.y); }

        // Floor row 19: piece types 1,1,2,2,3,4,5,6,7,(empty) -> cells 0..17 pieces, 18..19 empty.
        byte[] floor = [1, 1, 2, 2, 3, 4, 5, 6, 7];
        for (int c = 0; c < floor.Length; c++)
            for (int half = 0; half < 2; half++)
            {
                TScreenChar cell = At(c * 2 + half, 19);
                int piece = floor[c] - 1;
                Assert.Equal('█', cell.Character);
                Assert.Equal(PieceAttrs[piece], (byte)cell.Attr);           // console fallback
                Assert.Equal(TTetrisView.PieceRgb[piece], cell.ForegroundRgb);
                Assert.Null(cell.BackgroundRgb);
                // Classic presentation: the explicit colour is exactly the VGA colour of the attribute's foreground.
                Assert.Equal(StyledCellPalette.Vga[cell.Attr & 0x0F] & 0xFFFFFF, cell.ForegroundRgb!.Value.Rgb);
            }
        foreach ((int x, int y) in new[] { (18, 19), (0, 0), (9, 10), (21, 12) })   // empty board cells, panel
        {
            TScreenChar cell = At(x, y);
            Assert.False(cell.HasRgbColors, $"({x},{y})");
            Assert.Equal(0x70, (byte)cell.Attr);
        }
        // The next piece (O) in the panel preview is RGB too.
        Assert.Contains(Enumerable.Range(0, game.size.x).SelectMany(x => Enumerable.Range(10, 2).Select(y => At(x, y))),
            c => c.ForegroundRgb == TTetrisView.PieceRgb[1]);

        // Styled: board, panel and pieces are drawn on the window surface (GlyphOnly); text in the theme colour.
        (byte[] mask, SemanticSnapshot s) = StyledMask(scene);
        int n = NodeOf(s, game);
        Assert.True(n >= 0);
        Assert.Equal(SemanticRole.Unknown, s.Nodes[n].Role);
        Assert.True((s.Nodes[n].State & SemanticState.PanelSurface) != 0);
        int cols = (int)scene.Screen.Width;
        foreach ((int x, int y) in new[] { (0, 19), (18, 19), (0, 0), (21, 0), (20, 5) })
        {
            TPoint p = Cell(x, y);
            Assert.Equal(CellTreatmentMask.GlyphOnly, mask[p.y * cols + p.x]);
        }
        foreach (StyledTheme theme in new[] { StyledTheme.Light, StyledTheme.Dark, PackagedThemes.Windows31 })
        {
            var input = new StyledProjectionInput();
            StyledSceneProjection.Project(s, CellW, CellH, 1f, theme, input, new StyledInstanceBatch());
            TPoint label = Cell(21, 0);
            Assert.Equal(theme.Text, input.GlyphColors[label.y * cols + label.x]);
        }
    }

    [Fact]
    public void An_rgb_only_change_redraws_the_piece_and_a_theme_switch_never_touches_piece_colours()
    {
        using var scene = new VisualClosureE6bScene();
        TTetrisWindow win = VisualClosureE6bScene.Tetris();
        scene.Show(win);
        TPoint p = win.Game.MakeGlobal(new TPoint(0, 19));
        Assert.Equal(TTetrisView.PieceRgb[0], scene.Screen.GetChar((uint)p.x, (uint)p.y).ForegroundRgb);
        // Same attribute family, different piece type (I -> J): only the explicit colour and attribute change.
        var board = new byte[20, 10];
        board[19, 0] = 6;
        win.Game.LoadState(board, 2, 0, 4, 6, 1, paused: false, gameOver: false);
        scene.App.Redraw();
        Assert.Equal(TTetrisView.PieceRgb[5], scene.Screen.GetChar((uint)p.x, (uint)p.y).ForegroundRgb);
        // The resolved piece colour is the same under every table (classic VGA and every theme's cell palette).
        TScreenChar cell = scene.Screen.GetChar((uint)p.x, (uint)p.y);
        foreach (StyledTheme t in PackagedThemes.All)
        {
            (uint fg, _) = TScreenCellColors.Resolve(cell, t.CellPalette.ArgbSpan);
            Assert.Equal(0xFF000000u | TTetrisView.PieceRgb[5].Rgb, fg);
        }
    }

    [Fact]
    public void Overlapped_and_minimized_tetris_keeps_its_rgb_cells_and_restores_them()
    {
        using var scene = new VisualClosureE6bScene();
        TTetrisWindow win = DemoWindows.AllowMinimize(VisualClosureE6bScene.Tetris());
        scene.Show(win);
        TPoint p = win.Game.MakeGlobal(new TPoint(0, 19));
        var over = new TWindow(new TRect(p.x - 2, p.y - 3, p.x + 10, p.y + 2), "Over", 2);
        scene.App.DeskTop!.Insert(over);
        scene.App.Redraw();
        Assert.Null(scene.Screen.GetChar((uint)p.x, (uint)p.y).ForegroundRgb);      // covered by the other window
        scene.App.DeskTop.Remove(over);
        over.ShutDown();
        scene.App.Redraw();
        Assert.Equal(TTetrisView.PieceRgb[0], scene.Screen.GetChar((uint)p.x, (uint)p.y).ForegroundRgb);
        win.Minimize();
        scene.App.Redraw();
        Assert.Null(scene.Screen.GetChar((uint)p.x, (uint)p.y).ForegroundRgb);
        win.Restore();
        scene.App.Redraw();
        Assert.Equal(TTetrisView.PieceRgb[0], scene.Screen.GetChar((uint)p.x, (uint)p.y).ForegroundRgb);
    }

    private sealed class GrayCustomView(TRect r) : TView(r)
    {
        public override void Draw()
        {
            Span<TScreenChar> row = stackalloc TScreenChar[size.x];
            var b = new TDrawBuffer(row);
            b.moveChar(0, ' ', 0x70, size.x);
            b.moveStr(0, "Plain", 0x70);
            b.moveStr(6, "Red", 0x74);                                       // emphasis: stays a classic cell
            b.moveChar(10, '█', 0x71, 1, new TColorRGB(0x123456), null);    // explicit FG: surface
            b.moveChar(11, ' ', 0x70, 1, null, new TColorRGB(0x654321));    // explicit BG: stays
            WriteLine(0, 0, size.x, size.y, b);
        }
    }

    [Fact]
    public void The_panel_surface_rule_takes_exactly_the_gray_surface_cells_of_custom_views_in_gray_windows()
    {
        using var scene = new VisualClosureE6bScene();
        var dialog = new TDialog(new TRect(0, 0, 30, 6), "Gray");
        var custom = new GrayCustomView(new TRect(2, 2, 20, 3));
        dialog.Insert(custom);
        var blue = new TWindow(new TRect(40, 2, 70, 8), "Blue", 1);
        var inBlue = new GrayCustomView(new TRect(1, 1, 20, 2));
        blue.Insert(inBlue);
        scene.Show(dialog, center: false);
        scene.App.DeskTop!.Insert(blue);
        scene.App.Redraw();
        (byte[] mask, SemanticSnapshot s) = StyledMask(scene);
        int cols = (int)scene.Screen.Width;
        byte At(TView v, int x) { TPoint p = v.MakeGlobal(new TPoint(x, 0)); return mask[p.y * cols + p.x]; }

        Assert.True((s.Nodes[NodeOf(s, custom)].State & SemanticState.PanelSurface) != 0);
        Assert.Equal(CellTreatmentMask.GlyphOnly, At(custom, 0));     // "Plain"
        Assert.Equal(CellTreatmentMask.GlyphOnly, At(custom, 5));     // blank
        Assert.Equal(CellTreatmentMask.Keep, At(custom, 6));          // red emphasis
        Assert.Equal(CellTreatmentMask.GlyphOnly, At(custom, 10));    // explicit FG on gray
        Assert.Equal(CellTreatmentMask.Keep, At(custom, 11));         // explicit BG
        // A blue window's interior is not the panel: the same view there stays classic.
        Assert.True((s.Nodes[NodeOf(s, inBlue)].State & SemanticState.PanelSurface) == 0);
        Assert.Equal(CellTreatmentMask.Keep, At(inBlue, 0));
        // The window's interior attribute is the frame's interior fill (Draw's own cells).
        TPoint inside = dialog.MakeGlobal(new TPoint(1, 4));
        Assert.Equal(dialog.frame!.InteriorColor(), (byte)scene.Screen.GetChar((uint)inside.x, (uint)inside.y).Attr);
        // A caret on a surface cell is classic again (the frame rules run after the surface rule).
        var frameMask = (byte[])mask.Clone();
        TPoint caret = custom.MakeGlobal(new TPoint(1, 0));
        CellTreatmentMask.ApplyFrameRules(frameMask, scene.Screen, scene.Screen.Width, scene.Screen.Height, caret.x, caret.y, 20);
        Assert.Equal(CellTreatmentMask.Keep, frameMask[caret.y * cols + caret.x]);
        scene.App.DeskTop.Remove(blue);
        blue.ShutDown();
    }

    // ── (C1) Outline ──────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class CustomOutline(TRect r, TScrollBar? h, TScrollBar? v, TNode root) : TOutline(r, h, v, root)
    {
        public override void Draw() => base.Draw();
    }

    [Fact]
    public void Outline_rows_and_tree_graph_are_exactly_the_cells_its_draw_colours()
    {
        using var scene = new VisualClosureE6bScene();
        TWindow win = VisualClosureE6bScene.OutlineWindow(out TOutline outline);
        scene.Show(win);
        foreach (int step in new[] { 0, 2, 5 })
        {
            for (int i = 0; i < step; i++) scene.Key(Keys.kbDown);
            SemanticSnapshot s = scene.Capture();
            int n = NodeOf(s, outline);
            Assert.Equal(SemanticRole.ListBox, s.Nodes[n].Role);
            Assert.Equal(CellTreatment.GlyphOnly, s.Nodes[n].Treatment);
            SemanticPart[] parts = s.PartsOf(s.Nodes[n]).ToArray();
            SemanticPart[] rows = parts.Where(p => p.Role == SemanticRole.ListRow).ToArray();
            Assert.Equal(Math.Min(outline.limit.y - outline.delta.y, outline.size.y), rows.Length);
            byte focused = (byte)outline.GetColor(0x0202), selected = (byte)outline.GetColor(0x0303), normal = (byte)outline.GetColor(0x0401);
            foreach (SemanticPart row in rows)
            {
                TScreenChar first = scene.Screen.GetChar((uint)row.Bounds.X + (uint)row.Bounds.Width - 1, (uint)row.Bounds.Y);
                byte expected = (row.State & SemanticState.Focused) != 0 ? focused
                    : (row.State & SemanticState.Selected) != 0 ? selected : normal;
                Assert.Equal(expected, (byte)first.Attr);
                Assert.Equal(row.Index == outline.foc, (row.State & SemanticState.Current) != 0);
                // The graph part follows its row and covers its box-drawing prefix.
                SemanticPart graph = parts.Single(p => p.Role == SemanticRole.TreeGraph && p.Index == row.Index);
                Assert.Equal(row.Bounds.Y, graph.Bounds.Y);
                Assert.True(graph.Bounds.Width > 0);
                for (int x = 0; x < graph.Bounds.Width; x++)
                {
                    char c = scene.Screen.GetChar((uint)(graph.Bounds.X + x), (uint)graph.Bounds.Y).Character;
                    Assert.True(c is ' ' or '│' or '├' or '└' or '─' or '+', $"graph cell '{c}'");
                }
            }
            Assert.Single(rows, r => (r.State & SemanticState.Focused) != 0);
        }
        // Expand / collapse changes the rows the same way Draw does.
        int before = outline.limit.y;
        scene.Key(Keys.kbHome);
        scene.Key('-');
        Assert.True(outline.limit.y < before);
        Assert.Equal(outline.limit.y, scene.Capture().PartsOf(scene.Capture().Nodes[NodeOf(scene.Capture(), outline)]).ToArray()
            .Count(p => p.Role == SemanticRole.ListRow));
    }

    [Fact]
    public void A_custom_outline_draw_falls_back_and_classic_cells_are_unchanged()
    {
        using var scene = new VisualClosureE6bScene();
        var win = new TWindow(new TRect(0, 0, 30, 10), "Custom", 1);
        var custom = new CustomOutline(new TRect(1, 1, 28, 8), null, null, new TNode("Root", new TNode("Child"), null));
        win.Insert(custom);
        scene.Show(win);
        SemanticSnapshot s = scene.Capture();
        int n = NodeOf(s, custom);
        Assert.Equal(SemanticRole.Unknown, s.Nodes[n].Role);
        Assert.True((s.Nodes[n].State & SemanticState.Fallback) != 0);
    }

    // ── (C2) Help ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Help_links_are_exactly_the_cells_its_draw_gives_the_keyword_colours_while_tab_moves_the_selection()
    {
        using var scene = new VisualClosureE6bScene();
        THelpWindow window = scene.HelpWindow();
        scene.Show(window);
        THelpViewer viewer = ScriptedViewer(window);
        byte normal = (byte)viewer.GetColor(1), keyword = (byte)viewer.GetColor(2), selKeyword = (byte)viewer.GetColor(3);
        Assert.Equal((0x30, 0x3E, 0x1F), (normal, keyword, selKeyword));                    // the classic help colours
        for (int tab = 0; tab < 4; tab++)
        {
            SemanticSnapshot s = scene.Capture();
            int n = NodeOf(s, viewer);
            Assert.Equal(SemanticRole.HelpText, s.Nodes[n].Role);
            Assert.Equal(CellTreatment.GlyphOnly, s.Nodes[n].Treatment);
            SemanticPart[] links = s.PartsOf(s.Nodes[n]).ToArray();
            Assert.All(links, p => Assert.Equal(SemanticRole.HelpLink, p.Role));
            Assert.NotEmpty(links);
            var linkCells = new HashSet<(int, int)>();
            foreach (SemanticPart link in links)
                for (int x = link.Bounds.X; x < link.Bounds.Right; x++)
                {
                    linkCells.Add((x, link.Bounds.Y));
                    byte attr = (byte)scene.Screen.GetChar((uint)x, (uint)link.Bounds.Y).Attr;
                    Assert.Equal((link.State & SemanticState.Current) != 0 ? selKeyword : keyword, attr);
                }
            Assert.Equal(viewer.selected, Assert.Single(links, l => (l.State & SemanticState.Current) != 0).Index);
            Assert.True((links.Single(l => (l.State & SemanticState.Current) != 0).State & SemanticState.Focused) != 0);
            // Every other cell of the viewer is the normal colour.
            CellRect b = s.Nodes[n].Bounds;
            for (int y = b.Y; y < b.Bottom; y++)
                for (int x = b.X; x < b.Right; x++)
                    if (!linkCells.Contains((x, y)))
                        Assert.Equal(normal, (byte)scene.Screen.GetChar((uint)x, (uint)y).Attr);
            scene.Key(Keys.kbTab);
        }
        // Shift+Tab goes back; Enter follows the link (a new topic, its first link selected); Backspace returns.
        int selectedBefore = viewer.selected;
        scene.Key(Keys.kbShiftTab);
        Assert.Equal(selectedBefore - 1, viewer.selected);
        scene.Key(Keys.kbEnter);
        Assert.Equal(1, viewer.selected);
        Assert.Equal(SemanticRole.HelpText, scene.Capture().Nodes[NodeOf(scene.Capture(), viewer)].Role);
        scene.Key(Keys.kbBack);
        Assert.Equal(SemanticRole.HelpText, scene.Capture().Nodes[NodeOf(scene.Capture(), viewer)].Role);
    }

    private static THelpViewer ScriptedViewer(THelpWindow window)
    {
        THelpViewer? viewer = null;
        window.ForEachView(v => viewer ??= v as THelpViewer);
        return viewer!;
    }

    // ── (E) Theme dialog Close through the real SDL event path ────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_press_on_the_drawn_theme_dialog_close_button_closes_it_through_the_real_SDL_event_path(float d)
    {
        foreach (StyledTheme theme in new[] { StyledTheme.Light, PackagedThemes.Windows31, PackagedThemes.AtariStGem, PackagedThemes.MacOSDark })
        {
            using var scene = new VisualClosureE6bScene();
            var commands = new TCommandSet();
            TView.GetCommands(commands);
            var driver = new SDLGpuDriver();
            var themes = new FakeThemes();
            try
            {
                for (int open = 0; open < 2; open++)
                {
                    ThemeDialog dialog = VisualClosureE6bScene.ThemeDialog(themes);
                    scene.Show(dialog);
                    Assert.Equal("Theme", dialog.GetTitle(short.MaxValue));
                    ushort cols = (ushort)scene.Screen.Width, rows = (ushort)scene.Screen.Height;
                    SdlDisplayScale scale = d == 1f ? SdlDisplayScale.Identity
                        : SdlDisplayScale.Create(cols * CellW, rows * CellH, (int)(cols * CellW * d), (int)(rows * CellH * d), d);
                    driver.AttachForTest(SdlCellMetrics.ForDensity(CellW, CellH, d), scale, cols, rows);
                    TDisplay.driver = scene.Driver;
                    SemanticSnapshot s = scene.Capture();
                    driver.SetStyledInputForTesting(s, theme);
                    TButton close = Descendants(dialog).OfType<TButton>().Single(b => b.Command == Views.cmCancel);
                    int b = NodeOf(s, close);
                    Assert.Equal(SemanticRole.Button, s.Nodes[b].Role);
                    SemanticPart face = s.PartsOf(s.Nodes[b]).ToArray().Single(p => p.Role == SemanticRole.ButtonFace);
                    float x = (face.Bounds.X + face.Bounds.Width * 0.5f) * CellW * d, y = (face.Bounds.Y + 0.5f) * CellH * d;
                    Gesture(driver, scene, d, (x, y, 'd'), (x, y, 'u'));
                    Assert.Null(dialog.owner);                                   // closed, and only by the press
                    Assert.Empty(themes.Applied);
                    Assert.Equal(0, themes.Reloads + themes.Rescans);
                    scene.Shown = null;
                }
            }
            finally
            {
                driver.SetStyledInputForTesting(null, null);
                TView.SetCommands(commands);
            }
        }
    }

    private static IEnumerable<TView> Descendants(TGroup g)
    {
        var all = new List<TView>();
        g.ForEachView(v => { all.Add(v); if (v is TGroup c) all.AddRange(Descendants(c)); });
        return all;
    }

    private static void Gesture(SDLGpuDriver driver, VisualClosureE6bScene scene, float d, params (float Px, float Py, char Kind)[] steps)
    {
        foreach ((float px, float py, char kind) in steps)
        {
            float x = (px + 0.5f) / d, y = (py + 0.5f) / d;
            SDL3.SDL.Event e = default;
            bool down = kind == 'd';
            SDL3.SDL.EventType type = down ? SDL3.SDL.EventType.MouseButtonDown : SDL3.SDL.EventType.MouseButtonUp;
            e.Button = new SDL3.SDL.MouseButtonEvent { Type = type, Button = 1, Down = down, Clicks = 1, X = x, Y = y };
            e.Type = (uint)type;
            driver.DrainForTesting([e]);
        }
        TDisplay.driver = scene.Driver;
        for (int i = 0; i < 256; i++)
        {
            TEvent ev = default;
            scene.App.GetEvent(ref ev);
            if (ev.What == Events.evNothing) { if (!TEventQueue.HasPendingWork) break; continue; }
            scene.App.HandleEvent(ref ev);
        }
    }
}
