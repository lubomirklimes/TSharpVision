using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// A deterministic stand-in for the SDL_ttf UI text rasteriser: every character is 7 px wide, a line is 20 px high with
/// its baseline at row 15, and every request is recorded (privacy and "drawn once" checks).
/// </summary>
internal sealed class FakeTextRasterizer : IStyledTextRasterizer
{
    public const int CharWidth = 7;
    public readonly List<string> Requests = new();
    public readonly List<(string Text, StyledFontWeight Weight)> Runs = new();
    public int TextLineHeight => 20;
    public int TextBaseline => 15;

    public StyledTextRaster? RasterizeText(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength)
    {
        Requests.Add(text);
        Runs.Add((text, weight));
        int width = text.Length * CharWidth;
        bool ellipsized = maxWidth > 0 && width > maxWidth;
        if (ellipsized) width = maxWidth;
        var rgba = new byte[width * TextLineHeight * 4];
        for (int i = 3; i < rgba.Length; i += 4) rgba[i - 3] = rgba[i - 2] = rgba[i - 1] = rgba[i] = 255;
        int hk0 = hotkeyOffset >= 0 && hotkeyLength > 0 ? hotkeyOffset * CharWidth : -1;
        int hk1 = hk0 >= 0 ? (hotkeyOffset + hotkeyLength) * CharWidth : -1;
        if (hk1 > width) hk0 = hk1 = -1;
        return new StyledTextRaster(rgba, width, TextLineHeight, TextBaseline, [], hk0, hk1, ellipsized);
    }
}

/// <summary>
/// TV20d device-free tests: painter-order compositing and rounded-corner backdrops (randomised windows), overlay shadows,
/// the UI text policy (drawn once, from the model, never a secret), theme glyph colours, the bounded text cache, hover,
/// the styled caret, and Checkpoint D (classic vs styled presentation never changes cells or event outcomes).
/// </summary>
[Collection("SDL initialization")]
public sealed unsafe class StyledModernDialogTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    internal static (StyledInstanceBatch Batch, StyledProjectionInput Input, FakeTextRasterizer Text, StyledTextAtlas Atlas)
        Project(SemanticSnapshot s, StyledTheme theme, int hoverX = -1, int hoverY = -1)
    {
        var raster = new FakeTextRasterizer();
        var atlas = new StyledTextAtlas(raster);
        var input = new StyledProjectionInput { Text = atlas, HoverX = hoverX, HoverY = hoverY };
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
        input.Owners = owners;
        var batch = new StyledInstanceBatch();
        StyledSceneProjection.Project(s, CellW, CellH, 1f, theme, input, batch);
        return (batch, input, raster, atlas);
    }

    // ── A CPU oracle of the underlay: opaque rounded rectangles composited in order at one pixel centre ──────────────

    internal static uint UnderlayColorAt(StyledInstanceBatch batch, float px, float py)
    {
        uint color = 0;
        foreach (StyledShapeInstance i in batch.Underlay)
        {
            if (i.ShapeKind != StyledShapeKind.RoundedRect || i.FillA != 255) continue;   // shadows and tints: decoration
            if (px < i.ClipX0 || px >= i.ClipX1 || py < i.ClipY0 || py >= i.ClipY1) continue;
            float cx = (i.X0 + i.X1) * 0.5f, cy = (i.Y0 + i.Y1) * 0.5f;
            float hx = (i.X1 - i.X0) * 0.5f, hy = (i.Y1 - i.Y0) * 0.5f;
            float r = Math.Min(i.Radius, Math.Min(hx, hy));
            float qx = Math.Abs(px - cx) - hx + r, qy = Math.Abs(py - cy) - hy + r;
            float dist = MathF.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - r;
            if (dist > -0.5f) continue;   // strictly inside (no anti-aliased edge pixels)
            color = i.Border > 0 && dist > -i.Border - 0.5f ? i.StrokeRgba : i.FillRgba;
        }
        return color;
    }

    /// <summary>The topmost node painted before <paramref name="before"/> whose painter clip holds the cell.</summary>
    private static int PaintedBelow(SemanticSnapshot s, StyledProjectionInput input, int before, int x, int y)
    {
        for (int n = before - 1; n >= 0; n--)
            if (input.PainterClips[n].Contains(x, y)) return n;
        return -1;
    }

    private static int WindowOf(SemanticSnapshot s, int n)
    {
        for (int i = n; i >= 0; i = s.Nodes[i].Parent)
            if (s.Nodes[i].Role is SemanticRole.Window or SemanticRole.Dialog) return i;
        return -1;
    }

    [Fact]
    public void Rounded_corners_reveal_what_was_painted_below_for_three_and_more_randomly_placed_windows()
    {
        var rng = new Random(20_2611);
        int checkedCorners = 0, overWindows = 0;
        for (int round = 0; round < 12; round++)
        {
            using var scene = new StyledTestScene(80, 25);
            int windows = 3 + round % 3;
            for (int w = 0; w < windows; w++)
            {
                int x = rng.Next(0, 60), y = rng.Next(0, 16), width = rng.Next(12, 30), height = rng.Next(6, 12);
                var win = new TWindow(new TRect(x, y, x + width, y + height), $"W{w}", (ushort)(w + 1));
                win.Insert(new TStaticText(new TRect(2, 2, Math.Max(3, width - 2), 3), "text"));
                scene.App.DeskTop!.Insert(win);
            }
            scene.App.Redraw();
            SemanticSnapshot s = scene.Capture();
            var (batch, input, _, _) = Project(s, StyledTheme.Light);
            ReadOnlySpan<SemanticNode> nodes = s.Nodes;
            for (int f = 0; f < nodes.Length; f++)
            {
                if (nodes[f].Role != SemanticRole.Frame) continue;
                CellRect b = nodes[f].Bounds;
                // The two top corners (the bottom ones carry the window's own soft shadow under the panel).
                foreach ((int cx, int cy, float px, float py) in new[] { (b.X, b.Y, b.X * CellW + 0.5f, b.Y * CellH + 0.5f),
                             (b.Right - 1, b.Y, b.Right * CellW - 0.5f, b.Y * CellH + 0.5f) })
                {
                    if (cx < 0 || cy < 0 || cx >= s.Columns || cy >= s.Rows) continue;
                    if (input.Owners[cy * s.Columns + cx] != f) continue;               // the corner is visible
                    int window = WindowOf(s, f);
                    int below = PaintedBelow(s, input, window, cx, cy);
                    if (below < 0) continue;
                    uint expected;
                    if (nodes[below].Role == SemanticRole.Background) expected = StyledTheme.Light.Desktop;
                    else if (nodes[below].Role == SemanticRole.Frame)
                    {
                        CellRect lb = nodes[below].Bounds;
                        // Only the lower window's plain interior (not its own edge cells or title row).
                        if (cx <= lb.X || cx >= lb.Right - 1 || cy <= lb.Y || cy >= lb.Bottom - 1) continue;
                        expected = StyledTheme.Light.Panel;
                        overWindows++;
                    }
                    else continue;
                    uint actual = UnderlayColorAt(batch, px, py);
                    Assert.True(expected == actual,
                        $"round {round}: corner {cx},{cy} of frame {f} shows {actual:X8}, expected {expected:X8} (below: {nodes[below].Role} {below})");
                    checkedCorners++;
                }
            }
        }
        Assert.True(checkedCorners >= 30, $"{checkedCorners} corners checked");
        Assert.True(overWindows >= 3, $"{overWindows} corners over another window");
    }

    [Fact]
    public void Every_cell_is_painted_opaque_and_frames_and_menus_have_no_surface_of_their_own()
    {
        using var scene = new ModernDialogScene().Populate();
        scene.OpenFileMenu();
        SemanticSnapshot s = scene.Capture();
        var (batch, input, _, _) = Project(s, StyledTheme.Dark);
        for (int y = 0; y < s.Rows; y++)
            for (int x = 0; x < s.Columns; x++)
            {
                uint c = UnderlayColorAt(batch, x * CellW + CellW * 0.5f, y * CellH + CellH * 0.5f);
                Assert.True(c != 0 && (c & 0xFF) == 0xFF, $"cell {x},{y} has no opaque underlay");
            }
        // Window frames and menu boxes: no rectangle fills their painter clip (their corners stay transparent).
        for (int n = 0; n < s.Nodes.Length; n++)
        {
            if (s.Nodes[n].Role is not (SemanticRole.Frame or SemanticRole.Menu)) continue;
            Assert.Null(StyledSceneProjection.SurfaceOf(s, n, StyledTheme.Dark));
            CellRect pc = input.PainterClips[n];
            foreach (StyledShapeInstance i in batch.Underlay)
                Assert.False(i.ShapeKind == StyledShapeKind.RoundedRect && i.Radius == 0 && i.X0 == pc.X * CellW
                    && i.Y0 == pc.Y * CellH && i.X1 == pc.Right * CellW && i.Y1 == pc.Bottom * CellH && i.FillRgba == StyledTheme.Dark.Desktop,
                    $"{s.Nodes[n].Role} {n} has a desktop surface fill");
        }
    }

    [Fact]
    public void Window_shadows_are_overlays_over_lower_cells_only()
    {
        using var scene = new ModernDialogScene().Populate();
        scene.OpenFileMenu();
        SemanticSnapshot s = scene.Capture();
        var (batch, input, _, _) = Project(s, StyledTheme.Light);
        var shadowed = new List<int>();
        for (int n = 0; n < s.Nodes.Length; n++)
            if (s.Nodes[n].Role is SemanticRole.Window or SemanticRole.Dialog or SemanticRole.Menu
                && (s.Nodes[n].State & SemanticState.Shadowed) != 0) shadowed.Add(n);
        Assert.True(shadowed.Count >= 4, $"{shadowed.Count} shadowed windows/menus");
        int shadows = 0;
        foreach (StyledShapeInstance i in batch.Overlay)
        {
            if (i.ShapeKind != StyledShapeKind.Shadow) continue;
            shadows++;
            // The window this shadow belongs to: the one whose bounds its shape lies over.
            int owner = shadowed.Last(n => s.Nodes[n].Bounds.Contains((int)(i.X0 / CellW), (int)(i.Y0 / CellH)));
            for (int y = (int)i.ClipY0 / CellH; y < (int)i.ClipY1 / CellH; y++)
                for (int x = (int)i.ClipX0 / CellW; x < (int)i.ClipX1 / CellW; x++)
                {
                    int cellOwner = input.Owners[y * s.Columns + x];
                    Assert.True(cellOwner < owner, $"shadow of node {owner} over cell {x},{y} owned by {cellOwner} (not below it)");
                }
        }
        Assert.True(shadows > 10, $"{shadows} overlay shadow runs");
    }

    [Fact]
    public void Text_roles_are_drawn_once_from_the_model_and_a_secret_never_reaches_the_text_path()
    {
        using var scene = new ModernDialogScene().Populate();
        scene.OpenFileMenu();
        SemanticSnapshot s = scene.Capture();
        var (batch, input, raster, atlas) = Project(s, StyledTheme.Light);

        // Text roles keep their model Replace with the text path, GlyphOnly without it (TV20c-2), never raised.
        var withText = new byte[s.Columns * s.Rows];
        var without = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, withText, textAvailable: true);
        CellTreatmentMask.BuildStyled(s, without, textAvailable: false);
        var model = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, model);
        Assert.Equal(model, withText);
        for (int i = 0; i < model.Length; i++) Assert.True(without[i] <= model[i]);

        // Every title, label, caption, cluster item, menu and status item was requested; each distinct run once.
        foreach (string expected in new[] { "Preferences", "Recent files", "Notes", "Name", "Email", "Password", "Options",
                     "Auto save", "Show line numbers", "Word wrap", "Light", "Dark", "System default", "Font", "Preview",
                     "Cloud sync", "Help", "OK", "Cancel", "File", "Edit", "View", "New", "Open...", "Save", "Exit", "Ctrl+N",
                     "F1 Help", "Alt+X Exit" })
            Assert.Contains(expected, raster.Requests);
        Assert.Equal(raster.Requests.Count, atlas.Count);       // no run rasterised twice
        int quads = batch.TextCount;
        Assert.True(quads >= raster.Requests.Count, $"{quads} text quads");

        // Privacy: the password never reaches the text path, the atlas or a glyph colour lookup key.
        foreach (string r in raster.Requests)
        {
            Assert.DoesNotContain(ModernDialogScene.Secret, r);
            Assert.DoesNotContain("Ada Lovelace", r);      // editable values stay cell glyphs
        }
        int passwordNode = s.Nodes.ToArray().ToList().FindIndex(n => n.Role == SemanticRole.InputLine && (n.State & SemanticState.Masked) != 0);
        Assert.True(passwordNode >= 0);
        Assert.Null(s.Nodes[passwordNode].Content!.Value);

        // Every text quad lies inside one visible rectangle of a node (clip = a visible cell rectangle).
        var visible = new HashSet<(float, float, float, float)>();
        foreach (SemanticNode n in s.Nodes)
        {
            foreach (CellRect r in s.VisibleOf(n)) visible.Add((r.X * CellW, r.Y * CellH, r.Right * CellW, r.Bottom * CellH));
            foreach (SemanticPart p in s.PartsOf(n))
                foreach (CellRect r in s.VisibleOf(p)) visible.Add((r.X * CellW, r.Y * CellH, r.Right * CellW, r.Bottom * CellH));
        }
        foreach (StyledTextQuad q in batch.Text) Assert.Contains((q.ClipX0, q.ClipY0, q.ClipX1, q.ClipY1), visible);
    }

    [Fact]
    public void Text_cache_is_theme_independent_bounded_and_resets_when_full()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var raster = new FakeTextRasterizer();
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(raster) };
        uint cols = s.Screen().Width, rows = s.Screen().Height;
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        int first = raster.Requests.Count;
        Assert.True(first > 20);
        // Theme switch: a new projection, no new raster (runs are coverage, tinted when drawn).
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Dark, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(2, state.Projections);
        Assert.Equal(first, raster.Requests.Count);
        // Same scene, same theme: the projection is reused.
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Dark, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(2, state.Projections);
        // Text change: one new run.
        scene.Notes.title = "Discard";
        scene.App.Redraw();
        SemanticSnapshot s2 = scene.Capture();
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s2, StyledTheme.Dark, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(first + 1, raster.Requests.Count);
        Assert.Equal("Discard", raster.Requests[^1]);

        // A tiny atlas fills up: the frame resets it once and projects again; generation moves, nothing is lost.
        var smallRaster = new FakeTextRasterizer();
        var small = new StyledTextAtlas(smallRaster, width: 256, height: 60);
        var smallState = new TerminalGpuPipeline.StyledCpuState { Text = small };
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, smallState));
        Assert.True(smallState.TextResets >= 1);
        Assert.True(small.Generation >= 1);
        Assert.True(small.Count <= StyledTextAtlas.MaxEntries);
        Assert.True(smallState.DroppedTextRuns > 0, "a 256x60 atlas cannot hold every run of this dialog");
    }

    [Fact]
    public void Theme_glyph_colours_replace_classic_attributes_in_GlyphOnly_cells_even_under_a_cell_shadow()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        uint cols = s.Screen().Width, rows = s.Screen().Height;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Dark, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        // The email field's text cells: GlyphOnly, theme field text colour.
        TPoint e = scene.Email.MakeGlobal(new TPoint(1, 0));
        int cell = e.y * (int)cols + e.x;
        Assert.Equal(CellTreatmentMask.GlyphOnly, state.FrameMask[cell]);
        Assert.Equal(StyledTheme.Dark.FieldText, state.GlyphColors[cell]);

        // Dim that cell the way a classic shadow does (attribute 0x08) and build the vertices: the glyph keeps the theme colour.
        ScreenBuffer cells = Copy(scene.Screen);
        TScreenChar c = cells.GetChar((uint)e.x, (uint)e.y);
        cells.SetChar((uint)e.x, (uint)e.y, new TScreenChar(c.Character, (TColorAttr)0x08));
        using var atlas = new TerminalAtlas(CellW, CellH);
        var bg = new TerminalGpuPipeline.BgVertex[(cols * rows + 1) * 6];
        var glyph = new TerminalGpuPipeline.GlyphVertex[cols * rows * 6];
        int bgCount, glyphCount;
        uint[] palette = GpuPhysicalPalette.Default.Argb.ToArray();
        fixed (TerminalGpuPipeline.BgVertex* pb = bg)
        fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
            TerminalGpuPipeline.BuildVertices(pb, pg, cells, cols, rows, CellW, CellH, -1, -1, 0,
                new StyledClassicParityTests.Glyphs(), atlas, out bgCount, out glyphCount, 3, palette, skipLeads: true,
                state.FrameMask, state.GlyphColors);
        float nx = e.x * CellW * (2f / (cols * CellW)) - 1f, ny = 1f - e.y * CellH * (2f / (rows * CellH));
        var quad = glyph[..glyphCount].First(v => Math.Abs(v.X - nx) < 1e-4 && Math.Abs(v.Y - ny) < 1e-4);
        uint fieldText = StyledTheme.Dark.FieldText;
        Assert.Equal(((byte)(fieldText >> 24), (byte)(fieldText >> 16), (byte)(fieldText >> 8)), (quad.R, quad.G, quad.B));

        // Without glyph colours (classic and the TV20c-2 path) the build is unchanged: empty colours = byte-identical.
        var bg2 = new TerminalGpuPipeline.BgVertex[(cols * rows + 1) * 6];
        var glyph2 = new TerminalGpuPipeline.GlyphVertex[cols * rows * 6];
        var glyph3 = new TerminalGpuPipeline.GlyphVertex[cols * rows * 6];
        int g2, g3;
        fixed (TerminalGpuPipeline.BgVertex* pb = bg2)
        fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph2)
            TerminalGpuPipeline.BuildVertices(pb, pg, cells, cols, rows, CellW, CellH, -1, -1, 0,
                new StyledClassicParityTests.Glyphs(), atlas, out _, out g2, 3, palette, skipLeads: true, state.FrameMask);
        fixed (TerminalGpuPipeline.BgVertex* pb = bg2)
        fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph3)
            TerminalGpuPipeline.BuildVertices(pb, pg, cells, cols, rows, CellW, CellH, -1, -1, 0,
                new StyledClassicParityTests.Glyphs(), atlas, out _, out g3, 3, palette, skipLeads: true, state.FrameMask, default);
        Assert.Equal(g2, g3);
        Assert.True(glyph2.AsSpan(0, g2).SequenceEqual(glyph3.AsSpan(0, g3)));
    }

    [Fact]
    public void Styled_caret_in_a_focused_field_scene_owned_caret_on_a_cluster_classic_caret_elsewhere()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        uint cols = s.Screen().Width, rows = s.Screen().Height;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };

        (int cx, int cy, ushort type) = scene.Caret();
        Assert.True(cx >= 0, "the name field shows a caret");
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, cx, cy, type, state));
        Assert.True(state.StyledCaret);
        Assert.Equal(CellTreatmentMask.GlyphOnly, state.FrameMask[cy * (int)cols + cx]);
        StyledShapeInstance caret = state.Batch.Overlay[^1];
        Assert.Equal(StyledTheme.Light.Caret, caret.FillRgba);
        Assert.Equal(cx * CellW, caret.X0);

        // A cluster's mark: the scene owns the cell (Replace kept, no caret bar: the focus ring shows focus).
        scene.Dialog.SetCurrent(scene.Options, TView.selectMode.normalSelect);
        scene.App.Redraw();
        s = scene.Capture();
        (cx, cy, type) = scene.Caret();
        Assert.True(cx >= 0);
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, cx, cy, type, state));
        Assert.False(state.StyledCaret);
        Assert.Equal(CellTreatmentMask.Replace, state.FrameMask[cy * (int)cols + cx]);
        Assert.NotEqual(StyledTheme.Light.Caret, state.Batch.Overlay[^1].FillRgba);

        // A cursor over a cell the scene does not own (the desktop is Replace, so use a GlyphOnly static text): classic.
        TPoint t = new(scene.Notes.origin.x + 3, scene.Notes.origin.y + 3);
        int at = t.y * (int)cols + t.x;
        Assert.Equal(CellTreatmentMask.GlyphOnly, state.SceneMask[at]);
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, t.x, t.y, 20, state));
        Assert.Equal(CellTreatmentMask.Keep, state.FrameMask[at]);
    }

    [Fact]
    public void Hover_is_resolved_from_the_scene_and_changes_only_presentation()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        TPoint cancel = scene.Cancel.MakeGlobal(new TPoint(4, 0));
        TPoint cancel2 = scene.Cancel.MakeGlobal(new TPoint(6, 0));
        TPoint label = scene.Dialog.MakeGlobal(new TPoint(4, 2));
        var onCancel = SDLGpuDriver.FindStyledHoverTarget(s, cancel.x, cancel.y);
        Assert.False(onCancel.IsNone);
        Assert.Equal(onCancel, SDLGpuDriver.FindStyledHoverTarget(s, cancel2.x, cancel2.y));   // same target: no present
        Assert.True(SDLGpuDriver.FindStyledHoverTarget(s, label.x, label.y).IsNone);           // a label is not hoverable
        Assert.True(SDLGpuDriver.FindStyledHoverTarget(s, 0, 5).IsNone);                        // the desktop

        ScreenBuffer before = Copy(scene.Screen);
        var normal = Project(s, StyledTheme.Light);
        var hovered = Project(s, StyledTheme.Light, cancel.x, cancel.y);
        Assert.Contains(hovered.Batch.Underlay.ToArray(), i => i.FillRgba == StyledTheme.Light.ButtonHover);
        Assert.DoesNotContain(normal.Batch.Underlay.ToArray(), i => i.FillRgba == StyledTheme.Light.ButtonHover);
        AssertSame(before, scene.Screen);
    }

    // ── Checkpoint D: classic vs styled presentation of the same scripted input ──────────────────────────────────────

    private static TEvent Key(ushort code, char ch = '\0')
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan.charCode = (byte)ch;
        if (ch >= ' ') ev.keyDown.text = ch.ToString();
        return ev;
    }

    private static string RunScript(bool styled, out ScreenBuffer finalCells, out List<string> trace)
    {
        using var scene = new ModernDialogScene().Populate();
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        trace = new List<string>();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        var script = new List<TEvent>
        {
            Key(Keys.kbEnd), Key(Keys.kbBack), Key(Keys.kbBack), Key('x', 'x'),
            Key(Keys.kbTab), Key(Keys.kbTab), Key(Keys.kbTab),            // name → email → password → options
            Key(Keys.kbDown), Key(' ', ' '),                               // check "Show line numbers"
            Key(Keys.kbDown), Key(' ', ' '),                               // check "Word wrap"
            Key(Keys.kbTab), Key(Keys.kbDown), Key(Keys.kbDown),            // theme → System default
            Key(Keys.kbTab), Key(Keys.kbDown), Key(Keys.kbDown), Key(Keys.kbDown), Key(Keys.kbDown),   // font list scrolls
        };
        foreach (TEvent e in script)
        {
            TEvent ev = e;
            scene.App.HandleEvent(ref ev);
            scene.App.Redraw();
            if (styled)
            {
                // What the styled driver does per frame: capture, project, mask — none of it may touch the views.
                SemanticSnapshot snap = scene.Capture();
                (int cx, int cy, ushort type) = scene.Caret();
                Assert.True(TerminalGpuPipeline.PrepareStyledCpu(snap, StyledTheme.Dark, scene.Screen, cols, rows, CellW, CellH, 1f,
                    cx, cy, type, state));
            }
            TView? focused = scene.Dialog.current;
            trace.Add($"{focused?.GetType().Name}|{scene.Name.Data}|{scene.Options.value}|{scene.Theme.value}|{scene.Fonts.focused}|{scene.Fonts.topItem}|{scene.FontsBar.value}");
        }
        finalCells = Copy(scene.Screen);
        return string.Join("\n", trace);
    }

    [Fact]
    public void Same_view_tree_and_input_sequence_give_identical_cells_focus_and_values_in_classic_and_styled()
    {
        string classic = RunScript(styled: false, out ScreenBuffer classicCells, out List<string> classicTrace);
        string styled = RunScript(styled: true, out ScreenBuffer styledCells, out _);
        Assert.Equal(classic, styled);
        AssertSame(classicCells, styledCells);
        // The script really changed state (not a vacuous comparison).
        Assert.Equal("TListBox|Ada Lovelax|7|2|4|0|4", classicTrace[^1]);
        Assert.Contains("TListBox", classicTrace[^1]);
        Assert.NotEqual(classicTrace[0], classicTrace[^1]);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private static ScreenBuffer Copy(ScreenBuffer s)
    {
        var copy = new ScreenBuffer((ushort)s.Width, (ushort)s.Height);
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) copy.SetChar(x, y, s.GetChar(x, y));
        return copy;
    }

    private static void AssertSame(ScreenBuffer a, ScreenBuffer b)
    {
        Assert.Equal(a.Width, b.Width);
        Assert.Equal(a.Height, b.Height);
        for (uint y = 0; y < a.Height; y++)
            for (uint x = 0; x < a.Width; x++)
                Assert.True(a.GetChar(x, y).Equals(b.GetChar(x, y)), $"cell {x},{y} differs");
    }
}

internal static class SnapshotTestExtensions
{
    public static (uint Width, uint Height) Screen(this SemanticSnapshot s) => ((uint)s.Columns, (uint)s.Rows);
}
