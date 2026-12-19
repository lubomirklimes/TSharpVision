using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.HexView;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using TSharpVision.TableView;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6b visual-closure fixture: an 80x25 program (<see cref="ModernDialogApp"/>) that shows, one state at a time, the
/// remaining views built exactly as TVDemo builds them — the help window on TVDemo's help file, the outline demo, the
/// TableView and HexView extension windows, the colour dialog, the change-directory dialog, Tetris (with a loaded board),
/// TVDemo's own custom-<c>Draw</c> dialogs and the Theme dialog over a fake theme controller.
/// </summary>
internal sealed class VisualClosureE6bScene : IDisposable
{
    private readonly IDriver? _previousDriver;
    public readonly NullDriver Driver;
    public readonly ModernDialogApp App;
    public TView? Shown;
    private THelpFile? _help;
    private Fpstream? _helpStream;

    public VisualClosureE6bScene(ushort cols = 80, ushort rows = 25)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        App = new ModernDialogApp();
    }

    private TDeskTop Desk => App.DeskTop!;

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public SemanticSnapshot Capture() => SemanticCapture.BuilderFor(App).Capture(App, ScreenGeneration.Current);

    public (int X, int Y, ushort Type) Caret()
    {
        TView? v = App.current;
        while (v is TGroup g && g.current != null) v = g.current;
        if (v == null || (v.state & Views.sfCursorVis) == 0 || (v.state & Views.sfFocused) == 0) return (-1, -1, 0);
        TPoint p = v.MakeGlobal(v.cursor);
        ushort type = (v.state & Views.sfCursorIns) != 0 ? (ushort)100 : (ushort)20;
        return (p.x, p.y, type);
    }

    /// <summary>Removes the shown view.</summary>
    public void Clear()
    {
        if (Shown is TTetrisWindow tetris) tetris.Game.StopTimer();
        if (Shown?.owner is TGroup owner) owner.Remove(Shown);
        Shown?.ShutDown();
        Shown = null;
        App.Redraw();
    }

    /// <summary>Puts <paramref name="view"/> (centred unless <paramref name="center"/> is false) on the desktop.</summary>
    public CellRect Show(TView view, bool center = true)
    {
        Clear();
        if (center) view.MoveTo(Math.Max(0, (Desk.size.x - view.size.x) / 2), Math.Max(0, (Desk.size.y - view.size.y) / 2));
        Desk.Insert(view);
        Shown = view;
        App.Redraw();
        return Bounds(view);
    }

    public static CellRect Bounds(TView v)
    {
        TPoint a = v.MakeGlobal(new TPoint(0, 0));
        return new CellRect(Math.Max(0, a.x - 1), Math.Max(0, a.y - 1), v.size.x + 4, v.size.y + 3);
    }

    /// <summary>Delivers the posts of background page reads (TableView / HexView) for a while, then redraws.</summary>
    public void Settle()
    {
        for (int round = 0; round < 40; round++)
        {
            while (TEventQueue.DeliverPostedEvent()) { }
            Thread.Sleep(15);
        }
        App.Redraw();
    }

    /// <summary>Sends a key to the focused view chain of the shown view and redraws.</summary>
    public void Key(ushort keyCode)
    {
        TEvent e = default;
        e.What = Events.evKeyDown;
        e.keyDown.keyCode = keyCode;
        e.keyDown.charScan = new CharScanType(keyCode);
        Shown!.HandleEvent(ref e);
        App.Redraw();
    }

    public THelpFile HelpFile()
    {
        if (_help != null) return _help;
        THelpFile.RegisterStreamableTypes();
        _helpStream = new Fpstream(Path.Combine(AppContext.BaseDirectory, "Help", "tvdemo.hlp"));
        _help = new THelpFile(_helpStream);
        return _help;
    }

    public THelpWindow HelpWindow() => new THelpWindow(HelpFile(), THelpViewer.IndexContext);

    /// <summary>TVDemo's outline demo (ControlDemos.OpenOutlineDemo), every node expanded.</summary>
    public static TWindow OutlineWindow(out TOutline outline)
    {
        var win = new TWindow(new TRect(0, 0, 58, 18), "Outline", 1);
        int w = win.size.x, h = win.size.y;
        win.Insert(new TStaticText(new TRect(2, 1, w - 2, 2), "Arrows navigate; +, -, and * expand or collapse."));
        var scroll = new TScrollBar(new TRect(w - 2, 3, w - 1, h - 2));
        win.Insert(scroll);
        var samples = new TNode("Samples", new TNode("TVDemo", null, new TNode("TVTerm")), null);
        var extensions = new TNode("Extensions",
            new TNode("Code Editor", null, new TNode("Hex Viewer", null,
                new TNode("Table Viewer", null, new TNode("Terminal")))), samples);
        var windows = new TNode("Windows", new TNode("Frames", null, new TNode("Desktop")), null) { expanded = false };
        var dialogs = new TNode("Dialogs", new TNode("Input", null, new TNode("Lists")), windows);
        var root = new TNode("TSharpVision", new TNode("Core", dialogs, extensions), null);
        outline = new TOutline(new TRect(2, 3, w - 2, h - 2), null, scroll, root);
        win.Insert(outline);
        win.SelectNext(false);
        return win;
    }

    /// <summary>TVDemo's TableView demo window (ExtensionDemos.OpenTableViewDemo).</summary>
    public static TWindow TableWindow(out TTableView table)
    {
        var win = new TWindow(new TRect(0, 0, 74, 19), "Table Viewer", 1);
        int w = win.size.x, h = win.size.y;
        var vertical = new TScrollBar(new TRect(w - 2, 1, w - 1, h - 2));
        var horizontal = new TScrollBar(new TRect(1, h - 2, w - 2, h - 1));
        win.Insert(vertical);
        win.Insert(horizontal);
        table = new TTableView(new TRect(1, 1, w - 2, h - 2), horizontal, vertical);
        win.Insert(table);
        table.SetDataSource(new DemoTableSource());
        win.SelectNext(false);
        return win;
    }

    /// <summary>TVDemo's HexView demo window (ExtensionDemos.OpenHexViewDemo).</summary>
    public static TWindow HexWindow(out THexView hex)
    {
        var win = new TWindow(new TRect(0, 0, 72, 18), "Hex Viewer", 1);
        int w = win.size.x, h = win.size.y;
        var scroll = new TScrollBar(new TRect(w - 2, 1, w - 1, h - 1));
        win.Insert(scroll);
        hex = new THexView(new TRect(1, 1, w - 2, h - 1), scroll);
        win.Insert(hex);
        hex.SetDataSource(new DemoHexSource());
        win.SelectNext(false);
        return win;
    }

    /// <summary>TVDemo's colour dialog (Colors.OpenColorDialog) on a copy of the program palette.</summary>
    public TColorDialog ColorDialog()
    {
        var groups =
            new TColorGroup("Desktop", new TColorItem("Background", 1)) +
            new TColorGroup("Menu", new TColorItem("Normal", 2) + new TColorItem("Selected", 4)) +
            new TColorGroup("Window", new TColorItem("Frame", 8) + new TColorItem("Title", 9)) +
            new TColorGroup("Dialog", new TColorItem("Frame", 32) + new TColorItem("Title", 34)) +
            new TColorGroup("Button", new TColorItem("Normal", 41) + new TColorItem("Default", 45));
        return new TColorDialog(App.GetPalette().Clone(), groups);
    }

    /// <summary>Tetris with a fixed board: every piece type on the floor, a falling T, an O as the next piece.</summary>
    public static TTetrisWindow Tetris(bool paused = false)
    {
        var win = new TTetrisWindow(new TRect(0, 0, 36, 22));
        var board = new byte[20, 10];
        byte[] floor = [1, 1, 2, 2, 3, 4, 5, 6, 7, 0];
        byte[] above = [0, 7, 7, 6, 0, 5, 5, 0, 1, 1];
        for (int c = 0; c < 10; c++) { board[19, c] = floor[c]; board[18, c] = above[c]; }
        board[17, 2] = 3; board[17, 3] = 3; board[16, 3] = 4;
        win.Game.LoadState(board, piece: 2, rotation: 0, x: 4, y: 6, next: 1, paused: paused, gameOver: false);
        win.Game.StopTimer();
        return win;
    }

    /// <summary>The Theme dialog over a fake controller (two built-ins, one external, one invalid).</summary>
    public static ThemeDialog ThemeDialog(FakeThemes themes) => new(themes, () => { });

    public void Dispose()
    {
        TDisplay.driver = Driver;
        Clear();
        App.ShutDown();
        _helpStream?.Close();
        StyledTestScene.ResetQueue();
        TDisplay.driver = _previousDriver;
    }
}

/// <summary>A theme controller with fixed entries; Apply records its calls.</summary>
internal sealed class FakeThemes : IDemoThemeController
{
    public readonly List<string> Applied = [];
    public int Reloads, Rescans;

    public IReadOnlyList<DemoThemeInfo> Themes { get; } =
    [
        new("classic", "Classic", "built-in (cell renderer)", true, "Classic Turbo Vision cells."),
        new("modern-light", "Modern Light", "built-in", true, "Modern styled presentation."),
        new("acme", "Acme", "external: acme", true, "Extends modern-light."),
        new("broken", "Broken", "external: broken", false, "colors.panel: not a colour"),
    ];

    public string ActiveId { get; private set; } = "modern-light";
    public bool CanReload => ActiveId == "acme";
    public string Status => "Active theme: " + ActiveId;
    public string? Directory => "themes";

    public (bool Ok, string Message) Apply(string id)
    {
        Applied.Add(id);
        if (id == "broken") return (false, "Theme 'broken' is invalid; kept " + ActiveId + ".");
        ActiveId = id;
        return (true, "Applied " + id + ".");
    }

    public (bool Ok, string Message) Reload() { Reloads++; return (true, "Reloaded " + ActiveId + "."); }

    public (bool Ok, string Message) Rescan() { Rescans++; return (true, "Rescanned."); }
}
