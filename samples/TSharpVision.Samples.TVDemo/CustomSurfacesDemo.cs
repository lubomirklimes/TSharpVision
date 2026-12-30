using TSharpVision.Constants;

namespace TSharpVision.Samples.TVDemo;

// A small two-panel program made of views that draw themselves: a menu bar and a status line with their own Draw, a list
// with columns, marks and a cursor, a source viewer and a command prompt. In the classic look their own colors decide.
// Each of them also overrides DescribeSurface, so the Light and Dark themes can color it. Only public members are used.

internal sealed class SurfacesMenuBar(TRect bounds, TMenu menu) : TMenuBar(bounds, menu)
{
    public string Indicator { get; set; } = "2 panels";

    public override void Draw()
    {
        base.Draw();
        if (size.x > 40) WriteStr(size.x - Indicator.Length - 1, 0, Indicator, (byte)GetColor(1));
    }

    protected override void DescribeSurface(SurfaceDescription surface)
    {
        // Still a menu bar with the items where TMenuBar has them; only the indicator is new.
        surface.UseBuiltInRole();
        if (size.x > 40)
            surface.AddRegion(SurfaceRegion.SecondaryText, new TRect(size.x - Indicator.Length - 1, 0, size.x - 1, 1));
    }
}

internal sealed class SurfacesStatusLine(TRect bounds, TStatusDef defs) : TStatusLine(bounds, defs)
{
    public override void Draw() => base.Draw();

    protected override void DescribeSurface(SurfaceDescription surface) => surface.UseBuiltInRole();
}

internal sealed class SurfacesFileList : TView
{
    public sealed record Row(string Name, string Size, bool Missing = false);

    private const int SizeWidth = 9;
    // Text, titles, marked text, cursor: entries of the application's palette.
    private static readonly TPalette Colors = new("\x08\x09\x0D\x0E", 4);

    public SurfacesFileList(TRect bounds) : base(bounds)
    {
        options |= Views.ofSelectable | Views.ofFirstClick;
        growMode = Views.gfGrowHiY;
    }

    public List<Row> Rows { get; } =
    [
        new("..", "UP"), new("docs", "DIR"), new("src", "DIR"), new("Program.cs", "2 418"), new("README.md", "5 120"),
        new("lost.link", "missing", Missing: true), new("notes.txt", "812"), new("data.bin", "65 536"),
    ];
    public HashSet<int> Marked { get; } = [3, 5];
    public int Current { get; private set; } = 2;

    private int NameWidth => Math.Max(0, size.x - SizeWidth - 1);
    private bool HasFocus => (state & Views.sfFocused) != 0;

    public override TPalette GetPalette() => Colors;

    public override void Draw()
    {
        Span<TScreenChar> cells = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(cells);
        for (int y = 0; y < size.y; y++)
        {
            int row = y - 1;
            byte color = (byte)GetColor((ushort)(y == 0 ? 2 : Marked.Contains(row) ? 3 : 1));
            // Without the focus the cursor is only brighter text, as in a two-panel file manager.
            if (row == Current && HasFocus) color = (byte)(GetColor(4) & 0xF0 | (Marked.Contains(row) ? color & 0x0F : GetColor(4) & 0x0F));
            else if (row == Current && !Marked.Contains(row)) color = (byte)GetColor(2);
            b.moveChar(0, ' ', color, size.x);
            if (y == 0)
            {
                b.moveStr(1, "Name", color);
                b.moveStr(NameWidth + 2, "Size", color);
            }
            else if (row < Rows.Count)
            {
                b.moveStr(1, Rows[row].Name, color, NameWidth - 1, 0);
                b.moveStr(size.x - 1 - Rows[row].Size.Length, Rows[row].Size, color);
            }
            b.moveChar(NameWidth, '│', color, 1);
            WriteLine(0, y, size.x, 1, b);
        }
    }

    protected override void DescribeSurface(SurfaceDescription surface)
    {
        surface.SetRole(SurfaceRole.List);
        surface.AddRegion(SurfaceRegion.Heading, new TRect(0, 0, size.x, 1));
        for (int row = 0; row < Math.Min(Rows.Count, size.y - 1); row++)
        {
            var state = SurfaceItemState.None;
            if (row == Current) state |= SurfaceItemState.Current | (HasFocus ? SurfaceItemState.Active : 0);
            if (Marked.Contains(row)) state |= SurfaceItemState.Marked;
            surface.AddRegion(SurfaceRegion.Item, new TRect(0, row + 1, size.x, row + 2), state);
            if (Rows[row].Missing) surface.AddRegion(SurfaceRegion.Alert, new TRect(NameWidth + 1, row + 1, size.x, row + 2));
        }
        // Last, so that the line keeps its quiet color on every row.
        surface.AddRegion(SurfaceRegion.Separator, new TRect(NameWidth, 0, NameWidth + 1, size.y));
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Views.sfFocused) != 0) DrawView(); // the cursor looks different, and so does its description
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evMouseDown)
        {
            MoveTo(MakeLocal(ev.mouse.where).y - 1);
            ClearEvent(ref ev);
        }
        if (ev.What != Events.evKeyDown) return;
        switch (ev.keyDown.keyCode)
        {
            case Keys.kbUp: MoveTo(Current - 1); break;
            case Keys.kbDown: MoveTo(Current + 1); break;
            case Keys.kbIns:
                if (!Marked.Remove(Current)) Marked.Add(Current);
                MoveTo(Current + 1);
                break;
            default: return;
        }
        ClearEvent(ref ev);
    }

    public void MoveTo(int row)
    {
        Current = Math.Clamp(row, 0, Rows.Count - 1);
        DrawView();
    }
}

internal sealed class SurfacesDocument : TView
{
    private const int Gutter = 4;
    // Text, line numbers, keywords, comments, selection.
    private static readonly TPalette Colors = new("\x0D\x08\x09\x0A\x0E", 5);
    private static readonly string[] Keywords = ["using", "public", "class", "static", "void", "return", "new"];

    public SurfacesDocument(TRect bounds) : base(bounds)
    {
        options |= Views.ofSelectable | Views.ofFirstClick;
        growMode = Views.gfGrowHiX | Views.gfGrowHiY;
        ShowCursor();
        MoveCaret(7, 3);
    }

    public string[] Lines { get; } =
    [
        "// Views that draw themselves", "using TSharpVision;", "", "public class Panel : TView", "{",
        "    // Draw, then describe", "    public Panel(TRect r) : base(r) { }", "}",
    ];
    public TPoint Caret { get; private set; }

    public override TPalette GetPalette() => Colors;

    // The word at the caret, as cells of the view.
    private TRect Word()
    {
        string line = Lines[Caret.y];
        int a = Math.Min(Caret.x, line.Length), b = a;
        while (a > 0 && char.IsLetter(line[a - 1])) a--;
        while (b < line.Length && char.IsLetter(line[b])) b++;
        return new TRect(Gutter + a, Caret.y, Gutter + b, Caret.y + 1);
    }

    public override void Draw()
    {
        Span<TScreenChar> cells = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(cells);
        TRect word = Word();
        for (int y = 0; y < size.y; y++)
        {
            b.moveChar(0, ' ', GetColor(1), size.x);
            if (y < Lines.Length)
            {
                string line = Lines[y];
                b.moveStr(0, $"{y + 1,3}", GetColor(2));
                b.moveStr(Gutter, line, GetColor((ushort)(line.TrimStart().StartsWith("//") ? 4 : 1)));
                foreach (string keyword in Keywords)
                    if (line.IndexOf(keyword + " ", StringComparison.Ordinal) is >= 0 and int at) b.moveStr(Gutter + at, keyword, GetColor(3));
                if (y == word.a.y)
                    for (int x = word.a.x; x < Math.Min(word.b.x, size.x); x++) b.putAttribute(x, GetColor(5));
            }
            WriteLine(0, y, size.x, 1, b);
        }
    }

    protected override void DescribeSurface(SurfaceDescription surface)
    {
        surface.SetRole(SurfaceRole.Document);
        surface.KeepTextColors(GetColor(1)); // keywords and comments stay different from the text
        surface.AddRegion(SurfaceRegion.SecondaryText, new TRect(0, 0, Gutter, size.y));
        surface.AddRegion(SurfaceRegion.Selection, Word());
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evKeyDown) return;
        switch (ev.keyDown.keyCode)
        {
            case Keys.kbUp: MoveCaret(Caret.x, Caret.y - 1); break;
            case Keys.kbDown: MoveCaret(Caret.x, Caret.y + 1); break;
            case Keys.kbLeft: MoveCaret(Caret.x - 1, Caret.y); break;
            case Keys.kbRight: MoveCaret(Caret.x + 1, Caret.y); break;
            default: return;
        }
        ClearEvent(ref ev);
    }

    private void MoveCaret(int x, int y)
    {
        y = Math.Clamp(y, 0, Lines.Length - 1);
        Caret = new TPoint(Math.Clamp(x, 0, Lines[y].Length), y);
        SetCursor(Gutter + Caret.x, Caret.y);
        DrawView();
    }
}

/// <summary>A prompt with an input line, white on black like the command line of a shell.</summary>
internal sealed class SurfacesPrompt : TGroup
{
    private sealed class PromptInput : TInputLine
    {
        public PromptInput(TRect bounds) : base(bounds, 120) => growMode = Views.gfGrowHiX;

        public override byte MapColor(int index) => index == 3 ? (byte)0x70 : (byte)0x07;

        // An input line in other colors: the theme draws it as any other.
        protected override void DescribeSurface(SurfaceDescription surface) => surface.UseBuiltInRole();
    }

    public const string Prompt = " C:\\Demo> ";

    public SurfacesPrompt(TRect bounds) : base(bounds)
    {
        options |= Views.ofSelectable;
        growMode = Views.gfGrowLoY | Views.gfGrowHiX | Views.gfGrowHiY;
        Input = new PromptInput(new TRect(Prompt.Length, 0, size.x, 1));
        Insert(Input);
    }

    public TInputLine Input { get; }

    public override byte MapColor(int index) => 0x07;

    public override void Draw()
    {
        base.Draw();
        WriteStr(0, 0, Prompt, (byte)GetColor(1));
    }

    protected override void DescribeSurface(SurfaceDescription surface) => surface.SetRole(SurfaceRole.Panel);
}

internal sealed class CustomSurfacesScreen : TGroup
{
    public CustomSurfacesScreen(TRect bounds) : base(bounds)
    {
        growMode = Views.gfGrowHiX | Views.gfGrowHiY;
        eventMask = 0xFFFF;
        int w = size.x, h = size.y, middle = Math.Min(34, w / 2);
        var file = new TMenuItem("~C~lose", ShowcaseCmd.CustomSurfacesClose, Keys.kbNoKey, Views.hcNoContext, "Esc");
        var search = new TMenuItem("~S~earch", Keys.kbAltS, new TMenu(new TMenuItem("~F~ind", ShowcaseCmd.CustomSurfacesClose, Keys.kbNoKey))) { Disabled = true };
        Bar = new SurfacesMenuBar(new TRect(0, 0, w, 1), new TMenu(new TMenuItem("~F~ile", Keys.kbAltF, new TMenu(file), Views.hcNoContext, search)));
        Files = new SurfacesFileList(new TRect(0, 1, middle, h - 2));
        Document = new SurfacesDocument(new TRect(middle, 1, w, h - 2));
        Prompt = new SurfacesPrompt(new TRect(0, h - 2, w, h - 1));
        Status = new SurfacesStatusLine(new TRect(0, h - 1, w, h), new TStatusDef(0, 0xFFFF,
            new TStatusItem("~Esc~ Close", Keys.kbEsc, ShowcaseCmd.CustomSurfacesClose,
            new TStatusItem("~Tab~ Next view", Keys.kbNoKey, ShowcaseCmd.CustomSurfacesNext,
            new TStatusItem("~F5~ Zoom", Keys.kbNoKey, Views.cmZoom,
            new TStatusItem("~F10~ Menu", Keys.kbF10, Views.cmMenu))))));
        foreach (TView view in new TView[] { Bar, Files, Document, Prompt, Status }) Insert(view);
        Files.Select();
    }

    public SurfacesMenuBar Bar { get; }
    public SurfacesFileList Files { get; }
    public SurfacesDocument Document { get; }
    public SurfacesPrompt Prompt { get; }
    public SurfacesStatusLine Status { get; }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        bool key = ev.What == Events.evKeyDown;
        if (key && ev.keyDown.keyCode is Keys.kbTab or Keys.kbShiftTab) SelectNext(ev.keyDown.keyCode == Keys.kbShiftTab);
        else if (ev.What == Events.evCommand && ev.message.command == ShowcaseCmd.CustomSurfacesNext) SelectNext(false);
        else if (ev.What == Events.evCommand && ev.message.command == ShowcaseCmd.CustomSurfacesClose && (state & Views.sfModal) != 0)
            EndModal(Views.cmCancel);
        else return;
        ClearEvent(ref ev);
    }
}

public partial class TVDemoApp
{
    // Over the whole program, its own bars included.
    private void OpenCustomSurfacesDemo()
    {
        var screen = new CustomSurfacesScreen(GetExtent());
        try { ExecView(screen); }
        finally { screen.ShutDown(); }
    }
}
