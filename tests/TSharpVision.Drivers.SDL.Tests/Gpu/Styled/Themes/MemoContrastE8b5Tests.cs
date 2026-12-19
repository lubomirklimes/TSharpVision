using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-5, device-free: what a stock memo is drawn with (the effective ink and paper of every cell, from the same
/// CPU preparation the GPU frame uses), that its selection parts are the cells it draws as selected, and that the
/// diagnostics name those colours.
/// </summary>
[Collection("SDL initialization")]
public sealed class MemoContrastE8b5Tests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    public static TheoryData<string> SevenThemes()
    {
        var data = new TheoryData<string>();
        foreach (string id in MemoContrastE8b5Scene.Themes) data.Add(id);
        return data;
    }

    private static SemanticNode MemoNode(SemanticSnapshot scene) =>
        scene.Nodes.ToArray().Single(node => node.TypeName!.EndsWith("Memo", StringComparison.Ordinal));

    private static byte Attr(MemoContrastE8b5Scene scene, int x, int y)
    {
        TPoint at = scene.At(x, y);
        return (byte)scene.Screen.GetChar((uint)at.x, (uint)at.y).Attr;
    }

    // ── What is drawn ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_memos_two_pairs_follow_the_window_palette_and_no_state()
    {
        using var host = new VisualClosureE6bScene();
        foreach (int kind in new[] { -1, (int)Views.wpBlueWindow, (int)Views.wpCyanWindow, (int)Views.wpGrayWindow })
        {
            var bounds = new TRect(0, 0, 30, 10);
            TWindow window = kind < 0 ? new TDialog(bounds, "dialog") : new TWindow(bounds, "window", 0) { palette = (short)kind };
            var memo = new TMemo(new TRect(1, 1, 28, 8), null, null, null, 64);
            window.Insert(memo);
            host.Show(window);
            foreach (ushort state in new[] { Views.sfFocused, Views.sfActive, Views.sfDisabled })
                foreach (bool on in new[] { true, false })
                {
                    memo.SetState(state, on);
                    int body = kind == (int)Views.wpCyanWindow ? 0x70 : 0x30;
                    Assert.Equal((body, 0x2F), (memo.GetColor(1) & 0xFF, memo.GetColor(2) & 0xFF));
                }
        }
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Kept_cell_colours_are_those_of_the_windows_own_attributes(string computer)
    {
        StyledTheme theme = MemoContrastE8b5Scene.Theme(computer);
        using var host = new VisualClosureE6bScene();
        var window = new TWindow(new TRect(0, 0, 30, 10), "cyan", 0) { palette = (short)Views.wpCyanWindow };
        var memo = new TMemo(new TRect(1, 1, 28, 8), null, null, null, 64);
        window.Insert(memo);
        host.Show(window);
        var state = new TerminalGpuPipeline.StyledCpuState { CellPalette = theme.CellPalette };
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(host.Capture(), theme, host.Screen, host.Screen.Width, host.Screen.Height,
            CellW, CellH, 1f, -1, -1, 0, state));
        TPoint at = memo.MakeGlobal(new TPoint(0, 0));
        Assert.Equal(theme.CellPalette[0] << 8 | 0xFF, state.GlyphColors[at.y * (int)host.Screen.Width + at.x]);
        Assert.Contains(state.Batch.Underlay.ToArray(), s => s.FillRgba == (theme.CellPalette[7] << 8 | 0xFF)
            && s.X0 == at.x * CellW && s.Y0 == at.y * CellH);
    }

    [Theory]
    [MemberData(nameof(SevenThemes))]
    public void Normal_and_selected_text_read_at_4_5_in_every_state(string id)
    {
        StyledTheme theme = MemoContrastE8b5Scene.Theme(id);
        using var scene = new MemoContrastE8b5Scene();
        scene.SelectSecondLine();
        bool cells = id is PackagedThemes.ComputerId or "atari-8";
        Assert.Equal(cells, StyledContrastRules.MemoUsesCellPalette(theme));
        uint Cell(int index) => theme.CellPalette[index] << 8 | 0xFF;

        Check("focused");
        scene.Input.Select();
        Check("unfocused");
        scene.Dialog.SetState(Views.sfActive, false);
        Check("inactive");
        scene.Memo.SetState(Views.sfDisabled, true);
        Check("disabled");

        void Check(string state)
        {
            scene.Redraw();
            Drawn frame = Drawn.Of(scene, theme);
            (uint ink, uint paper) = frame.At(scene.At(3, 0));
            (uint selectedInk, uint selectedPaper) = frame.At(scene.At(3, 1));
            Assert.Equal((0x30, 0x2F), (Attr(scene, 3, 0), Attr(scene, 3, 1)));
            Assert.Equal(cells ? (Cell(0), Cell(3)) : (theme.FieldText, theme.Field), (ink, paper));
            Assert.Equal(cells ? (Cell(15), Cell(2)) : (theme.SelectionText, theme.Selection), (selectedInk, selectedPaper));
            double normal = StyledThemeCatalog.Contrast(ink, paper), selected = StyledThemeCatalog.Contrast(selectedInk, selectedPaper);
            Assert.True(normal >= 4.5 && selected >= 4.5, $"{id} {state}: {normal:0.00}, selection {selected:0.00}");
            // To the last cell of the last row, where there is no text.
            Assert.Equal(paper, frame.At(scene.At(scene.Memo.size.x - 2, scene.Memo.size.y - 2)).Paper);
        }
    }

    [Theory]
    [InlineData("modern-light", true)]
    [InlineData("fixture-computer", false)]
    [AtariInlineData("atari-8", false)]
    public void The_caret_is_the_fields_in_a_field_and_the_classic_one_on_cell_colours(string id, bool styled)
    {
        using var scene = new MemoContrastE8b5Scene();
        Drawn frame = Drawn.Of(scene, MemoContrastE8b5Scene.Theme(id));
        Assert.Equal(styled, frame.State.StyledCaret);
        (int x, int y, _) = scene.Caret();
        byte expected = styled ? CellTreatmentMask.GlyphOnly : CellTreatmentMask.Keep;
        Assert.Equal(expected, frame.State.FrameMask[y * (int)scene.Screen.Width + x]);
    }

    // ── The parts are the cells ──────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("none", 0)]
    [InlineData("one line", 0)]
    [InlineData("all", 0)]
    [InlineData("middle", 0)]
    [InlineData("tabs and wide", 0)]
    [InlineData("tabs and wide", 3)]
    [InlineData("long", 0)]
    [InlineData("long", 37)]
    [InlineData("scrolled down", 0)]
    [InlineData("to the end", 0)]
    public void Selection_parts_are_exactly_the_cells_drawn_as_selected(string what, int left)
    {
        using var scene = new MemoContrastE8b5Scene();
        string text = what switch
        {
            "tabs and wide" => "a\tb 中文 é \U0001F600 end\r\n\tnext",
            "long" => new string('x', 130) + "\nshort",
            "scrolled down" => string.Join('\n', Enumerable.Range(0, 30).Select(i => $"line {i}")),
            _ => MemoContrastE8b5Scene.Text,
        };
        scene.SetText(text);
        uint end = (uint)text.Length;
        (uint from, uint to) = what switch
        {
            "none" => (0u, 0u),
            "one line" => (2u, 8u),
            "middle" => (5u, 30u),
            "tabs and wide" => (1u, end - 2),
            "long" => (20u, 120u),
            "scrolled down" => (40u, 170u),
            "to the end" => (end - 4, end),
            _ => (0u, end),
        };
        scene.Memo.SetSelect(from, to, false);
        if (left > 0) scene.Memo.ScrollTo(left, 0);
        if (what == "scrolled down") scene.Memo.ScrollTo(0, 7);
        scene.Redraw();

        SemanticSnapshot snapshot = scene.Capture();
        SemanticNode node = MemoNode(snapshot);
        var parts = new bool[scene.Memo.size.x, scene.Memo.size.y];
        TPoint origin = scene.At(0, 0);
        foreach (SemanticPart part in snapshot.PartsOf(node).ToArray())
        {
            Assert.Equal(SemanticRole.TextSelection, part.Role);
            for (int x = part.Bounds.X; x < part.Bounds.Right; x++) parts[x - origin.x, part.Bounds.Y - origin.y] = true;
        }
        for (int y = 0; y < scene.Memo.size.y; y++)
            for (int x = 0; x < scene.Memo.size.x; x++)
                Assert.True(parts[x, y] == (Attr(scene, x, y) == 0x2F), $"{what}, left {left}: cell {x},{y}");
    }

    [Fact]
    public void Editing_and_selecting_work_and_the_parts_follow()
    {
        using var scene = new MemoContrastE8b5Scene();
        scene.SetText("abcdef\nsecond");
        scene.Memo.SetCurPtr(0, 0);
        Key(Keys.kbRight, shift: true);
        Key(Keys.kbRight, shift: true);
        Assert.Equal((0u, 2u), (scene.Memo.selStart, scene.Memo.selEnd));
        Assert.Equal(2, Assert.Single(Parts()).Bounds.Width);

        Key(Keys.kbDel);
        Assert.Equal("cdef\nsecond", Text());
        Assert.Empty(Parts());

        Key((ushort)'Z');
        Assert.Equal("Zcdef\nsecond", Text());
        Assert.Equal((1, 0), (scene.Memo.cursor.x, scene.Memo.cursor.y));

        SemanticPart[] Parts()
        {
            SemanticSnapshot snapshot = scene.Capture();
            return snapshot.PartsOf(MemoNode(snapshot)).ToArray();
        }

        string Text()
        {
            var data = new TMemoData(2048);
            scene.Memo.GetData(data);
            return new string(data.buffer, 0, (int)data.length);
        }

        void Key(ushort code, bool shift = false)
        {
            TEvent e = default;
            e.What = Events.evKeyDown;
            e.keyDown.keyCode = code;
            e.keyDown.charScan = new CharScanType(code);
            if (code < 0x80) e.keyDown.text = ((char)code).ToString();
            if (shift) e.keyDown.controlKeyState = Keys.kbShift;
            scene.Memo.HandleEvent(ref e);
            scene.Redraw();
        }
    }

    [Fact]
    public void A_capture_changes_no_cell_and_no_editor_state()
    {
        using var scene = new MemoContrastE8b5Scene();
        scene.SelectSecondLine();
        TScreenChar[] cells = scene.Screen.Data.ToArray();
        TMemo m = scene.Memo;
        var before = (m.selStart, m.selEnd, m.curPtr, m.drawPtr, m.drawLine, m.modified, m.curPos.x, m.curPos.y);
        SemanticSnapshot first = scene.Capture(), second = scene.Capture();
        Assert.Equal(before, (m.selStart, m.selEnd, m.curPtr, m.drawPtr, m.drawLine, m.modified, m.curPos.x, m.curPos.y));
        Assert.Equal(cells, scene.Screen.Data.ToArray());
        Assert.True(second.SharesSceneWith(first));
    }

    // ── What stays as it was ─────────────────────────────────────────────────────────────────────────────────────────

    private sealed class SelfDrawnMemo(TRect bounds) : TMemo(bounds, null, null, null, 2048)
    {
        public override void Draw() => base.Draw();
    }

    private sealed class RecolouredMemo(TRect bounds) : TMemo(bounds, null, null, null, 2048)
    {
        private static readonly TPalette s_palette = new("\x06\x07", 2);

        public override TPalette GetPalette() => s_palette;
    }

    private sealed class KeyHandlingMemo(TRect bounds) : TMemo(bounds, null, null, null, 2048)
    {
        public override void HandleEvent(ref TEvent ev) => base.HandleEvent(ref ev);
    }

    [Theory]
    [InlineData("stock", true)]
    [InlineData("keys", true)]
    [InlineData("draw", false)]
    [InlineData("palette", false)]
    public void Only_a_memo_with_stock_drawing_and_colours_is_a_field(string kind, bool described)
    {
        using var scene = new MemoContrastE8b5Scene(bounds => kind switch
        {
            "draw" => new SelfDrawnMemo(bounds),
            "palette" => new RecolouredMemo(bounds),
            "keys" => new KeyHandlingMemo(bounds),
            _ => new TMemo(bounds, null, null, null, 2048),
        });
        SemanticNode node = MemoNode(scene.Capture());
        Assert.Equal(described ? SemanticRole.Memo : SemanticRole.Unknown, node.Role);
        Assert.Equal(described ? CellTreatment.GlyphOnly : CellTreatment.Keep, node.Treatment);
    }

    [Fact]
    public void Raw_cells_keep_their_cells_and_editors_fields_and_lists_have_their_adapters()
    {
        using var host = new VisualClosureE6bScene();
        var window = new TWindow(new TRect(0, 0, 70, 20), "content", 0);
        window.Insert(new TEditor(new TRect(1, 1, 30, 6), null, null, null, 64));
        window.Insert(new TFileEditor(new TRect(31, 1, 60, 6), null, null, null, ""));
        window.Insert(new TSharpVision.TableView.TTableView(new TRect(1, 7, 30, 12), null, null));
        window.Insert(new RawCells(new TRect(31, 7, 60, 12)));
        window.Insert(new TInputLine(new TRect(1, 13, 30, 14), 20));
        window.Insert(new TListBox(new TRect(31, 13, 60, 16), 1, null));
        host.Show(window);
        SemanticNode[] nodes = host.Capture().Nodes.ToArray();
        SemanticNode raw = nodes.Single(n => n.TypeName!.EndsWith(nameof(RawCells), StringComparison.Ordinal));
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (raw.Role, raw.Treatment));
        foreach (string type in new[] { nameof(TEditor), nameof(TFileEditor) }) // since TV20-R3d
        {
            SemanticNode node = nodes.Single(n => n.TypeName == type);
            Assert.Equal((SemanticRole.CodeText, CellTreatment.GlyphOnly), (node.Role, node.Treatment));
        }
        Assert.Equal(SemanticRole.Table, nodes.Single(n => n.TypeName == "TTableView").Role); // since TV20-R3c
        Assert.Equal(SemanticRole.InputLine, nodes.Single(n => n.TypeName == nameof(TInputLine)).Role);
        Assert.Equal(SemanticRole.ListBox, nodes.Single(n => n.TypeName == nameof(TListBox)).Role);
    }

    private sealed class RawCells(TRect bounds) : TView(bounds)
    {
        public override void Draw()
        {
            var buffer = new TDrawBuffer();
            for (int y = 0; y < size.y; y++)
            {
                buffer.moveChar(0, 'x', y % 2 == 0 ? (ushort)0x30 : (ushort)0x2F, size.x);
                WriteLine(0, y, size.x, 1, buffer);
            }
        }
    }

    // ── Diagnostics ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static StyledThemeDocument Custom(params (string Key, string Colour)[] colours)
    {
        StyledThemeDocument document = StyledThemeDocument.Create("custom", "Custom", "", "modern-light", null);
        foreach ((string key, string colour) in colours) Assert.True(document.SetColor(key, colour));
        return document;
    }

    [Fact]
    public void A_low_memo_in_a_custom_theme_is_a_warning_everywhere()
    {
        StyledThemeDocument document = Custom(
            ("colors.field", "#808080"), ("colors.fieldText", "#909090"),
            ("colors.selection", "#707070"), ("colors.selectionText", "#858585"));
        StyledThemeContrast[] memo = [.. document.GetContrast()!.Where(p => p.Usage.Contains("memo", StringComparison.Ordinal))];
        Assert.Equal(["colors.fieldText", "colors.selectionText"], memo.Select(p => p.ForegroundKey));
        Assert.Equal(["colors.field", "colors.selection"], memo.Select(p => p.BackgroundKey));
        Assert.All(memo, pair => Assert.True(!pair.IsAdvisory && pair.Minimum == 4.5 && pair.Ratio < 4.5, pair.Usage));

        Assert.Contains(document.Warnings, w => w.StartsWith("low contrast: fieldText on field", StringComparison.Ordinal));
        Assert.Contains(document.Warnings, w => w.StartsWith("low contrast: selectionText on selection", StringComparison.Ordinal));

        using var files = new ThemeTestFiles();
        document.SaveAs(files.Root, "custom", "Custom");
        StyledThemeEntry entry = StyledThemeCatalog.Discover(files.Root).Find("custom")!;
        Assert.Equal(
            ["low contrast: fieldText on field", "low contrast: selectionText on selection"],
            entry.Warnings.Where(w => w.StartsWith("low contrast", StringComparison.Ordinal)).Select(w => w[..w.IndexOf(" is ", StringComparison.Ordinal)]));
        Assert.Equal("#808080", StyledThemeDocument.Open(Path.Combine(files.Root, "custom", "theme.json")).GetColor("colors.field"));
    }

    [Fact]
    public void Readable_cell_pairs_are_the_memos_and_are_text_not_notes()
    {
        StyledThemeDocument document = Custom(("cellPalette.black", "#000000"), ("cellPalette.cyan", "#00AAAA"));
        StyledThemeContrast[] memo = [.. document.GetContrast()!.Where(p => p.Usage.Contains("memo", StringComparison.Ordinal))];
        Assert.Equal(["cellPalette.black", "cellPalette.white"], memo.Select(p => p.ForegroundKey));
        Assert.All(memo, pair => Assert.True(!pair.IsAdvisory && pair.Ratio >= pair.Minimum, pair.Usage));
    }

    [Theory]
    [InlineData("cellPalette.cyan", "#00AAAA")]
    [InlineData("cellPalette.green", "#00AA00")]
    [InlineData("cellPalette.black", "#000000")]
    public void A_candidate_never_reorders_the_pairs(string key, string colour)
    {
        StyledThemeContrast[] before = [.. Custom().GetContrast()!], after = [.. Custom((key, colour)).GetContrast()!];
        Assert.Equal(before.Select(Keys), after.Select(Keys));

        static string Keys(StyledThemeContrast pair) => $"{pair.ForegroundKey}>{pair.BackgroundKey}";
    }

    /// <summary>One frame's effective colours, from the CPU half of the styled pipeline.</summary>
    private sealed class Drawn
    {
        private readonly StyledTheme _theme;
        private readonly ScreenBuffer _screen;

        public TerminalGpuPipeline.StyledCpuState State { get; }

        private Drawn(MemoContrastE8b5Scene scene, StyledTheme theme)
        {
            _theme = theme;
            _screen = scene.Screen;
            State = new TerminalGpuPipeline.StyledCpuState { CellPalette = theme.CellPalette };
            (int x, int y, ushort type) = scene.Caret();
            Assert.True(TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), theme, _screen, _screen.Width, _screen.Height,
                CellW, CellH, 1f, x, y, type, State));
        }

        public static Drawn Of(MemoContrastE8b5Scene scene, StyledTheme theme) => new(scene, theme);

        public (uint Ink, uint Paper) At(TPoint cell)
        {
            int index = cell.y * (int)_screen.Width + cell.x;
            TScreenChar c = _screen.GetChar((uint)cell.x, (uint)cell.y);
            uint ink = _theme.CellPalette[(byte)c.Attr & 15] << 8 | 0xFF;
            uint paper = _theme.CellPalette[(byte)c.Attr >> 4] << 8 | 0xFF;
            if (State.FrameMask[index] == CellTreatmentMask.Keep) return (ink, paper);
            if (State.GlyphColors[index] != 0) ink = State.GlyphColors[index];

            // The topmost underlay shape over the middle of the cell.
            float x = (cell.x + 0.5f) * CellW, y = (cell.y + 0.5f) * CellH;
            foreach (StyledShapeInstance s in State.Batch.Underlay)
                if (s.ShapeKind == StyledShapeKind.RoundedRect && s.FillA == 0xFF
                    && x >= s.X0 && x < s.X1 && y >= s.Y0 && y < s.Y1
                    && x >= s.ClipX0 && x < s.ClipX1 && y >= s.ClipY0 && y < s.ClipY1)
                    paper = s.FillRgba;
            return (ink, paper);
        }
    }
}
