using TSharpVision.CodeEditor;
using TSharpVision.CodeEditor.Syntax;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.HexView;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using TSharpVision.TableView;
using TSharpVision.Terminal;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.ExtensionViewsR3cScene;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R3c (R0-027, R3a-S1): TableView, HexView, Terminal and CodeEditor in styled themes. The description of each view is
/// compared with the cells its <c>Draw</c> wrote; the colours are those of the CPU half of a styled frame.
/// </summary>
[Collection("SDL initialization")]
public sealed class ExtensionViewsR3cTests
{
    private static readonly string[] ThemeIds =
        ["modern-light", "modern-dark", "fixture-bevel", PackagedThemes.ComputerId, PackagedThemes.LinedId,
            .. AtariAssets.Among("atari-8", "atari-st-gem"), "fixture-lights", "fixture-lights-dark"];

    public static TheoryData<string> Themes
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (string id in ThemeIds) data.Add(id);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_table_text_reads_on_its_surface(string id)
    {
        using var scene = new VisualClosureE6bScene();
        scene.Show(Table(new MixedRows(), out TTableView table));
        scene.Settle();
        for (int row = 0; row < 7; row++)
        {
            var frame = new Frame(scene, Theme(id));
            Assert.Empty(frame.Unreadable(SemanticRole.Table));
            scene.Key(Keys.kbDown);
        }
        table.SetState(Views.sfActive, false);
        scene.App.Redraw();
        Assert.Empty(new Frame(scene, Theme(id)).Unreadable(SemanticRole.Table));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Table_states_look_different(string id)
    {
        StyledTheme theme = Theme(id);
        using var scene = new VisualClosureE6bScene();
        scene.Show(Table(new MixedRows(), out TTableView table));
        scene.Settle();
        var frame = new Frame(scene, theme);
        (int x, int y) = frame.Find("Row 0");
        Assert.Equal((theme.ListText, theme.List), frame.At(x, y + 3));                          // an ordinary row
        Assert.Equal((theme.ListSelectedText, theme.ListSelected), frame.At(x, y));             // the current row
        (int idX, _) = (x - 2, y);
        Assert.Equal((theme.OnAccent, theme.Accent), frame.At(idX, y));                         // the current cell
        Assert.Equal((theme.Text, theme.Panel), frame.At(frame.Find("Name").X, frame.Find("Name").Y));
        Assert.Equal(theme.TextSecondary, frame.At(frame.Find("NULL").X, frame.Find("NULL").Y).Ink);
        uint alert = StyledContentInk.For(theme, theme.List, theme.ListText, 12);
        Assert.Equal(alert, frame.At(frame.Find("! failed").X, frame.Find("! failed").Y).Ink);
        Assert.NotEqual(theme.ListText, alert);

        table.SetState(Views.sfActive, false);
        scene.App.Redraw();
        frame = new Frame(scene, theme);
        Assert.Equal((theme.ListSelectedText, theme.ListSelected), frame.At(idX, y));
        Assert.Contains(frame.State.Batch.Underlay.ToArray(), s => s.FillRgba == theme.ListSelected && s.Border > 0); // outlined
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(4, -1)]
    [InlineData(0, 2)]
    [InlineData(4, 2)]
    [InlineData(0, 11)]
    public void Table_parts_are_the_cells_its_draw_colours(int rowHeader, int missing)
    {
        using var scene = new VisualClosureE6bScene();
        scene.Show(Table(new MixedRows { Missing = missing }, out TTableView table));
        table.RowHeaderWidth = rowHeader;
        scene.Settle();
        for (int step = 0; step < 10; step++)
        {
            AssertTable(scene, table);
            scene.Key(step % 3 == 2 ? Keys.kbRight : Keys.kbDown);
        }
        table.SetState(Views.sfActive, false);
        scene.App.Redraw();
        AssertTable(scene, table);
        table.SetState(Views.sfDisabled, true);
        scene.App.Redraw();
        Assert.All(new Frame(scene, StyledTheme.Light).Snapshot.PartsOf(new Frame(scene, StyledTheme.Light).Node(SemanticRole.Table)).ToArray(),
            p => Assert.Equal(SemanticState.None, p.State & SemanticState.Enabled));
        table.SetState(Views.sfDisabled, false);
        scene.Shown!.SetState(Views.sfVisible, true);
        foreach ((int width, int height) in new[] { (30, 9), (12, 5), (8, 4), (74, 19) }) // narrow: clipped columns
        {
            TRect r = scene.Shown.GetBounds();
            scene.Shown.Locate(new TRect(r.a.x, r.a.y, r.a.x + width, r.a.y + height));
            scene.App.Redraw();
            AssertTable(scene, table);
        }
    }

    // Compares, cell by cell, the attribute Draw wrote with the part that covers the cell.
    private static void AssertTable(VisualClosureE6bScene scene, TTableView table)
    {
        var frame = new Frame(scene, StyledTheme.Light);
        SemanticNode node = frame.Node(SemanticRole.Table);
        SemanticPart[] parts = frame.Snapshot.PartsOf(node).ToArray();
        byte A(ushort index) => (byte)table.GetColor(index);
        foreach (CellRect r in frame.Snapshot.VisibleOf(node))
            for (int y = r.Y; y < r.Bottom; y++)
                for (int x = r.X; x < r.Right; x++)
                {
                    TScreenChar cell = frame.Screen.GetChar((uint)x, (uint)y);
                    string at = $"{x - node.Bounds.X},{y - node.Bounds.Y} '{cell.Character}' {(byte)cell.Attr:X2}";
                    SemanticPart[] over = [.. parts.Where(p => p.Bounds.Contains(x, y))];
                    bool line = cell.Character is '│' or '─' or '┼';
                    Assert.True(line == over.Any(p => p.Role == SemanticRole.TableLine), at);
                    if (line) continue;
                    if (over.Any(p => p.Role == SemanticRole.TableHeader)) { Assert.True((byte)cell.Attr == A(2), at); continue; }
                    bool current = over.Any(p => p.Role == SemanticRole.TableCell && (p.State & SemanticState.Current) != 0);
                    bool focused = over.Any(p => p.Role == SemanticRole.TableCell && (p.State & SemanticState.Focused) != 0);
                    if (current) { Assert.True((byte)cell.Attr == A((ushort)(focused ? 4 : 5)), at); continue; }
                    int tone = over.Where(p => p.Role == SemanticRole.TableCell).Select(p => p.Value).LastOrDefault();
                    if (over.Any(p => p.Role == SemanticRole.TableRowHeader)) { Assert.True((byte)cell.Attr == A((ushort)(tone == (int)ContentTone.Alert ? 7 : 8)), at); continue; }
                    bool wholeRow = over.Any(p => p.Role == SemanticRole.TableCell && p.Index < 0);
                    bool rowCurrent = !wholeRow && over.Any(p => p.Role == SemanticRole.ListRow && (p.State & SemanticState.Current) != 0);
                    byte[] expected = rowCurrent ? [A(3)] : (ContentTone)tone switch
                    {
                        ContentTone.Muted => [A(6), A(9), A(10)],
                        ContentTone.Alert => [A(7)],
                        _ => [A(1)],
                    };
                    Assert.True(expected.Contains((byte)cell.Attr), at + " tone " + tone);
                }
    }

    [Fact]
    public void Loading_failed_empty_and_missing_tables_are_described()
    {
        using var scene = new VisualClosureE6bScene();
        scene.Show(Table(new MixedRows(), out TTableView table)); // nothing delivered yet
        AssertTable(scene, table);
        Assert.Empty(new Frame(scene, StyledTheme.Light).Unreadable(SemanticRole.Table));
        table.SetDataSource(new MixedRows { Fail = true });
        scene.Settle();
        var failed = new Frame(scene, StyledTheme.Light);
        (int x, int y) = failed.Find("! no such table");
        Assert.Equal(CellTreatmentMask.GlyphOnly, failed.Treatment(x, y));
        AssertTable(scene, table);
        table.SetDataSource(new MixedRows(0));
        scene.Settle();
        AssertTable(scene, table);
        table.SetDataSource(null);
        scene.App.Redraw();
        Assert.Equal(-1, new Frame(scene, StyledTheme.Light).Node(SemanticRole.Table).Content!.CurrentItem);
    }

    [Fact]
    public void Hex_columns_are_the_ones_draw_uses_and_read()
    {
        using var scene = new VisualClosureE6bScene();
        scene.Show(VisualClosureE6bScene.HexWindow(out THexView hex));
        scene.Settle();
        foreach (int width in new[] { 78, 60, 40, 30, 72 })
        {
            TRect r = scene.Shown!.GetBounds();
            scene.Shown.Locate(new TRect(0, r.a.y, width, r.b.y));
            scene.Settle();
            foreach (string id in ThemeIds) Assert.Empty(new Frame(scene, Theme(id)).Unreadable(SemanticRole.HexDump));
            StyledTheme theme = StyledTheme.Light;
            var frame = new Frame(scene, theme);
            SemanticNode node = frame.Node(SemanticRole.HexDump);
            SemanticPart[] parts = frame.Snapshot.PartsOf(node).ToArray();
            Assert.Equal([0, 1, 2], parts.Select(p => p.Index));
            string row = string.Concat(Enumerable.Range(node.Bounds.X, node.Bounds.Width)
                .Select(x => frame.Screen.GetChar((uint)x, (uint)node.Bounds.Y).Character));
            string Text(int i) => row.Substring(parts[i].Bounds.X - node.Bounds.X, parts[i].Bounds.Width);
            Assert.Equal(THexView.FormatOffset(hex.TopOffset, hex.DataLength), Text(0));
            Assert.StartsWith("54 53 68 61", Text(1), StringComparison.Ordinal);
            Assert.Equal("TSharpVision sample data  TSharpVi"[..Math.Min(hex.BytesPerRow, 32)], Text(2));
            Assert.Equal((theme.TextSecondary, theme.Panel), frame.At(node.Bounds.X, node.Bounds.Y));
            Assert.Equal((theme.ListText, theme.List), frame.At(parts[1].Bounds.X, node.Bounds.Y));
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Source_text_reads_and_keeps_its_syntax_classes_apart(string id)
    {
        StyledTheme theme = Theme(id);
        using var scene = new VisualClosureE6bScene();
        scene.Show(Code(out TCodeEditor editor));
        scene.Settle();
        var frame = new Frame(scene, theme);
        Assert.Empty(frame.Unreadable(SemanticRole.CodeText));
        uint Ink(string text) { (int x, int y) = frame.Find(text); return frame.At(x, y).Ink; }
        Assert.Equal(theme.FieldText, Ink("="));
        Assert.NotEqual(Ink("="), Ink("public"));
        Assert.NotEqual(Ink("public"), Ink("Hello"));
        Assert.NotEqual(Ink("="), Ink("Hello"));
        Assert.Equal(theme.Field, frame.At(frame.Find("public").X, frame.Find("public").Y).Paper);

        // The caret is the theme's, and a selection is one colour pair whatever the syntax.
        Assert.True(frame.State.StyledCaret);
        editor.SetSelect(0, 60, false);
        scene.App.Redraw();
        frame = new Frame(scene, theme);
        Assert.Equal((theme.SelectionText, theme.Selection), frame.At(frame.Find("comment").X, frame.Find("comment").Y));
        Assert.Empty(frame.Unreadable(SemanticRole.CodeText));
    }

    [Fact]
    public void Highlighting_that_arrives_later_recolours_without_a_new_scene()
    {
        using var scene = new VisualClosureE6bScene();
        scene.Show(Code(out TCodeEditor editor));
        scene.Settle();
        var state = new TerminalGpuPipeline.StyledCpuState();
        var before = new Frame(scene, StyledTheme.Light, state);
        (int x, int y) = before.Find("public");
        uint keyword = before.At(x, y).Ink;
        long projections = state.Projections;
        editor.SetSyntaxScope(null);
        scene.App.Redraw();
        var after = new Frame(scene, StyledTheme.Light, state);
        Assert.Equal(projections, state.Projections);
        Assert.Equal(StyledTheme.Light.FieldText, after.At(x, y).Ink);
        Assert.NotEqual(keyword, after.At(x, y).Ink);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Terminal_content_keeps_every_cell(string id)
    {
        using var scene = new VisualClosureE6bScene();
        scene.Show(ExtensionViewsR3cScene.Terminal(out _));
        var frame = new Frame(scene, Theme(id));
        SemanticNode node = frame.Node(SemanticRole.Terminal);
        foreach (CellRect r in frame.Snapshot.VisibleOf(node))
            for (int y = r.Y; y < r.Bottom; y++)
                for (int x = r.X; x < r.Right; x++) Assert.Equal(CellTreatmentMask.Keep, frame.Treatment(x, y));
        (int gx, int gy) = frame.Find("black on gray");
        Assert.Equal(0x70, (byte)frame.Screen.GetChar((uint)gx, (uint)gy).Attr); // the window surface pair, and still the program's
        Assert.Equal(CellTreatmentMask.Replace, frame.Treatment(node.Bounds.X - 1, node.Bounds.Y)); // the frame around it is styled
    }

    private sealed class DrawingTable(TRect r) : TTableView(r, null, null) { public override void Draw() => base.Draw(); }

    private sealed class RecolouredTable(TRect r) : TTableView(r, null, null)
    {
        private static readonly TPalette Own = new("\x01\x02\x03\x04\x05\x06\x07\x01\x01\x01", 10);
        public override TPalette GetPalette() => Own;
    }

    private sealed class KeyTable(TRect r) : TTableView(r, null, null)
    {
        public override void HandleEvent(ref TEvent ev) => base.HandleEvent(ref ev);
    }

    private sealed class MappedTable(TRect r) : TTableView(r, null, null) { public override byte MapColor(int index) => 0x4E; }

    private sealed class ColoredTable(TRect r) : TTableView(r, null, null) { public override ushort GetColor(ushort color) => 0x4E; }

    private sealed class DrawingHex(TRect r) : THexView(r, null) { public override void Draw() => base.Draw(); }

    private sealed class DrawingCode(TRect r) : TCodeEditor(r, null, null, null, null) { public override void Draw() => base.Draw(); }

    private sealed class LinesCode(TRect r) : TCodeEditor(r, null, null, null, null)
    {
        protected override void DrawCodeLines(int y, int count, uint linePtr) => base.DrawCodeLines(y, count, linePtr);
    }

    [Fact]
    public void A_subclass_that_draws_or_colours_itself_keeps_its_cells()
    {
        using var scene = new VisualClosureE6bScene();
        var at = new TRect(1, 1, 40, 10);
        foreach ((TView view, SemanticRole role) in new (TView, SemanticRole)[]
        {
            (new KeyTable(at), SemanticRole.Table), (new TCodeEditor(at, null, null, null, null), SemanticRole.CodeText),
            (new DrawingTable(at), SemanticRole.Unknown), (new RecolouredTable(at), SemanticRole.Unknown),
            (new MappedTable(at), SemanticRole.Unknown), (new ColoredTable(at), SemanticRole.Unknown),
            (new DrawingHex(at), SemanticRole.Unknown), (new DrawingCode(at), SemanticRole.Unknown), (new LinesCode(at), SemanticRole.Unknown),
        })
        {
            var window = new TWindow(new TRect(0, 0, 50, 12), "w", 0);
            window.Insert(view);
            scene.Show(window);
            SemanticNode node = scene.Capture().Nodes.ToArray().Single(n => n.TypeName == view.GetType().Name);
            Assert.Equal(role, node.Role);
            Assert.Equal(role == SemanticRole.Unknown, (node.State & SemanticState.Fallback) != 0);
            Assert.Equal(role == SemanticRole.Unknown ? CellTreatment.Keep : CellTreatment.GlyphOnly, node.Treatment);
        }
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 45)]
    [InlineData(210, 50)]
    public void Syntax_under_a_window_shadow_keeps_its_ink(int columns, int rows)
    {
        using var scene = new VisualClosureE6bScene((ushort)columns, (ushort)rows);
        scene.Show(Code(out _), center: false);
        scene.Settle();
        var plain = new Frame(scene, StyledTheme.Light);
        (int x, int y) = plain.Find("Serializable");
        CellRect text = plain.Node(SemanticRole.CodeText).Bounds;
        (int columnInText, int rowInText) = (x - text.X, y - text.Y);
        uint ink = plain.At(x, y).Ink;
        Assert.NotEqual(StyledTheme.Light.FieldText, ink);
        var above = new TDialog(new TRect(x - 5, y - 6, x + 3, y - 1), "d");
        scene.App.DeskTop!.Insert(above);
        scene.App.Redraw();
        var frame = new Frame(scene, StyledTheme.Light);
        var shaded = Enumerable.Range(0, 12).Select(i => x + i).Where(c => (byte)frame.Screen.GetChar((uint)c, (uint)y).Attr == 0x08).ToArray();
        Assert.NotEmpty(shaded);
        Assert.All(shaded, c => Assert.Equal(ink, frame.At(c, y).Ink));

        // A dialog that runs in the application, above the desktop (TProgram.ExecView), casts the same shadow.
        scene.App.DeskTop!.Remove(above);
        above.MoveTo(x - 5, y - 5);
        scene.App.Insert(above);
        scene.App.Redraw();
        frame = new Frame(scene, StyledTheme.Light);
        shaded = [.. Enumerable.Range(0, 12).Select(i => x + i).Where(c => (byte)frame.Screen.GetChar((uint)c, (uint)y).Attr == 0x08)];
        Assert.NotEmpty(shaded);
        Assert.All(shaded, c => Assert.Equal(ink, frame.At(c, y).Ink));

        // The same with a window of the desktop that already shades those cells, and with a grown screen.
        var between = new TWindow(new TRect(x - 5, y - 4, x + 3, y - 1), "w", 2);
        scene.App.DeskTop!.Insert(between);
        scene.App.Redraw();
        frame = new Frame(scene, StyledTheme.Light);
        shaded = [.. Enumerable.Range(0, 12).Select(i => x + i).Where(c => (byte)frame.Screen.GetChar((uint)c, (uint)y).Attr == 0x08)];
        Assert.NotEmpty(shaded);
        Assert.All(shaded, c => Assert.Equal(ink, frame.At(c, y).Ink));
        scene.App.DeskTop!.Remove(between);
        scene.App.Remove(above);
        scene.App.DeskTop!.Insert(above);

        // Also right after the editor window was laid out again, before the application draws the whole screen.
        TView window = scene.Shown!;
        window.Locate(new TRect(0, 0, columns, rows - 2));
        frame = new Frame(scene, StyledTheme.Light);
        text = frame.Node(SemanticRole.CodeText).Bounds;
        (x, y) = (text.X + columnInText, text.Y + rowInText);
        above.MoveTo(x - 5, y - 6);
        frame = new Frame(scene, StyledTheme.Light);
        shaded = [.. Enumerable.Range(0, 12).Select(i => x + i).Where(c => (byte)frame.Screen.GetChar((uint)c, (uint)y).Attr == 0x08)];
        Assert.NotEmpty(shaded);
        Assert.All(shaded, c => Assert.Equal(ink, frame.At(c, y).Ink));
    }

    [Fact]
    public void Every_syntax_colour_reads_in_every_theme_and_keeps_its_hue_where_it_can()
    {
        foreach (string id in ThemeIds)
        {
            StyledTheme theme = Theme(id);
            for (int index = 0; index < 16; index++)
            {
                uint ink = StyledContentInk.For(theme, theme.Field, theme.FieldText, index);
                Assert.True(StyledThemeCatalog.Contrast(ink, theme.Field) >= 4.5 || ink == theme.FieldText, $"{theme.Id} {index}");
            }
        }
        StyledTheme light = StyledTheme.Light;
        Assert.Equal(light.CellPalette[2] << 8 | 0xFF, StyledContentInk.For(light, light.Field, light.FieldText, 10)); // light green -> green
        StyledTheme dark = StyledTheme.Dark;
        Assert.Equal(dark.CellPalette[10] << 8 | 0xFF, StyledContentInk.For(dark, dark.Field, dark.FieldText, 10));
    }
}
