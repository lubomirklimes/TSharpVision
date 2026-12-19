using TSharpVision.CodeEditor;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.HexView;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.ExtensionViewsR3cScene;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R3d: <c>TEditor</c> and <c>TFileEditor</c> in styled themes (R3c-3), disabled, covered and clipped extension views
/// (R3c-7) and status items that do not fit (R3c-2). Colours are those of the CPU half of a styled frame.
/// </summary>
[Collection("SDL initialization")]
public sealed class EditorsR3dTests
{
    private static readonly string[] ThemeIds =
        ["modern-light", "modern-dark", .. PackagedThemes.Ids, PackagedThemes.ComputerId, .. AtariAssets.Among("atari-8")];

    public static TheoryData<string> Themes
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (string id in ThemeIds) data.Add(id);
            return data;
        }
    }

    internal static TEditWindow Editor(int lines = 40)
    {
        var window = new TEditWindow(new TRect(0, 0, 60, 16), null, 1);
        string text = string.Join("\n", Enumerable.Range(1, lines).Select(i => $"line {i} of the text"));
        window.editor!.InsertText(text.ToCharArray(), (uint)text.Length, false);
        window.editor.SetCurPtr(0, 0);
        return window;
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void A_file_editor_is_a_text_field_whose_text_and_selection_read(string id)
    {
        StyledTheme theme = Theme(id);
        using var scene = new VisualClosureE6bScene();
        TEditWindow window = Editor();
        scene.Show(window);
        window.editor!.SetSelect(5, 25, false); // from the first line into the second
        scene.App.Redraw();
        var frame = new Frame(scene, theme);
        Assert.Empty(frame.Unreadable(SemanticRole.CodeText));
        (int x, int y) = frame.Find("line 1 of");
        Assert.Equal((theme.FieldText, theme.Field), frame.At(x, y));
        Assert.Equal((theme.SelectionText, theme.Selection), frame.At(x + 5, y));
        Assert.Equal((theme.SelectionText, theme.Selection), frame.At(x, y + 1));
        Assert.Equal((theme.FieldText, theme.Field), frame.At(x, y + 2));
        // The selection parts are exactly the cells Draw coloured.
        SemanticNode node = frame.Node(SemanticRole.CodeText);
        byte selected = (byte)(node.Content!.Number >> 8);
        SemanticPart[] parts = frame.Snapshot.PartsOf(node).ToArray();
        for (int row = node.Bounds.Y; row < node.Bounds.Bottom; row++)
            for (int col = node.Bounds.X; col < node.Bounds.Right; col++)
                Assert.Equal((byte)scene.Screen.GetChar((uint)col, (uint)row).Attr == selected, parts.Any(p => p.Bounds.Contains(col, row)));
    }

    [Fact]
    public void Editing_and_scrolling_a_styled_editor_change_what_they_change_in_a_classic_one()
    {
        using var scene = new VisualClosureE6bScene();
        TEditWindow window = Editor();
        scene.Show(window);
        TFileEditor editor = window.editor!;
        SemanticNode first = new Frame(scene, StyledTheme.Light).Node(SemanticRole.CodeText);
        Assert.Equal((0, 0), (first.Content!.TopItem, first.Content.CurrentItem));
        editor.SetCurPtr(editor.bufLen, 0);
        editor.TrackCursor(false);
        scene.App.Redraw();
        var frame = new Frame(scene, StyledTheme.Light);
        SemanticNode node = frame.Node(SemanticRole.CodeText);
        Assert.Equal((editor.delta.y, 39), (node.Content!.TopItem, node.Content.CurrentItem));
        Assert.True(editor.delta.y > 0);
        frame.Find("line 40 of the text");
        Assert.True(frame.State.StyledCaret);
        editor.InsertText("!".ToCharArray(), 1, false);
        scene.App.Redraw();
        new Frame(scene, StyledTheme.Light).Find("line 40 of the text!");
        editor.Undo();
        scene.App.Redraw();
        Assert.Throws<InvalidOperationException>(() => new Frame(scene, StyledTheme.Light).Find("line 40 of the text!"));
    }

    private sealed class DrawingEditor(TRect r) : TEditor(r, null, null, null, 256) { public override void Draw() => base.Draw(); }
    private sealed class PaletteEditor(TRect r) : TFileEditor(r, null, null, null, "")
    {
        private static readonly TPalette s_palette = new("\x01\x02", 2);
        public override TPalette GetPalette() => s_palette;
    }
    private sealed class ColoredEditor(TRect r) : TEditor(r, null, null, null, 256) { public override ushort GetColor(ushort c) => base.GetColor(c); }
    // Rows are also written without Draw, when one line is edited.
    private sealed class RowEditor(TRect r) : TEditor(r, null, null, null, 256)
    {
        public override void WriteLine(int x, int y, int w, int h, Span<TScreenChar> b) => base.WriteLine(x, y, w, h, b);
    }
    private sealed class RowMemo(TRect r) : TMemo(r, null, null, null, 256)
    {
        public override void WriteLine(int x, int y, int w, int h, Span<TScreenChar> b) => base.WriteLine(x, y, w, h, b);
    }
    private sealed class KeyEditor(TRect r) : TFileEditor(r, null, null, null, "") { public override void HandleEvent(ref TEvent ev) => base.HandleEvent(ref ev); }

    [Fact]
    public void Only_an_editor_with_stock_drawing_and_colours_is_styled()
    {
        using var scene = new VisualClosureE6bScene();
        var at = new TRect(1, 1, 40, 10);
        foreach ((TView view, bool stock) in new (TView, bool)[]
        {
            (new TEditor(at, null, null, null, 256), true), (new TFileEditor(at, null, null, null, ""), true), (new KeyEditor(at), true),
            (new DrawingEditor(at), false), (new PaletteEditor(at), false), (new ColoredEditor(at), false), (new RowEditor(at), false), (new RowMemo(at), false),
        })
        {
            var window = new TWindow(new TRect(0, 0, 50, 12), "w", 0);
            window.Insert(view);
            scene.Show(window);
            SemanticNode node = scene.Capture().Nodes.ToArray().Single(n => n.TypeName == view.GetType().Name);
            Assert.Equal((stock ? SemanticRole.CodeText : SemanticRole.Unknown, stock ? CellTreatment.GlyphOnly : CellTreatment.Keep),
                (node.Role, node.Treatment));
            Assert.Equal(!stock, (node.State & SemanticState.Fallback) != 0);
        }
    }

    // ── R3c-7 ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Themes))]
    public void Disabled_views_use_the_quiet_text_colour_and_no_caret(string id)
    {
        StyledTheme theme = Theme(id);
        using var scene = new VisualClosureE6bScene();
        foreach ((TWindow window, TView view, SemanticRole role) in Samples())
        {
            scene.Show(window);
            scene.Settle();
            view.SetState(Views.sfDisabled, true);
            scene.App.Redraw();
            var frame = new Frame(scene, theme);
            SemanticNode node = frame.Node(role);
            Assert.Equal((SemanticState)0, node.State & SemanticState.Enabled);
            Assert.False(frame.State.StyledCaret);
            int inked = 0;
            foreach (CellRect r in frame.Snapshot.VisibleOf(node))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                        if (scene.Screen.GetChar((uint)x, (uint)y).Character is not (' ' or '\0')
                            && frame.Treatment(x, y) == CellTreatmentMask.GlyphOnly && frame.At(x, y).Ink == theme.TextDisabled) inked++;
            Assert.True(inked > 20, $"{role} {id}: {inked} quiet characters");
        }

        static IEnumerable<(TWindow, TView, SemanticRole)> Samples()
        {
            TWindow hex = VisualClosureE6bScene.HexWindow(out THexView view);
            yield return (hex, view, SemanticRole.HexDump);
            TCodeWindow code = Code(out TCodeEditor editor);
            yield return (code, editor, SemanticRole.CodeText);
            TEditWindow plain = Editor();
            yield return (plain, plain.editor!, SemanticRole.CodeText);
        }
    }

    [Fact]
    public void A_view_under_another_window_owns_only_the_cells_it_shows()
    {
        using var scene = new VisualClosureE6bScene();
        foreach ((TWindow window, SemanticRole role) in new (TWindow, SemanticRole)[]
        {
            (Table(new MixedRows(), out _), SemanticRole.Table), (VisualClosureE6bScene.HexWindow(out _), SemanticRole.HexDump),
            (Code(out _), SemanticRole.CodeText), (Editor(), SemanticRole.CodeText), (ExtensionViewsR3cScene.Terminal(out _), SemanticRole.Terminal),
        })
        {
            // Partly outside the desktop on the right, partly under a dialog.
            scene.Show(window, center: false);
            window.MoveTo(40, 2);
            scene.Settle();
            var above = new TDialog(new TRect(50, 5, 70, 10), "above");
            scene.App.DeskTop!.Insert(above);
            scene.App.Redraw();
            var frame = new Frame(scene, StyledTheme.Light);
            SemanticNode node = frame.Node(role);
            var cover = new CellRect(50, 6, 20, 5); // in screen rows, below the menu bar
            Assert.False(frame.Snapshot.VisibleOf(node).IsEmpty);
            foreach (CellRect r in frame.Snapshot.VisibleOf(node))
            {
                Assert.True(r.X >= 0 && r.Right <= 80 && r.Bottom <= 24, $"{role}: {r}");
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++) Assert.False(cover.Contains(x, y), $"{role}: {x},{y} belongs to the dialog");
            }
            scene.App.DeskTop!.Remove(above);
        }
    }

    // ── R3c-2 ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(80)]
    [InlineData(25)]
    [InlineData(24)]
    [InlineData(23)]
    [InlineData(9)]
    [InlineData(3)]
    public void A_status_item_that_draw_leaves_out_is_no_part(int width)
    {
        using var scene = new VisualClosureE6bScene();
        scene.App.Remove(scene.App.StatusLine!);
        var line = new TStatusLine(new TRect(0, 24, width, 25), new TStatusDef(0, 0xFFFF,
            new TStatusItem("~F10~ Menu", Keys.kbF10, Views.cmMenu, new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit))));
        scene.App.Insert(line);
        scene.App.Redraw();
        string row = string.Concat(Enumerable.Range(0, width).Select(x => scene.Screen.GetChar((uint)x, 24).Character));
        SemanticSnapshot snapshot = scene.Capture();
        SemanticPart[] items = [.. snapshot.PartsOf(snapshot.Nodes.ToArray().Single(n => n.Role == SemanticRole.StatusLine)).ToArray()
            .Where(p => p.Role == SemanticRole.StatusItem)];
        Assert.Equal(row.Contains("F10 Menu"), items.Any(p => p.Command == Views.cmMenu));
        Assert.Equal(row.Contains("Alt+X Exit"), items.Any(p => p.Command == Views.cmQuit));
        Assert.Equal(row.Trim().Length == 0, items.Length == 0);
    }
}
