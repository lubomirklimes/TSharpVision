using TSharpVision.CodeEditor;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.HexView;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using TSharpVision.TableView;
using TSharpVision.Terminal;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20-R3c: the four extension views in the windows an application gives them, with content of every kind.</summary>
internal static class ExtensionViewsR3cScene
{
    /// <summary>Row 2 is muted, row 3 has a warning label, and columns 1 and 2 hold NULL, an error and a special value.</summary>
    public sealed class MixedRows(int count = 12) : ITableDataSource
    {
        public bool Fail;
        public long Missing = -1;
        public IReadOnlyList<TableColumn> Columns { get; } = [new("Id", 6, TableAlignment.Right), new("Name", 16), new("State", 12), new("Note", 14)];
        public long? RowCount => count;

        public ValueTask<TableRowBlock> ReadRowsAsync(long start, int wanted, CancellationToken cancellationToken)
        {
            if (Fail) throw new IOException("no such table");
            var rows = new TableRow[(int)Math.Clamp(count - start, 0, wanted)];
            for (int i = 0; i < rows.Length; i++)
            {
                long id = start + i;
                rows[i] = new TableRow(
                [
                    new(id.ToString()), id == 1 ? new("NULL", TableCellRole.Null) : new($"Row {id}"),
                    id == 4 ? new("! failed", TableCellRole.Error) : id == 5 ? new("(blob)", TableCellRole.Special) : new("Ready"), new("note"),
                ], role: id == 2 ? TableRowRole.Muted : id == 3 ? TableRowRole.Warning : TableRowRole.Normal, label: id == 3 ? "! 3" : id.ToString());
                if (id == Missing) rows[i] = null!;
            }
            return ValueTask.FromResult(new TableRowBlock(start, rows, start + rows.Length >= count));
        }
    }

    public static TWindow Table(ITableDataSource source, out TTableView table)
    {
        TWindow window = VisualClosureE6bScene.TableWindow(out table);
        table.SetDataSource(source);
        return window;
    }

    public const string Source = """
        // A comment that explains the class.
        #define TRACE
        using System;

        [Serializable]
        public sealed class Sample
        {
            private const int Answer = 42;
            public string Greet(string name) => "Hello " + name;
        }
        """;

    public static TCodeWindow Code(out TCodeEditor editor)
    {
        var window = new TCodeWindow(new TRect(0, 0, 70, 18), null, 1);
        editor = window.CodeEditor;
        editor.SetSyntaxScope("source.cs");
        string text = Source.ReplaceLineEndings("\n");
        editor.InsertText(text.ToCharArray(), (uint)text.Length, false);
        editor.SetCurPtr(0, 0);
        return window;
    }

    /// <summary>In a gray window, whose own text pair (0x70) a program may use too.</summary>
    public static TWindow Terminal(out TTerminal terminal)
    {
        var window = new TWindow(new TRect(0, 0, 60, 16), "Terminal", 1) { palette = (short)Views.wpGrayWindow };
        var bar = window.StandardScrollBar(Views.sbVertical);
        terminal = new TTerminal(new TRect(1, 1, 59, 15));
        terminal.AttachVerticalScrollBar(bar);
        window.Insert(terminal);
        terminal.Write("plain \x1b[31mred\x1b[0m \x1b[30;47mblack on gray\x1b[0m \x1b[1;32mbright green\x1b[0m\r\n$ ");
        return window;
    }

    public static StyledTheme Theme(string id) => StyledTheme.FromId(id) ?? PackagedThemes.Get(id);

    /// <summary>The colours of one styled frame, from the CPU half of the pipeline.</summary>
    public sealed class Frame
    {
        public const int CellW = 10, CellH = 20;
        private readonly StyledTheme _theme;

        public Frame(VisualClosureE6bScene scene, StyledTheme theme, TerminalGpuPipeline.StyledCpuState? state = null)
        {
            _theme = theme;
            Screen = scene.Screen;
            Snapshot = scene.Capture();
            State = state ?? new TerminalGpuPipeline.StyledCpuState();
            State.CellPalette = theme.CellPalette;
            (int x, int y, ushort type) = scene.Caret();
            Assert.True(TerminalGpuPipeline.PrepareStyledCpu(Snapshot, theme, Screen, Screen.Width, Screen.Height, CellW, CellH, 1f, x, y, type, State));
        }

        public TerminalGpuPipeline.StyledCpuState State { get; }
        public SemanticSnapshot Snapshot { get; }
        public ScreenBuffer Screen { get; }

        public SemanticNode Node(SemanticRole role) => Assert.Single(Snapshot.Nodes.ToArray(), n => n.Role == role);

        public byte Treatment(int x, int y) => State.FrameMask[y * (int)Screen.Width + x];

        public (uint Ink, uint Paper) At(int x, int y)
        {
            TScreenChar cell = Screen.GetChar((uint)x, (uint)y);
            uint ink = _theme.CellPalette[(byte)cell.Attr & 15] << 8 | 0xFF, paper = _theme.CellPalette[(byte)cell.Attr >> 4] << 8 | 0xFF;
            if (Treatment(x, y) == CellTreatmentMask.Keep) return (ink, paper);
            uint glyph = State.GlyphColors[y * (int)Screen.Width + x];
            if (glyph != 0) ink = glyph;
            float px = (x + 0.5f) * CellW, py = (y + 0.5f) * CellH;
            foreach (StyledShapeInstance s in State.Batch.Underlay)
                if (s.ShapeKind == StyledShapeKind.RoundedRect && s.FillA == 0xFF
                    && px >= s.X0 && px < s.X1 && py >= s.Y0 && py < s.Y1 && px >= s.ClipX0 && px < s.ClipX1 && py >= s.ClipY0 && py < s.ClipY1)
                    paper = s.FillRgba;
            return (ink, paper);
        }

        /// <summary>Every visible character of the node whose ink does not reach 4.5:1 on what is under it.</summary>
        public List<string> Unreadable(SemanticRole role)
        {
            var found = new List<string>();
            foreach (CellRect r in Snapshot.VisibleOf(Node(role)))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                    {
                        char c = Screen.GetChar((uint)x, (uint)y).Character;
                        if (c is ' ' or '\0' || Treatment(x, y) == CellTreatmentMask.Replace) continue;
                        (uint ink, uint paper) = At(x, y);
                        double ratio = StyledThemeCatalog.Contrast(ink, paper);
                        if (ratio < 4.5) found.Add($"'{c}' at {x},{y}: {ink:X8} on {paper:X8} = {ratio:0.0}");
                    }
            return found;
        }

        /// <summary>The cell of the first occurrence of <paramref name="text"/> on the screen.</summary>
        public (int X, int Y) Find(string text)
        {
            for (uint y = 0; y < Screen.Height; y++)
            {
                string row = string.Concat(Enumerable.Range(0, (int)Screen.Width).Select(x => Screen.GetChar((uint)x, y).Character));
                int at = row.IndexOf(text, StringComparison.Ordinal);
                if (at >= 0) return (at, (int)y);
            }
            throw new InvalidOperationException($"'{text}' is not on the screen.");
        }
    }
}
