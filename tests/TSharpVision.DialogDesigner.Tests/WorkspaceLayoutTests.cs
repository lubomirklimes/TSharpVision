using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Designer;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Workspace;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// The startup workspace (RD15-05): toolbox on the left, design window in the middle,
/// resource explorer across the bottom with a column header, the list, one empty row and one
/// row of buttons whose shadows end directly above the bottom frame (RD15-08, RD15-08.1).
/// The tests start the real designer on a headless screen and check view bounds, the
/// rendered screen cells and real key and mouse events.
/// </summary>
public abstract class WorkspaceFixture : DesignerAppFixture
{
    // A 46×14 dialog fits the space above the explorer at 80×25.
    internal const string Script = """
        resource dialog "dialog.main" {
          bounds (0, 0, 46, 14);
          title "Main";
          button "O~K~" bounds=(30, 10, 42, 12) command=cmOK default;
        }

        resource menu "menu.main" {
          submenu "~F~ile" {
            item "E~x~it" command=cmQuit key="Alt+X";
          }
        }

        resource statusbar "status.main" {
          range 0 999 {
            item "~Alt+X~ Exit" command=cmQuit key="Alt+X";
          }
        }
        """;

    private static TempDir _pending;
    private readonly TempDir _dir;
    private readonly int _doubleDelay = TEventQueue.DoubleDelay;

    private protected WorkspaceFixture(string script, int width, int height)
        : base(script == null ? null : WriteScript(script), width, height)
    {
        _dir = _pending;
        _pending = null;
        TEventQueue.DoubleDelay = -1;   // test clicks come microseconds apart
    }

    private static string WriteScript(string script)
    {
        _pending = new TempDir();
        return _pending.Write("layout.trc", script);
    }

    public override void Dispose()
    {
        TEventQueue.DoubleDelay = _doubleDelay;
        base.Dispose();
        _dir?.Dispose();
    }

    private protected ResourceExplorerWindow Explorer => _app.Explorer;
    private protected TRect DeskExtent => _app.DeskTop.GetExtent();

    private protected TView ActiveWindow => _app.DeskTop.current;

    /// <summary>The window drawn at a desktop-local point (null on the bare desktop).</summary>
    private protected TWindow WindowAt(int x, int y)
        => ToolDragTracker.TopWindowAt(_app.DeskTop, _app.DeskTop.MakeGlobal(new TPoint(x, y)), null) as TWindow;

    private protected static IEnumerable<TView> Children(TGroup g)
    {
        var first = g.First();
        if (first == null) yield break;
        var v = first;
        do
        {
            yield return v;
            v = v.Next;
        } while (v != null && v != first);
    }

    private protected static void AssertDialogBounds(DesignRect r, int left, int top, int right, int bottom)
        => Assert.Equal((left, top, right, bottom), (r.Left, r.Top, r.Right, r.Bottom));

    private protected List<TButton> ExplorerButtons() => Children(Explorer).OfType<TButton>().ToList();

    private protected TScrollBar ExplorerScrollBar() => Children(Explorer).OfType<TScrollBar>().Single();

    /// <summary>A row of the explorer window, as drawn on the screen (window-local columns 0..width).</summary>
    private protected string ExplorerRow(int localY)
    {
        _app.Redraw();
        var o = Explorer.MakeGlobal(new TPoint(0, localY));
        return Row(o.x, o.y, Explorer.size.x);
    }

    /// <summary>Every window fully on the desktop, and the three startup windows present.</summary>
    private protected void AssertAllWindowsOnTheDesktop()
    {
        var desk = DeskExtent;
        foreach (var r in new[] { Palette.GetBounds(), Surface.Surface.GetBounds(), Explorer.GetBounds() })
        {
            Assert.True(r.a.x >= desk.a.x && r.a.y >= desk.a.y && r.b.x <= desk.b.x && r.b.y <= desk.b.y,
                        $"({r.a.x},{r.a.y},{r.b.x},{r.b.y}) is not inside the desktop ({desk.b.x}×{desk.b.y})");
            Assert.True(r.b.x > r.a.x && r.b.y > r.a.y);
        }
    }

    /// <summary>Button titles in the required order, without shortcut marks.</summary>
    private protected static readonly string[] ButtonOrder = { "New...", "Open", "Rename...", "Duplicate", "Delete..." };

    /// <summary>
    /// The explorer's inner layout for its current size, from the view bounds:
    /// header row 1, list rows 2..h-5, empty row h-4, button faces h-3, shadows h-2, frame h-1.
    /// </summary>
    private protected void AssertExplorerInnerLayout()
    {
        var size = Explorer.size;
        var buttons = ExplorerButtons().OrderBy(b => b.origin.x).ToList();
        Assert.Equal(ButtonOrder, buttons.Select(b => b.Title.Replace("~", string.Empty)));
        int x = ResourceExplorerWindow.ButtonsLeft;
        foreach (var b in buttons)
        {
            Assert.Equal(size.y - 3, b.origin.y);    // one row, anchored to the bottom
            Assert.Equal(2, b.size.y);               // face and shadow
            Assert.Equal(x, b.origin.x);             // left to right, no overlap
            x += b.size.x + ResourceExplorerWindow.ButtonGap;
        }
        Assert.True(x - ResourceExplorerWindow.ButtonGap <= size.x - 1, "the buttons do not fit inside the frame");
        // The shadows (row h-2) end directly above the frame (h-1): no empty row below them.
        Assert.True(buttons.All(b => b.origin.y + b.size.y == size.y - 1));

        // The header on row 1 over the list's columns; the list from row 2 to one empty row
        // (h-4) above the button faces; the scroll bar is the list's right neighbour with the
        // list's rows only (not the header's).
        Assert.Equal(new TRect(1, 1, size.x - 2, 2), Explorer.Header.GetBounds());
        Assert.Equal(new TRect(1, 2, size.x - 2, size.y - 4), Explorer.List.GetBounds());
        Assert.Equal(new TRect(size.x - 2, 2, size.x - 1, size.y - 4), ExplorerScrollBar().GetBounds());
        Assert.Equal(size.y - 6, Explorer.List.size.y);
        Assert.True(Explorer.List.size.y >= 1);
        Assert.Same(ExplorerScrollBar(), Explorer.List.vScrollBar);
    }

    /// <summary>The same layout on the rendered screen: the rows between the list and the frame.</summary>
    private protected void AssertExplorerRenderedRows()
    {
        int h = Explorer.size.y;
        string blank = new(' ', Explorer.size.x - 2);
        // The header row, where no other window covers it (a taller explorer can be behind the design window).
        var headerStart = Explorer.MakeGlobal(new TPoint(0, ResourceExplorerWindow.HeaderRow));
        if (Enumerable.Range(0, Explorer.size.x).All(dx => ReferenceEquals(WindowAt(headerStart.x + dx - _app.DeskTop.origin.x, headerStart.y - _app.DeskTop.origin.y), Explorer)))
            Assert.StartsWith(Explorer.HeaderText.TrimEnd(), ExplorerRow(ResourceExplorerWindow.HeaderRow)[2..]);
        Assert.Equal(blank, ExplorerRow(h - 4)[1..^1]);          // empty row above the buttons
        string faces = ExplorerRow(h - 3);
        int last = -1;
        foreach (var title in ButtonOrder)
        {
            int at = faces.IndexOf(title, StringComparison.Ordinal);
            Assert.True(at > last, $"'{title}' is not right of the previous button in '{faces}'");
            last = at;
        }
        string shadows = ExplorerRow(h - 2)[1..^1];
        Assert.Contains('▀', shadows);
        Assert.True(shadows.All(c => c is ' ' or '▀'), $"the shadow row holds more than shadows: '{shadows}'");
        string frame = ExplorerRow(h - 1);
        Assert.Contains(frame[0], "└╚");   // single (inactive) or double (active) frame
        Assert.True(frame[1..^1].All(c => c is '─' or '═'),$"something overlaps the bottom frame: '{frame}'");
    }
}

/// <summary>The startup workspace at 80×25 with a dialog that fits above the explorer.</summary>
[Collection("NonParallel")]
public sealed class WorkspaceLayout80x25Tests : WorkspaceFixture
{
    public WorkspaceLayout80x25Tests() : base(Script, 80, 25) { }

    [Fact]
    public void Startup_ToolboxLeft_DesignCenter_ExplorerFullWidthAtTheBottom()
    {
        // Desktop: 80×23 (row 0 is the menu bar, row 24 the status line).
        Assert.Equal(new TRect(0, 0, 80, 23), DeskExtent);
        Assert.Equal(new TRect(0, 14, 80, 23), Explorer.GetBounds());
        Assert.Equal(new TRect(1, 1, 16, 14), Palette.GetBounds());
        Assert.Equal(new TRect(25, 0, 71, 14), Surface.Surface.GetBounds());
        AssertNoOverlap(Palette.GetBounds(), Surface.Surface.GetBounds());
        AssertNoOverlap(Palette.GetBounds(), Explorer.GetBounds());
        AssertNoOverlap(Surface.Surface.GetBounds(), Explorer.GetBounds());
        AssertAllWindowsOnTheDesktop();

        // On the screen: the menu bar on row 0, the status line on row 24, the explorer
        // frame from row 15 to row 23, the toolbox title on row 2, the dialog title on row 1.
        _app.Redraw();
        Assert.Contains("File", Row(0, 0, 80));
        Assert.Contains("Resources", Row(0, 15, 80));
        Assert.Equal('└', Cell(0, 23).Character);
        Assert.Equal('┘', Cell(79, 23).Character);
        Assert.Contains("Tools", Row(1, 2, 15));
        Assert.Contains("Main", Row(25, 1, 46));
    }

    [Fact]
    public void Startup_DesignWindowIsActive_AndNoWindowIsCovered()
    {
        Assert.Same(Surface.Surface, ActiveWindow);
        Assert.True(Surface.Surface.GetState(Views.sfSelected));
        Assert.False(Palette.GetState(Views.sfSelected));
        Assert.False(Explorer.GetState(Views.sfSelected));
        // Every cell of every window is that window's: nothing covers anything.
        foreach (var w in new TWindow[] { Palette, Surface.Surface, Explorer })
        {
            var r = w.GetBounds();
            for (int y = r.a.y; y < r.b.y; y++)
                for (int x = r.a.x; x < r.b.x; x++)
                    Assert.Same(w, WindowAt(x, y));
        }
    }

    [Fact]
    public void Startup_DoesNotChangeTheDialog()
    {
        var dialog = Dialog;
        AssertDialogBounds(dialog.Bounds, 0, 0, 46, 14);
        Assert.Equal(46, Surface.Surface.size.x);
        Assert.Equal(14, Surface.Surface.size.y);
        Assert.False(_app.IsModified);
        Assert.Equal(0, _app.Session.UndoCount);
        // The control is at its compiled position: dialog (30, 10) is window-local (30, 10).
        Assert.Contains("OK", Row(Surface.Surface.MakeGlobal(new TPoint(30, 10)).x, Surface.Surface.MakeGlobal(new TPoint(30, 10)).y, 12));
    }

    [Fact]
    public void Explorer_ListOnTop_ThenOneEmptyRow_ButtonsInOneRow_ThenOneEmptyRow()
    {
        // 80×25: the explorer is 9 rows high: frame, header 1, list rows 2-4, empty row 5,
        // button faces 6, shadows 7, frame 8.
        Assert.Equal(9, Explorer.size.y);
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();
        Assert.Equal(3, Explorer.List.size.y);
        Assert.StartsWith("dialog.main", ExplorerRow(ResourceExplorerWindow.ListTop)[1..].TrimStart());
        Assert.Contains("New...", ExplorerRow(6));
        Assert.True(ExplorerRow(6).IndexOf("New...", StringComparison.Ordinal) < ExplorerRow(6).IndexOf("Open", StringComparison.Ordinal));
    }

    [Fact]
    public void Explorer_RowsAreShownWhole()
    {
        var rows = Explorer.RowTexts;
        Assert.Equal(3, rows.Count);
        for (int i = 0; i < rows.Count; i++)
            Assert.Contains(rows[i].TrimEnd(), ExplorerRow(ResourceExplorerWindow.ListTop + i));
        Assert.Contains("Status line", ExplorerRow(ResourceExplorerWindow.ListTop + 2));
    }

    [Fact]
    public void Explorer_Resized_ListAndScrollBarFollow_ButtonsStayAtTheBottom()
    {
        Explorer.Locate(new TRect(0, 8, 80, 23));
        Assert.Equal(15, Explorer.size.y);
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();
        Assert.Equal(9, Explorer.List.size.y);

        Explorer.Locate(new TRect(5, 14, 75, 23));
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();

        // Not smaller than the buttons, their margins and one list row.
        Explorer.Locate(new TRect(0, 16, 30, 23));
        Assert.Equal(ResourceExplorerWindow.MinWidth, Explorer.size.x);
        Assert.Equal(7, ResourceExplorerWindow.MinHeight);
        Assert.Equal(ResourceExplorerWindow.MinHeight, Explorer.size.y);
        Assert.Equal(WorkspaceLayout.MinExplorerHeight, Explorer.size.y);
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();
        Assert.Equal(1, Explorer.List.size.y);
        Assert.StartsWith("dialog.main", ExplorerRow(ResourceExplorerWindow.ListTop)[1..].TrimStart());
    }

    [Fact]
    public void ScreenResize_AcrossSupportedSizes_ExplorerKeepsItsInnerLayout()
    {
        Dispatch(Key(Keys.kbAlt0));
        foreach (var (w, h) in new[] { (90, 28), (100, 30), (120, 36), (132, 43), (160, 50), (100, 26), (80, 25) })
        {
            _driver.Driver.SimulateResize((ushort)w, (ushort)h);
            Dispatch();
            Assert.Equal(new TRect(0, 0, w, h - 2), DeskExtent);
            Assert.Equal(0, Explorer.origin.x);
            Assert.Equal(w, Explorer.size.x);                   // full width
            Assert.Equal(h - 2, Explorer.origin.y + Explorer.size.y);   // on the bottom edge
            AssertExplorerInnerLayout();
            AssertExplorerRenderedRows();
            Assert.StartsWith("dialog.main", ExplorerRow(ResourceExplorerWindow.ListTop)[1..].TrimStart());
        }
        Assert.Equal(new TRect(0, 14, 80, 23), Explorer.GetBounds());
    }

    [Fact]
    public void Explorer_Resized_SelectedResourceStaysVisible()
    {
        // The explorer in front, with eleven resources: more than the list shows at the sizes below.
        Dispatch(Key(Keys.kbAlt0));
        for (int i = 0; i < 8; i++)
        {
            _app.Idle();
            Dispatch(Command(Cmd.DuplicateResource));
        }
        Assert.Equal(11, Explorer.RowTexts.Count);

        var list = Explorer.List;
        string last = _app.CurrentDocument.Resources[^1].Id;
        Explorer.SelectResource(last);
        string lastKey = _app.CurrentDocument.Resources[^1].Key;

        void AssertFocusedVisible()
        {
            Assert.Equal(last, Explorer.SelectedResourceId);
            Assert.InRange(list.focused, list.topItem, list.topItem + list.size.y - 1);
            Assert.Contains(lastKey, ExplorerRow(ResourceExplorerWindow.ListTop + list.focused - list.topItem));
            // No empty rows under the last resource while earlier ones are scrolled away.
            Assert.True(list.topItem == 0 || list.topItem + list.size.y <= list.range);
        }

        AssertFocusedVisible();
        foreach (int top in new[] { 16, 8, 2, 12, 14 })
        {
            Explorer.Locate(new TRect(0, top, 80, 23));
            AssertExplorerInnerLayout();
            AssertExplorerRenderedRows();
            AssertFocusedVisible();
        }

        // The first resource, then a smaller and a larger window.
        Explorer.SelectResource(_app.CurrentDocument.Resources[0].Id);
        Explorer.Locate(new TRect(0, 16, 80, 23));
        Assert.Equal(0, list.topItem);
        Explorer.Locate(new TRect(0, 2, 80, 23));
        Assert.Equal(0, list.topItem);
        Assert.Equal(0, list.focused);
    }

    [Fact]
    public void Explorer_ResizedWithTheMouse_ButtonsFollowTheBottomEdge()
    {
        // Bring the explorer to the front, then drag its grow corner (bottom right) up 3 rows.
        Dispatch(Key(Keys.kbAlt0));
        var corner = Explorer.MakeGlobal(new TPoint(Explorer.size.x - 1, Explorer.size.y - 1));
        var to = new TPoint(corner.x, corner.y - 3);
        Dispatch(Down(corner), Move(new TPoint(corner.x, corner.y - 1)), Move(to), Up(to));
        // 9 - 3 = 6 rows is below the minimum: the window stops at 7.
        Assert.Equal(ResourceExplorerWindow.MinHeight, Explorer.size.y);
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();

        // And back down: the list grows, the buttons move with the bottom edge.
        corner = Explorer.MakeGlobal(new TPoint(Explorer.size.x - 1, Explorer.size.y - 1));
        to = new TPoint(corner.x, corner.y + 2);
        Dispatch(Down(corner), Move(to), Up(to));
        Assert.Equal(9, Explorer.size.y);
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();
    }

    [Fact]
    public void ScreenResize_KeepsTheExplorerAtTheBottom_FullWidth()
    {
        _driver.Driver.SimulateResize(100, 30);
        Dispatch();
        Assert.Equal(new TRect(0, 0, 100, 28), DeskExtent);
        Assert.Equal(new TRect(0, 19, 100, 28), Explorer.GetBounds());
        AssertExplorerInnerLayout();
        AssertAllWindowsOnTheDesktop();
        Assert.Contains("Resources", ExplorerRow(0));

        _driver.Driver.SimulateResize(80, 25);
        Dispatch();
        Assert.Equal(new TRect(0, 14, 80, 23), Explorer.GetBounds());
        Assert.Equal(new TRect(1, 1, 16, 14), Palette.GetBounds());
        Assert.Equal(new TRect(25, 0, 71, 14), Surface.Surface.GetBounds());
        AssertExplorerInnerLayout();
        Assert.StartsWith("dialog.main", ExplorerRow(ResourceExplorerWindow.ListTop)[1..].TrimStart());
        AssertExplorerRenderedRows();
        AssertDialogBounds(Dialog.Bounds, 0, 0, 46, 14);
        Assert.False(_app.IsModified);
    }

    [Fact]
    public void PickAndPlace_WorksRightAfterStartup()
    {
        int undo = _app.Session.UndoCount;
        var cell = InCell(DesignControlType.Button);
        var target = InDialog(5, 3);
        Dispatch(Down(cell), Up(cell), Hover(InDialog(10, 6)), Hover(target), Down(target), Up(target));

        var placed = Assert.Single(Dialog.Controls, c => c.ControlType == DesignControlType.Button && c.Bounds.Left == 5);
        Assert.Equal(3, placed.Bounds.Top);
        Assert.Equal(undo + 1, _app.Session.UndoCount);
        Assert.Same(Surface.Surface, ActiveWindow);
        Assert.Null(_app.DragTracker.Ghost);
        AssertDialogBounds(Dialog.Bounds, 0, 0, 46, 14);

        // The toolbox stays where the workspace put it, with no chosen-tool mark.
        Assert.Equal(new TRect(1, 1, 16, 14), Palette.GetBounds());

        _app.Idle();   // command states (Undo enabled) are updated when the program is idle
        Dispatch(Key(Keys.kbCtrlZ));
        Assert.Single(Dialog.Controls);   // only the dialog's own OK button
        Assert.Equal(undo, _app.Session.UndoCount);
    }

    [Fact]
    public void WindowNavigation_F6_ShiftF6_Alt0_CtrlF6()
    {
        var windows = new HashSet<TView>();
        for (int i = 0; i < 3; i++)
        {
            Dispatch(Key(Keys.kbF6));
            windows.Add(ActiveWindow);
        }
        Assert.Equal(new HashSet<TView> { Palette, Surface.Surface, Explorer }, windows);
        Assert.Same(Surface.Surface, ActiveWindow);   // three steps come back to the start

        Dispatch(Key(Keys.kbShiftF6));
        var previous = ActiveWindow;
        Assert.NotSame(Surface.Surface, previous);
        Dispatch(Key(Keys.kbF6));
        Assert.Same(Surface.Surface, ActiveWindow);

        Dispatch(Key(Keys.kbAlt0));
        Assert.Same(Explorer, ActiveWindow);
        Dispatch(Key(Keys.kbCtrlF6));
        Assert.Same(Palette, ActiveWindow);

        // Moving between windows does not move them.
        Assert.Equal(new TRect(0, 14, 80, 23), Explorer.GetBounds());
        Assert.Equal(new TRect(1, 1, 16, 14), Palette.GetBounds());
        Assert.Equal(new TRect(25, 0, 71, 14), Surface.Surface.GetBounds());
    }

    [Fact]
    public void Explorer_KeyboardSelectionOpening_AndButtons()
    {
        Dispatch(Key(Keys.kbAlt0));
        Assert.Same(Explorer, ActiveWindow);
        Assert.True(Explorer.List.GetState(Views.sfFocused));

        // Down to the menu bar resource and Enter: its entry editor opens.
        Dispatch(Key(Keys.kbDown));
        string menuId = _app.CurrentDocument.Resources.Single(r => r.Key == "menu.main").Id;
        Assert.Equal(menuId, Explorer.SelectedResourceId);
        Dispatch(Key(Keys.kbEnter));
        Assert.True(_app.ListWindows.ContainsKey(menuId));

        // Tab reaches every button and comes back to the list.
        Dispatch(Key(Keys.kbAlt0));
        var focused = new HashSet<TView>();
        for (int i = 0; i < 6; i++)
        {
            Dispatch(Key(Keys.kbTab));
            focused.Add(Explorer.current);
        }
        Assert.Superset(ExplorerButtons().Cast<TView>().ToHashSet(), focused);
        Assert.Contains(Explorer.List, focused);

        // Alt+U (D~u~plicate) on the selected resource: one new resource, one undo step.
        int count = _app.CurrentDocument.Resources.Count;
        int undo = _app.Session.UndoCount;
        _app.Idle();
        Dispatch(Key(Keys.kbAltU));
        Assert.Equal(count + 1, _app.CurrentDocument.Resources.Count);
        Assert.Equal(undo + 1, _app.Session.UndoCount);
        Assert.Equal(count + 1, Explorer.RowTexts.Count);

        // Space on the focused Open button opens the resource under the list cursor.
        Explorer.List.FocusItem(2);   // status.main
        string statusId = Explorer.SelectedResourceId;
        var open = ExplorerButtons().Single(b => b.Title == "~O~pen");
        open.Select();
        Dispatch(Char(' '));
        Assert.True(_app.ListWindows.ContainsKey(statusId));

        // The plain shortcut letter presses the button while the list has the focus.
        Dispatch(Key(Keys.kbAlt0));
        var copy = _app.CurrentDocument.Resources.First(r => r.Kind != DesignResourceKind.Dialog
                                                             && !_app.ListWindows.ContainsKey(r.Id));
        Explorer.SelectResource(copy.Id);
        Explorer.List.Select();
        Dispatch(Char('o'));
        Assert.True(_app.ListWindows.ContainsKey(copy.Id));
    }
}

/// <summary>The startup workspace on a larger screen.</summary>
[Collection("NonParallel")]
public sealed class WorkspaceLayout132x43Tests : WorkspaceFixture
{
    public WorkspaceLayout132x43Tests() : base(Script, 132, 43) { }

    [Fact]
    public void Startup_ToolboxLeft_DesignCenter_ExplorerFullWidthAtTheBottom()
    {
        Assert.Equal(new TRect(0, 0, 132, 41), DeskExtent);
        Assert.Equal(new TRect(0, 25, 132, 41), Explorer.GetBounds());
        Assert.Equal(new TRect(1, 1, 16, 14), Palette.GetBounds());
        Assert.Equal(new TRect(51, 5, 97, 19), Surface.Surface.GetBounds());
        AssertNoOverlap(Palette.GetBounds(), Surface.Surface.GetBounds());
        AssertNoOverlap(Palette.GetBounds(), Explorer.GetBounds());
        AssertNoOverlap(Surface.Surface.GetBounds(), Explorer.GetBounds());
        AssertAllWindowsOnTheDesktop();
        AssertExplorerInnerLayout();
        Assert.Equal(10, Explorer.List.size.y);
        Assert.Same(Surface.Surface, ActiveWindow);
        AssertDialogBounds(Dialog.Bounds, 0, 0, 46, 14);

        AssertExplorerRenderedRows();
        Assert.Contains("Duplicate", ExplorerRow(Explorer.size.y - 3));
        Assert.Equal('└', Cell(0, 41).Character);
        Assert.Equal('┘', Cell(131, 41).Character);
    }

    [Fact]
    public void PickAndPlace_WorksRightAfterStartup()
    {
        var cell = InCell(DesignControlType.InputLine);
        var target = InDialog(3, 2);
        Dispatch(Down(cell), Up(cell), Hover(target), Down(target), Up(target));
        Assert.Single(Dialog.Controls, c => c.ControlType == DesignControlType.InputLine && c.Bounds.Left == 3 && c.Bounds.Top == 2);
        Assert.Equal(1, _app.Session.UndoCount);
    }
}

/// <summary>When the windows cannot all fit: the deterministic fallback.</summary>
[Collection("NonParallel")]
public sealed class WorkspaceLayoutFallbackTests : WorkspaceFixture
{
    // A new script: its dialog is 60×18, taller than the 14 rows above the explorer at 80×25.
    public WorkspaceLayoutFallbackTests() : base(null, 80, 25) { }

    [Fact]
    public void TallDialog_StartsAtTheTop_OnTopOfTheExplorer_AndKeepsItsSize()
    {
        var b0 = Dialog.Bounds;
        var dialogBounds = (b0.Left, b0.Top, b0.Right, b0.Bottom);
        Assert.Equal(18, b0.Height);
        Assert.Equal(new TRect(0, 14, 80, 23), Explorer.GetBounds());
        Assert.Equal(new TRect(1, 1, 16, 14), Palette.GetBounds());
        Assert.Equal(new TRect(18, 0, 78, 18), Surface.Surface.GetBounds());
        AssertAllWindowsOnTheDesktop();
        Assert.Equal(dialogBounds, (Dialog.Bounds.Left, Dialog.Bounds.Top, Dialog.Bounds.Right, Dialog.Bounds.Bottom));
        Assert.False(_app.IsModified);

        // The design window is active and on top; the toolbox is not covered at all; the
        // explorer is covered only where the dialog reaches into it.
        Assert.Same(Surface.Surface, ActiveWindow);
        var palette = Palette.GetBounds();
        for (int y = palette.a.y; y < palette.b.y; y++)
            for (int x = palette.a.x; x < palette.b.x; x++)
                Assert.Same(Palette, WindowAt(x, y));
        Assert.Same(Explorer, WindowAt(5, 16));    // list rows, left of the dialog
        Assert.Same(Explorer, WindowAt(40, 19));   // button row below the dialog
        Assert.Same(Explorer, WindowAt(40, 21));   // empty row below the buttons

        // Alt+0 brings the whole explorer to the front: title, buttons, list.
        Dispatch(Key(Keys.kbAlt0));
        Assert.Same(Explorer, ActiveWindow);
        var r = Explorer.GetBounds();
        for (int y = r.a.y; y < r.b.y; y++)
            for (int x = r.a.x; x < r.b.x; x++)
                Assert.Same(Explorer, WindowAt(x, y));
        Assert.Contains("Resources", ExplorerRow(0));
        AssertExplorerInnerLayout();

        // F6 goes back to the dialog, still the same size and place.
        Dispatch(Key(Keys.kbF6));
        while (ActiveWindow != Surface.Surface) Dispatch(Key(Keys.kbF6));
        Assert.Equal(new TRect(18, 0, 78, 18), Surface.Surface.GetBounds());
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(132, 43)]
    [InlineData(100, 30)]
    [InlineData(80, 20)]
    [InlineData(80, 14)]
    [InlineData(40, 12)]
    [InlineData(200, 60)]
    public void Layout_KeepsEveryWindowOnTheDesktop(int screenW, int screenH)
    {
        var desk = new TRect(0, 0, screenW, screenH - 2);   // minus menu bar and status line
        var layout = WorkspaceLayout.For(desk);

        Assert.Equal(desk.a.x, layout.Explorer.a.x);
        Assert.Equal(desk.b.x, layout.Explorer.b.x);   // full width
        Assert.Equal(desk.b.y, layout.Explorer.b.y);   // on the bottom edge
        int explorerH = layout.Explorer.b.y - layout.Explorer.a.y;
        Assert.Equal(Math.Min(desk.b.y, Math.Max(WorkspaceLayout.MinExplorerHeight, Math.Min(desk.b.y * 2 / 5, desk.b.y - 13))), explorerH);
        Assert.True(layout.Explorer.a.y >= 0);

        Assert.InRange(layout.ToolboxOrigin.x, 0, 1);
        Assert.InRange(layout.ToolboxOrigin.y, 0, 1);
        Assert.True(layout.DesignArea.a.x <= layout.DesignArea.b.x && layout.DesignArea.b.y == layout.Explorer.a.y);

        foreach (var (w, h) in new[] { (46, 14), (60, 18), (16, 6), (screenW, screenH - 2) })
        {
            int ww = Math.Min(w, desk.b.x), hh = Math.Min(h, desk.b.y);
            var o = layout.DesignOrigin(ww, hh);
            Assert.True(o.x >= 0 && o.y >= 0 && o.x + ww <= desk.b.x && o.y + hh <= desk.b.y,
                        $"{ww}×{hh} at ({o.x},{o.y}) leaves the {desk.b.x}×{desk.b.y} desktop");
        }
    }

    [Fact]
    public void Layout_PrefersTheAreaRightOfTheToolboxAndAboveTheExplorer()
    {
        var layout = WorkspaceLayout.For(new TRect(0, 0, 132, 41));
        Assert.Equal(new TRect(17, 0, 132, 25), layout.DesignArea);
        Assert.Equal(new TPoint(51, 5), layout.DesignOrigin(46, 14));
        // Wider than the area: as far right as it fits, so the toolbox is covered least.
        Assert.Equal(new TPoint(2, 0), layout.DesignOrigin(130, 30));
    }
}

/// <summary>
/// The explorer's column header (RD15-08.1): Name, Type and Details over the list, at the
/// columns the rows use, fixed while the list scrolls, with every resource kind.
/// </summary>
[Collection("NonParallel")]
public sealed class ExplorerHeaderTests : WorkspaceFixture
{
    private const string LongName = "dialog.a-very-long-resource-name-for-the-explorer";

    // Every resource kind, a long name and enough rows to scroll at 80×25 (list of 3 rows).
    private const string KindsScript = """
        resource dialog "dialog.main" {
          bounds (0, 0, 46, 14);
          title "Main";
          button "O~K~" bounds=(30, 10, 42, 12) command=cmOK default;
          button "Cancel" bounds=(16, 10, 28, 12) command=cmCancel;
        }

        resource dialog "dialog.a-very-long-resource-name-for-the-explorer" {
          bounds (0, 0, 30, 8);
          title "Long";
        }

        resource menu "menu.main" {
          submenu "~F~ile" {
            item "E~x~it" command=cmQuit key="Alt+X";
          }
        }

        resource statusbar "status.main" {
          range 0 999 {
            item "~Alt+X~ Exit" command=cmQuit key="Alt+X";
          }
        }

        resource strings "strings.main" {
          Hello = "Hello";
          Bye = "Bye";
          Thanks = "Thanks";
        }
        """;

    public ExplorerHeaderTests() : base(KindsScript, 80, 25) { }

    /// <summary>Screen column (window-local) where a list row's text starts.</summary>
    private int TextStart => Explorer.List.origin.x + ExplorerColumns.TextLeft;

    private string HeaderRow() => ExplorerRow(ResourceExplorerWindow.HeaderRow);

    [Fact]
    public void Header_ShowsNameTypeDetails_AtTheColumnsOfTheRows()
    {
        var columns = Explorer.Columns;
        string header = HeaderRow();
        Assert.Equal(TextStart, header.IndexOf("Name", StringComparison.Ordinal));
        Assert.Equal(TextStart + columns.TypeColumn, header.IndexOf("Type", StringComparison.Ordinal));
        Assert.Equal(TextStart + columns.DetailsColumn, header.IndexOf("Details", StringComparison.Ordinal));

        // Every visible row: name at the Name column, kind at the Type column, summary at Details.
        var list = Explorer.List;
        var resources = _app.CurrentDocument.Resources;
        for (int i = 0; i < list.size.y && list.topItem + i < resources.Count; i++)
        {
            var cells = ResourceExplorerWindow.CellsOf(resources[list.topItem + i]);
            string row = ExplorerRow(ResourceExplorerWindow.ListTop + i);
            Assert.Equal(TextStart, row.IndexOf(cells.Name[..4], StringComparison.Ordinal));
            Assert.Equal(cells.Type, row.Substring(TextStart + columns.TypeColumn, cells.Type.Length));
            Assert.Equal(cells.Details, row.Substring(TextStart + columns.DetailsColumn, cells.Details.Length));
        }
    }

    [Fact]
    public void Rows_ShowEveryKindWithItsSummary()
    {
        var rows = Explorer.RowTexts;
        Assert.Equal(5, rows.Count);
        var columns = Explorer.Columns;
        string Type(string row) => row.Substring(columns.TypeColumn, columns.TypeWidth).TrimEnd();
        string Details(string row) => row[columns.DetailsColumn..].TrimEnd();
        Assert.Equal(("Dialog", "2 controls"), (Type(rows[0]), Details(rows[0])));
        Assert.Equal(("Dialog", "0 controls"), (Type(rows[1]), Details(rows[1])));
        Assert.Equal(("Menu", "1 menu"), (Type(rows[2]), Details(rows[2])));
        Assert.Equal(("Status line", "1 range"), (Type(rows[3]), Details(rows[3])));
        Assert.Equal(("Strings", "3 strings"), (Type(rows[4]), Details(rows[4])));
        // The header uses the same layout as the rows.
        Assert.Equal(columns.Format(ExplorerColumns.Headings), Explorer.HeaderText);
    }

    [Fact]
    public void LongName_IsShownWhole_WhenTheListHasRoom()
    {
        var columns = Explorer.Columns;
        Assert.Equal(LongName.Length, columns.NameWidth);
        Assert.StartsWith(LongName + new string(' ', columns.Gap) + "Dialog", Explorer.RowTexts[1]);
        Assert.Contains(LongName, ExplorerRow(ResourceExplorerWindow.ListTop + 1));
        Assert.Equal(TextStart + LongName.Length + columns.Gap, HeaderRow().IndexOf("Type", StringComparison.Ordinal));
    }

    [Fact]
    public void Header_StaysFixed_WhileTheListScrolls_AndTheSelectionNeverCoversIt()
    {
        Dispatch(Key(Keys.kbAlt0));                 // the explorer in front, its list focused
        Assert.Equal(3, Explorer.List.size.y);
        string header = HeaderRow();
        var h0 = Explorer.MakeGlobal(new TPoint(TextStart, ResourceExplorerWindow.HeaderRow));
        var headerColor = Cell(h0.x, h0.y).Attr;
        for (int i = 0; i < 4; i++)
        {
            Dispatch(Key(Keys.kbDown));
            Assert.Equal(header, HeaderRow());
        }
        // The last resource is focused and the list scrolled: the header is unchanged and
        // the focused row is drawn in the list, below the header.
        var list = Explorer.List;
        Assert.Equal(4, list.focused);
        Assert.True(list.topItem > 0);
        Assert.Contains("strings.main", ExplorerRow(ResourceExplorerWindow.ListTop + list.focused - list.topItem));
        var at = Explorer.MakeGlobal(new TPoint(TextStart, 1));
        Assert.Equal(headerColor, Cell(at.x, at.y).Attr);
        var focusedAt = Explorer.MakeGlobal(new TPoint(TextStart, ResourceExplorerWindow.ListTop + list.focused - list.topItem));
        Assert.NotEqual(headerColor, Cell(focusedAt.x, focusedAt.y).Attr);

        // Back to the top: the header still the same.
        Dispatch(Key(Keys.kbCtrlPgUp));
        Assert.Equal(0, list.topItem);
        Assert.Equal(header, HeaderRow());
        Assert.Contains("dialog.main", ExplorerRow(ResourceExplorerWindow.ListTop));
    }

    [Fact]
    public void Header_HasItsOwnColor_DistinctFromTheListAndTheWindowBackground()
    {
        _app.Redraw();
        var hdr = Explorer.MakeGlobal(new TPoint(TextStart, ResourceExplorerWindow.HeaderRow));
        var row = Explorer.MakeGlobal(new TPoint(TextStart, ResourceExplorerWindow.ListTop + 1));
        var gap = Explorer.MakeGlobal(new TPoint(TextStart, ResourceExplorerWindow.ButtonRowFor(Explorer.size.y) - 1));
        Assert.NotEqual(Cell(hdr.x, hdr.y).Attr, Cell(row.x, row.y).Attr);
        Assert.NotEqual(Cell(hdr.x, hdr.y).Attr, Cell(gap.x, gap.y).Attr);
    }

    [Fact]
    public void Resized_HeaderAndRowsKeepOneLayout_AndTheInnerRows()
    {
        Dispatch(Key(Keys.kbAlt0));                 // the explorer in front: its rows are not covered
        foreach (var r in new[] { new TRect(0, 8, 80, 23), new TRect(0, 16, 66, 23), new TRect(10, 12, 75, 23), new TRect(0, 14, 80, 23) })
        {
            Explorer.Locate(r);
            AssertExplorerInnerLayout();
            AssertExplorerRenderedRows();
            var columns = Explorer.Columns;
            string header = HeaderRow();
            Assert.Equal(TextStart + columns.TypeColumn, header.IndexOf("Type", StringComparison.Ordinal));
            Assert.Equal(TextStart + columns.DetailsColumn, header.IndexOf("Details", StringComparison.Ordinal));
            string first = ExplorerRow(ResourceExplorerWindow.ListTop);
            Assert.Contains(Explorer.RowTexts[Explorer.List.topItem].TrimEnd(), first);
        }
    }

    [Fact]
    public void Columns_DegradeInANarrowList_WithoutOverlapping()
    {
        var rows = new[]
        {
            new ExplorerColumns.Cells(LongName, "Dialog", "12 controls"),
            new ExplorerColumns.Cells("menu.main", "Menu", "1 menu"),
            new ExplorerColumns.Cells("status.main", "Status line", "3 ranges"),
        };

        // Wide: whole names, two blanks between columns, Name at least the preferred width.
        var wide = ExplorerColumns.For(100, rows);
        Assert.Equal((LongName.Length, "Status line".Length, 2), (wide.NameWidth, wide.TypeWidth, wide.Gap));
        var shortOnly = ExplorerColumns.For(100, rows[1..]);
        Assert.Equal(ExplorerColumns.PreferredNameWidth, shortOnly.NameWidth);

        // Narrower: first the gaps shrink, then the name is shortened with an ellipsis.
        foreach (int width in new[] { 75, 74, 60, 40, 30 })
        {
            var c = ExplorerColumns.For(width, rows);
            Assert.True(c.NameWidth >= "Name".Length);
            Assert.True(c.TypeColumn > c.NameWidth && c.DetailsColumn > c.TypeColumn + c.TypeWidth - 1);
            foreach (var row in rows.Append(ExplorerColumns.Headings))
            {
                string text = c.Format(row);
                Assert.Equal(row.Type, text.Substring(c.TypeColumn, row.Type.Length));
                Assert.Equal(row.Details, text[c.DetailsColumn..]);
                Assert.Equal(' ', text[c.TypeColumn - 1]);           // never touching the name
                string name = text[..c.NameWidth].TrimEnd();
                Assert.True(name == row.Name || (name.EndsWith('…') && row.Name.StartsWith(name[..^1], StringComparison.Ordinal)),
                            $"'{name}' is not '{row.Name}' or its shortened form");
            }
            Assert.True(c.Format(rows[0]).Length <= width, $"row wider than {width}");
            if (width >= 73) Assert.Equal(LongName.Length, c.NameWidth);
        }
        Assert.Equal(1, ExplorerColumns.For(LongName.Length + "Status line".Length + "12 controls".Length + 2, rows).Gap);
    }

    [Fact]
    public void NarrowestExplorer_ShowsTheWholeHeader_AndShortensOnlyTheLongName()
    {
        Explorer.Locate(new TRect(0, 16, 30, 23));                // clamps to the minimum size
        Assert.Equal(ResourceExplorerWindow.MinWidth, Explorer.size.x);
        Assert.Equal(ResourceExplorerWindow.MinHeight, Explorer.size.y);
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();
        string header = HeaderRow();
        foreach (var heading in new[] { "Name", "Type", "Details" })
            Assert.Contains(heading, header);
        var columns = Explorer.Columns;
        int textWidth = ExplorerColumns.TextWidth(Explorer.List.size.x);
        Assert.True(columns.DetailsColumn + "0 controls".Length <= textWidth);
        var rows = Explorer.RowTexts;
        Assert.StartsWith("dialog.main ", rows[0]);
        Assert.EndsWith("…", rows[1][..columns.NameWidth]);
        Assert.All(rows, r => Assert.True(r.TrimEnd().Length <= textWidth, $"'{r}' is wider than the list"));
        Assert.Equal(1, Explorer.List.size.y);
    }
}

/// <summary>The header at 132×43.</summary>
[Collection("NonParallel")]
public sealed class ExplorerHeader132x43Tests : WorkspaceFixture
{
    public ExplorerHeader132x43Tests() : base(Script, 132, 43) { }

    [Fact]
    public void Header_AndRows_AtTheirColumns()
    {
        AssertExplorerInnerLayout();
        AssertExplorerRenderedRows();
        var columns = Explorer.Columns;
        int start = Explorer.List.origin.x + ExplorerColumns.TextLeft;
        string header = ExplorerRow(ResourceExplorerWindow.HeaderRow);
        Assert.Equal(start, header.IndexOf("Name", StringComparison.Ordinal));
        Assert.Equal(start + columns.TypeColumn, header.IndexOf("Type", StringComparison.Ordinal));
        Assert.Equal(start + columns.DetailsColumn, header.IndexOf("Details", StringComparison.Ordinal));
        Assert.Equal(ExplorerColumns.PreferredNameWidth, columns.NameWidth);
        string status = ExplorerRow(ResourceExplorerWindow.ListTop + 2);
        Assert.Equal(start + columns.TypeColumn, status.IndexOf("Status line", StringComparison.Ordinal));
        Assert.Equal(start + columns.DetailsColumn, status.IndexOf("1 range", StringComparison.Ordinal));
    }
}