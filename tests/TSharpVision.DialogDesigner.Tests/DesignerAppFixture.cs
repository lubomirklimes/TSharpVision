using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Designer;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// A running designer on a headless 80×25 display, for tests that feed it real
/// Turbo Vision events. <see cref="Dispatch"/> queues the events and runs them the way
/// the program's event loop does: <see cref="TProgram.GetEvent"/> then
/// <see cref="TProgram.HandleEvent"/> on the application, so positional routing,
/// window activation (<c>ofFirstClick</c>) and any tracking loop a view starts all see
/// the same events a user's mouse and keyboard produce.
/// </summary>
public abstract class DesignerAppFixture : IDisposable
{
    private protected readonly DriverScope _driver;
    private protected readonly DialogDesignerApp _app;
    private protected readonly List<string> _messages = new();

    private protected DesignerAppFixture(string path = null, int width = 80, int height = 25)
    {
        _driver = new DriverScope((ushort)width, (ushort)height);
        _app = new DialogDesignerApp(path);
        DesignerUiTests.DrainEvents();
        _app.MessageBoxHandler = (text, _) =>
        {
            _messages.Add(text);
            return Views.cmYes;
        };
    }

    public virtual void Dispose()
    {
        DesignerUiTests.DrainEvents();
        TEventQueue.ClearPosted();
        _app.ShutDown();
        _driver.Dispose();
    }

    private protected DesignSurfaceController Surface => _app.Controller;
    private protected DesignDialogData Dialog => _app.Editor.Dialog(Surface.DialogId);
    private protected ToolPaletteWindow Palette => _app.PaletteController.Palette;

    private protected static TEvent Key(ushort keyCode, uint shift = 0)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = keyCode;
        ev.keyDown.controlKeyState = shift;
        return ev;
    }

    private protected static TEvent Mouse(ushort what, TPoint global, byte buttons = (byte)Events.mbLeftButton)
    {
        var ev = new TEvent { What = what };
        ev.mouse.where = global;
        ev.mouse.buttons = what == Events.evMouseUp ? (byte)0 : buttons;
        return ev;
    }

    /// <summary>A key press of a plain character (menu letters).</summary>
    private protected static TEvent Char(char c)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = c;
        ev.keyDown.charScan.charCode = (byte)c;
        return ev;
    }

    private protected static TEvent Down(TPoint p) => Mouse(Events.evMouseDown, p);
    private protected static TEvent Move(TPoint p) => Mouse(Events.evMouseMove, p);
    private protected static TEvent Up(TPoint p) => Mouse(Events.evMouseUp, p);
    /// <summary>A mouse move with no button held.</summary>
    private protected static TEvent Hover(TPoint p) => Mouse(Events.evMouseMove, p, 0);
    private protected static TEvent RightDown(TPoint p) => Mouse(Events.evMouseDown, p, (byte)Events.mbRightButton);

    private protected static TEvent Command(ushort command)
    {
        var ev = new TEvent { What = Events.evCommand };
        ev.message.command = command;
        return ev;
    }

    /// <summary>Queues the events and runs the application's event loop until they are all handled.</summary>
    private protected void Dispatch(params TEvent[] events)
    {
        foreach (var e in events) TEventQueue.Enqueue(e);
        for (int guard = 0; guard < 10_000; guard++)
        {
            TEvent e = default;
            _app.GetEvent(ref e);
            if (e.What == Events.evNothing)
            {
                if (TEventQueue.PostedCount == 0) return;
                continue;
            }
            _app.HandleEvent(ref e);
        }
        throw new InvalidOperationException("The event loop did not drain.");
    }

    /// <summary>Global position of a dialog (design window) position.</summary>
    private protected TPoint InDialog(int x, int y) => Surface.Surface.MakeGlobal(new TPoint(x, y));

    /// <summary>Global position inside a toolbox cell (offset from the cell's top-left).</summary>
    private protected TPoint InCell(DesignControlType type, int dx = 0, int dy = 0, DesignScrollBarOrientation? orientation = null)
    {
        var cell = ToolboxLayout.Cells.Single(c => c.Tool.ControlType == type
                                                 && (orientation == null || c.Tool.Orientation == orientation));
        return Palette.MakeGlobal(new TPoint(cell.Bounds.a.x + dx, cell.Bounds.a.y + dy));
    }

    private protected static TScreenChar Cell(int x, int y)
    {
        var buffer = TScreen.ScreenBuffer;
        return buffer.Data[(int)(y * buffer.Width + x)];
    }

    /// <summary>A global point on the bare desktop (no window there), searched row by row from the top right.</summary>
    private protected TPoint FreeDesktopSpot()
    {
        var size = _app.DeskTop.size;
        for (int y = 1; y < size.y; y++)
            for (int x = size.x - 1; x >= 0; x--)
            {
                var p = _app.DeskTop.MakeGlobal(new TPoint(x, y));
                if (ToolDragTracker.TopWindowAt(_app.DeskTop, p, null) is not TWindow) return p;
            }
        throw new InvalidOperationException("No free desktop cell.");
    }

    private protected static void AssertNoOverlap(TRect a, TRect b)
        => Assert.True(a.b.x <= b.a.x || b.b.x <= a.a.x || a.b.y <= b.a.y || b.b.y <= a.a.y,
                       $"({a.a.x},{a.a.y},{a.b.x},{a.b.y}) overlaps ({b.a.x},{b.a.y},{b.b.x},{b.b.y})");

    /// <summary>The characters of a screen row from x (inclusive) to x + width.</summary>
    private protected static string Row(int x, int y, int width)
    {
        var chars = new char[width];
        for (int i = 0; i < width; i++) chars[i] = Cell(x + i, y).Character;
        return new string(chars);
    }

    /// <summary>The toolbox as it is on the screen: one string per row of the window.</summary>
    private protected string[] ToolboxRows()
    {
        _app.Redraw();
        var o = Palette.MakeGlobal(new TPoint(0, 0));
        return Enumerable.Range(0, Palette.size.y).Select(y => Row(o.x, o.y + y, Palette.size.x)).ToArray();
    }

    /// <summary>The toolbox's screen cells (characters and colors).</summary>
    private protected TScreenChar[] ToolboxCells()
    {
        _app.Redraw();
        var o = Palette.MakeGlobal(new TPoint(0, 0));
        var cells = new List<TScreenChar>();
        for (int y = 0; y < Palette.size.y; y++)
            for (int x = 0; x < Palette.size.x; x++)
                cells.Add(Cell(o.x + x, o.y + y));
        return cells.ToArray();
    }

    /// <summary>
    /// Keeps the startup arrangement (toolbox left, design window in the middle, explorer at
    /// the bottom) and makes the explorer the active window, so the toolbox and the design
    /// window are both inactive. The new document's 60×18 dialog is taller than the space
    /// above the explorer at 80×25, so the explorer, now on top, covers the dialog's lower
    /// rows; the tests place controls in its upper rows.
    /// </summary>
    private protected void ArrangeInactiveWindows()
    {
        AssertNoOverlap(Palette.GetBounds(), Surface.Surface.GetBounds());
        AssertNoOverlap(Palette.GetBounds(), _app.Explorer.GetBounds());
        _app.Explorer.Select();
        Assert.False(Palette.GetState(Views.sfSelected));
        Assert.False(Surface.Surface.GetState(Views.sfSelected));
        Assert.Same(Surface.Surface, ToolDragTracker.TopWindowAt(_app.DeskTop, InDialog(3, 2), null));
    }
}
