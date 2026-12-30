using TSharpVision.CodeEditor;
using TSharpVision.CodeEditor.Syntax;
using TSharpVision.CodeEditor.Syntax.TextMate;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.HexView;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using TSharpVision.TableView;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.ExtensionViewsR3cScene;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>Views of an application that describe themselves (<see cref="TView.DescribeSurface"/>), in the themes.</summary>
[Collection("SDL initialization")]
public sealed class CustomSurfaceTests
{
    private static readonly string[] ThemeIds = ["modern-light", "modern-dark"];
    public static TheoryData<string> Themes => [.. ThemeIds];

    private sealed class Described(TRect bounds, byte attribute, Action<SurfaceDescription>? describe, char glyph = 'x') : TView(bounds)
    {
        public Action<SurfaceDescription>? Describe = describe;
        public TColorRGB? Rgb;

        public override void Draw()
        {
            Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
            var b = new TDrawBuffer(row);
            b.moveChar(0, glyph, attribute, size.x, Rgb, null);
            WriteLine(0, 0, size.x, size.y, b);
        }

        protected override void DescribeSurface(SurfaceDescription surface) => Describe?.Invoke(surface);
    }

    private static CustomSurfacesScreen Open(VisualClosureE6bScene scene)
    {
        var screen = new CustomSurfacesScreen(scene.App.GetExtent());
        scene.App.Insert(screen);
        screen.Select();
        scene.App.Redraw();
        return screen;
    }

    // The state of the bar while its first menu is open, without the modal loop that opens it.
    private static void OpenFirst(TMenuBar bar) =>
        typeof(TMenuView).GetProperty(nameof(TMenuView.Current))!.SetValue(bar, bar.Menu!.Items);

    private static (int X, int Y) Place(TView view, int x, int y)
    {
        TPoint p = view.MakeGlobal(new TPoint(x, y));
        return (p.x, p.y);
    }

    private static (uint Ink, uint Paper) At(Frame frame, TView view, int x, int y)
    {
        (int gx, int gy) = Place(view, x, y);
        Assert.Equal(CellTreatmentMask.GlyphOnly, frame.Treatment(gx, gy));
        return frame.At(gx, gy);
    }

    private static int Find(VisualClosureE6bScene scene, TView view, string text, int row = 0)
    {
        (int x0, int y) = Place(view, 0, row);
        string line = string.Concat(Enumerable.Range(0, view.size.x).Select(i => scene.Screen.GetChar((uint)(x0 + i), (uint)y).Character));
        int at = line.IndexOf(text, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{text}' in '{line}'");
        return at;
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Custom_bars_look_like_the_bars_of_the_theme(string id)
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        StyledTheme theme = Theme(id);
        var frame = new Frame(scene, theme);
        int file = Find(scene, screen.Bar, "File"), search = Find(scene, screen.Bar, "Search");
        Assert.Equal((theme.BarHotkey, theme.MenuBar), At(frame, screen.Bar, file, 0));
        Assert.Equal((theme.BarText, theme.MenuBar), At(frame, screen.Bar, file + 1, 0));
        Assert.Equal((theme.TextDisabled, theme.MenuBar), At(frame, screen.Bar, search, 0));
        Assert.Equal((theme.TextDisabled, theme.MenuBar), At(frame, screen.Bar, search + 1, 0));
        (uint ink, uint paper) = At(frame, screen.Bar, Find(scene, screen.Bar, "panels"), 0);
        Assert.Equal(theme.MenuBar, paper);
        Assert.True(StyledThemeCatalog.Contrast(ink, paper) >= 4.5 && ink != theme.BarHotkey);

        int esc = Find(scene, screen.Status, "Esc"), close = Find(scene, screen.Status, "Close"), zoom = Find(scene, screen.Status, "Zoom");
        Assert.Equal((theme.BarHotkey, theme.StatusBar), At(frame, screen.Status, esc, 0));
        Assert.Equal((theme.BarText, theme.StatusBar), At(frame, screen.Status, close, 0));
        uint zoomInk = At(frame, screen.Status, zoom, 0).Ink;
        Assert.Equal(TView.CommandEnabled(Views.cmZoom) ? theme.BarText : theme.TextDisabled, zoomInk);

        // The open title is highlighted, over the characters that the bar drew.
        OpenFirst(screen.Bar);
        screen.Bar.DrawView();
        frame = new Frame(scene, theme);
        (ink, paper) = At(frame, screen.Bar, file + 1, 0);
        Assert.Equal(theme.Decoration.BarHighlight == StyledBarHighlightStyle.Inverse ? (theme.OnAccent, theme.Accent) : (theme.BarText, theme.BarOpen), (ink, paper));
        if (theme.Decoration.BarHighlight != StyledBarHighlightStyle.Inverse)
            Assert.Equal((theme.BarHotkey, theme.BarOpen), At(frame, screen.Bar, file, 0));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void The_list_shows_cursor_focus_and_marks_independently(string id)
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        SurfacesFileList list = screen.Files;
        StyledTheme theme = Theme(id);
        var frame = new Frame(scene, theme);
        Assert.Equal((theme.ListText, theme.List), At(frame, list, 1, 1));
        Assert.Equal((theme.Text, theme.Panel), At(frame, list, 1, 0));
        Assert.Equal((theme.OnAccent, theme.Accent), At(frame, list, 1, 3));
        (uint Ink, uint Paper) marked = At(frame, list, 1, 4);
        Assert.Equal(theme.ListHover, marked.Paper);
        Assert.NotEqual(theme.ListText, marked.Ink);

        list.MoveTo(3); // a marked row
        (uint Ink, uint Paper) both = At(new Frame(scene, theme), list, 1, 4);
        Assert.Equal(theme.Accent, both.Paper);
        Assert.NotEqual(theme.OnAccent, both.Ink);

        screen.Document.Select();
        frame = new Frame(scene, theme);
        (uint Ink, uint Paper) unfocused = At(frame, list, 1, 4);
        Assert.Equal(theme.ListSelected, unfocused.Paper);
        Assert.NotEqual(theme.ListSelectedText, unfocused.Ink);
        list.MoveTo(0);
        frame = new Frame(scene, theme);
        Assert.Equal((theme.ListSelectedText, theme.ListSelected), At(frame, list, 1, 1));
        // An alert on a marked row reads on the paper of that row.
        Assert.Equal(theme.ListHover, At(frame, list, list.size.x - 2, 6).Paper);
        Assert.DoesNotContain(frame.Unreadable(SemanticRole.CustomList), t => !t.StartsWith("'│'"));
        Assert.Equal(theme.Separator, At(frame, list, Find(scene, list, "│", 1), 1).Ink);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void A_document_outside_a_gray_window_has_the_editor_surface(string id)
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        SurfacesDocument document = screen.Document;
        document.Select();
        StyledTheme theme = Theme(id);
        var frame = new Frame(scene, theme);
        Assert.Equal((theme.FieldText, theme.Field), At(frame, document, 4 + 6, 1));               // plain text
        Assert.Equal(StyledContentInk.For(theme, theme.Field, theme.FieldText, 10), At(frame, document, 4, 0).Ink); // a comment
        Assert.Equal(StyledContentInk.For(theme, theme.Field, theme.FieldText, 15), At(frame, document, 4, 1).Ink); // a keyword
        Assert.Equal(theme.TextSecondary, At(frame, document, 2, 1).Ink);                          // a line number
        int word = Find(scene, document, "class", 3);
        Assert.Equal((theme.SelectionText, theme.Selection), At(frame, document, word, 3));
        Assert.Empty(frame.Unreadable(SemanticRole.CustomDocument));
        Assert.True(frame.State.StyledCaret);
        screen.Files.Select();
        Assert.False(new Frame(scene, theme).State.StyledCaret);
    }

    private sealed class HighlightingEditor : TEditor
    {
        public HighlightingEditor(TRect bounds) : base(bounds, null, null, null, 4096)
        {
            Highlighter = new EditorSyntaxHighlighter(this, TextMateSyntaxService.Default, work => work());
            Highlighter.SetLanguage(TextMateSyntaxService.Default.DetectLanguage("a.cs", null));
        }

        public EditorSyntaxHighlighter Highlighter { get; }
        public override void Draw() => Highlighter.Draw();
        public override void HandleEvent(ref TEvent ev)
        {
            if (!Highlighter.HandleEvent(ref ev)) base.HandleEvent(ref ev);
        }
        protected override void DescribeSurface(SurfaceDescription surface)
        {
            surface.UseBuiltInRole();
            surface.AddRegion(SurfaceRegion.Alert, new TRect(0, 2, 3, 3));
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void An_editor_with_its_own_highlighting_is_an_editor_again(string id)
    {
        using var scene = new VisualClosureE6bScene();
        StyledTheme theme = Theme(id);
        var window = new TWindow(new TRect(0, 0, 50, 12), "editor", 1); // blue
        var editor = new HighlightingEditor(new TRect(1, 1, 49, 11));
        window.Insert(editor);
        editor.InsertText("// comment\npublic class A { }\nbad line\n", false);
        editor.SetSelect(18, 23, false); // "class"
        scene.Show(window);
        scene.Settle();
        var frame = new Frame(scene, theme);
        SemanticNode node = frame.Node(SemanticRole.CodeText);
        Assert.Equal(nameof(HighlightingEditor), node.TypeName);
        Assert.Equal(theme.Field, At(frame, editor, 40, 5).Paper);
        Assert.NotEqual(theme.FieldText, At(frame, editor, 3, 0).Ink); // the comment
        Assert.NotEqual(theme.FieldText, At(frame, editor, 0, 1).Ink); // the keyword
        Assert.Equal((theme.SelectionText, theme.Selection), At(frame, editor, 7, 1));
        Assert.Equal(StyledContentInk.For(theme, theme.Field, theme.FieldText, StyledContentInk.LightRed), At(frame, editor, 0, 2).Ink);
        Assert.Empty(frame.Unreadable(SemanticRole.CodeText));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void A_prompt_lies_on_the_panel_and_its_input_line_is_one(string id)
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        screen.Prompt.Input.SetData("dir");
        scene.App.Redraw();
        StyledTheme theme = Theme(id);
        var frame = new Frame(scene, theme);
        Assert.Equal((theme.Text, theme.Panel), At(frame, screen.Prompt, 2, 0));
        Assert.Equal((theme.SelectionText, theme.Selection), At(frame, screen.Prompt.Input, 1, 0)); // SetData selects it
        Assert.Equal((theme.FieldText, theme.Field), At(frame, screen.Prompt.Input, 20, 0));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void No_described_cell_keeps_a_classic_background(string id)
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        var frame = new Frame(scene, Theme(id));
        (int cx, int cy, _) = scene.Caret();
        for (int y = 0; y < screen.size.y; y++)
            for (int x = 0; x < screen.size.x; x++)
                Assert.True(frame.Treatment(x, y) != CellTreatmentMask.Keep || (x, y) == (cx, cy), $"{x},{y}");
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Later_regions_win_and_text_regions_keep_the_paper_below(string id)
    {
        using var scene = new VisualClosureE6bScene();
        StyledTheme theme = Theme(id);
        var view = new Described(new TRect(0, 0, 12, 3), 0x1E, s =>
        {
            s.SetRole(SurfaceRole.List);
            s.KeepTextColors(0x17);
            s.AddRegion(SurfaceRegion.Item, new TRect(0, 0, 12, 1), SurfaceItemState.Current | SurfaceItemState.Active);
            s.AddRegion(SurfaceRegion.SecondaryText, new TRect(2, 0, 4, 1));
            s.AddRegion(SurfaceRegion.Alert, new TRect(4, 0, 6, 2));
            s.AddRegion(SurfaceRegion.OriginalColors, new TRect(6, 0, 8, 1));
            s.AddRegion(SurfaceRegion.Item, new TRect(8, 0, 10, 1), SurfaceItemState.Disabled);
        });
        scene.Show(view, center: false);
        var frame = new Frame(scene, theme);
        Assert.Equal((theme.OnAccent, theme.Accent), At(frame, view, 0, 0));
        foreach (int x in new[] { 2, 4 })
        {
            (uint ink, uint paper) = At(frame, view, x, 0);
            Assert.Equal(theme.Accent, paper);
            Assert.True(StyledThemeCatalog.Contrast(ink, paper) >= 4.5, $"{x}: {ink:X8}");
        }
        (int gx, int gy) = Place(view, 6, 0);
        Assert.Equal(CellTreatmentMask.Keep, frame.Treatment(gx, gy));
        Assert.Equal(theme.CellPalette[1] << 8 | 0xFF, frame.At(gx, gy).Paper);
        Assert.Equal((theme.TextDisabled, theme.Accent), At(frame, view, 8, 0));
        Assert.Equal(theme.List, At(frame, view, 4, 1).Paper);
        // Coloured text keeps its hue where no region decides, and an explicit colour everywhere.
        Assert.Equal(StyledContentInk.For(theme, theme.List, theme.ListText, 14), At(frame, view, 0, 2).Ink);
    }

    private sealed class OwnTable(TRect r) : TTableView(r, null, null)
    {
        public bool? BuiltIn;
        public override void Draw() => base.Draw();
        protected override void DescribeSurface(SurfaceDescription surface) => BuiltIn = surface.UseBuiltInRole();
    }

    private sealed class OwnHex(TRect r) : THexView(r, null)
    {
        public bool? BuiltIn;
        public override void Draw() => base.Draw();
        protected override void DescribeSurface(SurfaceDescription surface) => BuiltIn = surface.UseBuiltInRole();
    }

    private sealed class OwnCode(TRect r) : TCodeEditor(r, null, null, null, null)
    {
        public bool? BuiltIn;
        public override void Draw() => base.Draw();
        protected override void DescribeSurface(SurfaceDescription surface) => BuiltIn = surface.UseBuiltInRole();
    }

    [Fact]
    public void The_views_of_the_extension_packages_keep_their_role_too()
    {
        using var scene = new VisualClosureE6bScene();
        var window = new TWindow(new TRect(0, 0, 60, 20), "own", 1);
        var table = new OwnTable(new TRect(1, 1, 30, 6));
        var hex = new OwnHex(new TRect(1, 7, 59, 12));
        var code = new OwnCode(new TRect(1, 13, 30, 18));
        foreach (TView view in new TView[] { table, hex, code }) window.Insert(view);
        scene.Show(window);
        var frame = new Frame(scene, Theme("modern-dark"));
        Assert.Equal((true, true, true), (table.BuiltIn, hex.BuiltIn, code.BuiltIn));
        foreach (SemanticRole role in new[] { SemanticRole.Table, SemanticRole.HexDump, SemanticRole.CodeText })
            Assert.StartsWith("Own", frame.Node(role).TypeName);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Text_over_original_colours_lies_on_what_is_below_them(string id)
    {
        using var scene = new VisualClosureE6bScene();
        StyledTheme theme = Theme(id);
        var view = new Described(new TRect(0, 0, 12, 2), 0x1E, s =>
        {
            s.SetRole(SurfaceRole.List);
            s.AddRegion(SurfaceRegion.Selection, new TRect(0, 0, 12, 1));
            s.AddRegion(SurfaceRegion.OriginalColors, new TRect(0, 0, 6, 2));
            s.AddRegion(SurfaceRegion.SecondaryText, new TRect(0, 0, 3, 2));
            s.AddRegion(SurfaceRegion.Item, new TRect(8, 1, 12, 2), SurfaceItemState.Active); // means nothing without Current
        });
        scene.Show(view, center: false);
        var frame = new Frame(scene, theme);
        Assert.Equal(theme.Selection, At(frame, view, 1, 0).Paper);
        Assert.Equal(theme.List, At(frame, view, 1, 1).Paper);
        (int gx, int gy) = Place(view, 4, 0);
        Assert.Equal(CellTreatmentMask.Keep, frame.Treatment(gx, gy));
        Assert.Equal((theme.ListText, theme.List), At(frame, view, 9, 1));
    }

    [Fact]
    public void Explicit_colours_stay_and_a_view_without_a_description_is_unchanged()
    {
        using var scene = new VisualClosureE6bScene();
        StyledTheme theme = Theme("modern-dark");
        var view = new Described(new TRect(0, 0, 12, 3), 0x1E, null);
        scene.Show(view, center: false);
        var frame = new Frame(scene, theme);
        (int x, int y) = Place(view, 3, 1);
        Assert.Equal(CellTreatmentMask.Keep, frame.Treatment(x, y));
        view.Describe = s => s.SetRole(SurfaceRole.Panel);
        view.DrawView();
        Assert.Equal((theme.Text, theme.Panel), At(new Frame(scene, theme), view, 3, 1));
        view.Rgb = new TColorRGB(10, 20, 30);
        view.DrawView();
        frame = new Frame(scene, theme);
        Assert.NotEqual(0u, scene.Screen.GetChar((uint)x, (uint)y).PackedForegroundRgb); // the pipeline draws it before the theme's ink
        Assert.Equal(CellTreatmentMask.GlyphOnly, frame.Treatment(x, y));
    }

    [Fact]
    public void A_dialog_above_covers_the_description_and_its_shadow_does_not_change_the_inks()
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        StyledTheme theme = Theme("modern-light");
        var before = new Frame(scene, theme);
        (int x, int y) = Place(screen.Document, 5, 0);
        uint comment = before.At(x, y).Ink;
        // Its shadow falls on the first row of the document... from a dialog that ends one cell to the left.
        var dialog = new TDialog(new TRect(x - 12, 0, x - 1, 4), "above");
        scene.App.Insert(dialog);
        scene.App.Redraw();
        var frame = new Frame(scene, theme);
        Assert.Equal(0x08, (byte)scene.Screen.GetChar((uint)x, (uint)y).Attr);
        Assert.Equal(comment, frame.State.GlyphColors[y * (int)scene.Screen.Width + x]);
        SemanticNode node = frame.Node(SemanticRole.CustomDocument);
        Assert.DoesNotContain(frame.Snapshot.VisibleOf(node).ToArray(), r => r.Contains(x - 2, y));
        scene.App.Remove(dialog);
        dialog.ShutDown();
    }

    [Fact]
    public void Frames_of_the_same_scene_allocate_nothing()
    {
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        StyledTheme theme = Theme("modern-dark");
        var frame = new Frame(scene, theme);
        SemanticSnapshot snapshot = frame.Snapshot;
        void Prepare() => Assert.True(TerminalGpuPipeline.PrepareStyledCpu(snapshot, theme, scene.Screen, scene.Screen.Width, scene.Screen.Height,
            Frame.CellW, Frame.CellH, 1f, -1, -1, 0, frame.State));
        for (int i = 0; i < 50; i++) Prepare();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Prepare();
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1000);
        GC.KeepAlive(screen);
    }

    // ── On the real GPU ──────────────────────────────────────────────────────

    [NativeGpuFact]
    public void Custom_surfaces_at_1x() => Surfaces_at(1f);

    [NativeGpuFact]
    public void Custom_surfaces_at_2x() => Surfaces_at(2f);

    private static void Surfaces_at(float density)
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        if (density != 1f) r.RequestPixelDensity(density);
        using var scene = new VisualClosureE6bScene();
        CustomSurfacesScreen screen = Open(scene);
        foreach ((string name, Action set) in new (string, Action)[]
        {
            ("list", () => screen.Files.Select()),
            ("list-marked", () => screen.Files.MoveTo(3)),
            ("document", () => screen.Document.Select()),
            ("prompt", () => { screen.Prompt.Select(); screen.Prompt.Input.SetData("dir"); }),
            ("menu", () => OpenFirst(screen.Bar)),
        })
        {
            set();
            scene.App.Redraw();
            SemanticSnapshot snapshot = scene.Capture();
            GpuFrameCapture classic = Take(null, "classic");
            foreach (string id in ThemeIds)
            {
                StyledTheme theme = Theme(id);
                GpuFrameCapture frame = Take(theme, id);
                Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
                var cpu = new Frame(scene, theme);
                int cw = r.CellWidth, ch = r.CellHeight, papers = 0;
                foreach (TView view in new TView[] { screen.Bar, screen.Files, screen.Document, screen.Prompt, screen.Status })
                    for (int y = 0; y < view.size.y; y++)
                        for (int x = 1; x < view.size.x - 1; x++)
                        {
                            (int gx, int gy) = Place(view, x, y);
                            if (scene.Screen.GetChar((uint)gx, (uint)gy).Character != ' ' || scene.Caret() is var (cx, cy, _) && (cx, cy) == (gx, gy)) continue;
                            if (view == screen.Prompt && x >= SurfacesPrompt.Prompt.Length) continue; // the input line draws a frame
                            uint paper = cpu.At(gx, gy).Paper, pixel = Pixel(frame, gx * cw + cw * 3 / 4, gy * ch + ch / 2);
                            Assert.True(paper == pixel, $"{name} {id} {density}x: {view.GetType().Name} {x},{y}: {pixel:X8}, not {paper:X8}");
                            papers++;
                        }
                Assert.True(papers > 500);
                // Ink too: some pixel of a glyph has the very colour that the projection chose.
                foreach ((TView view, int x, int y) in new (TView, int, int)[]
                    { (screen.Bar, Find(scene, screen.Bar, "File"), 0), (screen.Status, Find(scene, screen.Status, "Close"), 0), (screen.Files, 1, 4), (screen.Document, 10, 6) })
                {
                    (int gx, int gy) = Place(view, x, y);
                    (uint ink, uint paper) = cpu.At(gx, gy);
                    double best = double.MaxValue, whole = Distance(ink, paper);
                    for (int py = gy * ch; py < (gy + 1) * ch; py++)
                        for (int px = gx * cw; px < (gx + 1) * cw; px++) best = Math.Min(best, Distance(ink, Pixel(frame, px, py)));
                    Assert.True(best < whole * 0.35, $"{name} {id}: ink of {view.GetType().Name} {x},{y}");
                }
            }
            Assert.Equal(classic.Rgba, Take(null, "classic").Rgba); // the themes leave nothing behind

            GpuFrameCapture Take(StyledTheme? theme, string id)
            {
                GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), theme, theme == null ? null : snapshot);
                if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    SavePng(Path.Combine(directory, $"{frame.Backend}-custom-{name}-{id}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
                }
                return frame;
            }
        }
    }

    private static double Distance(uint a, uint b)
    {
        double sum = 0;
        for (int shift = 8; shift < 32; shift += 8) { double d = (double)(a >> shift & 0xFF) - (b >> shift & 0xFF); sum += d * d; }
        return Math.Sqrt(sum);
    }

    private static uint Pixel(GpuFrameCapture frame, int x, int y)
    {
        int at = (y * frame.Width + x) * 4;
        return (uint)(frame.Rgba[at] << 24 | frame.Rgba[at + 1] << 16 | frame.Rgba[at + 2] << 8 | frame.Rgba[at + 3]);
    }
}
