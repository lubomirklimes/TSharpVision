using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Designer;
using TSharpVision.DialogDesigner.Model;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// The toolbox layout and placing new controls from it into the design window by click
/// to pick, free move, click to place. Every placing test feeds real mouse and key events to the
/// application's event loop (<see cref="DesignerAppFixture.Dispatch"/>); none calls the
/// tracker or the surface controller directly to place a control.
/// </summary>
[Collection("NonParallel")]
public sealed class ToolboxDragTests : DesignerAppFixture
{
    // The event queue marks a second press at the same spot within this time as a double
    // click (which places at a free spot, or edits a control). Test events come within
    // microseconds, so only the double click test asks for one, explicitly.
    private readonly int _doubleDelay = TEventQueue.DoubleDelay;

    public ToolboxDragTests() => TEventQueue.DoubleDelay = -1;

    public override void Dispose()
    {
        TEventQueue.DoubleDelay = _doubleDelay;
        base.Dispose();
    }

    // ── Toolbox layout ────────────────────────────────────────────────────

    [Fact]
    public void Toolbox_IsTheTwoColumnGrid()
    {
        Assert.Equal(new TPoint(15, 13), Palette.size);
        foreach (var cell in ToolboxLayout.Cells)
        {
            var b = cell.Bounds;
            // Inside the frame, with one blank column on either side.
            Assert.True(b.a.x >= 2 && b.b.x <= 13 && b.a.y >= 1 && b.b.y <= 12, $"{cell.Tool.Label} {b.a.x},{b.a.y}-{b.b.x},{b.b.y}");
            bool left = b.a.x == ToolboxLayout.LeftColumn;
            if (left) Assert.Equal(ToolboxLayout.ColumnWidth, b.b.x - b.a.x);
            else Assert.True(b.a.x >= ToolboxLayout.RightColumn && b.b.x <= ToolboxLayout.RightColumn + ToolboxLayout.ColumnWidth);
            // Grid rows: 1, 3, 5, 7, 9; the extra row for label / multi check boxes is 11.
            Assert.Contains(b.a.y, new[] { 1, 3, 5, 7, 9, 11 });
        }
        // No cell overlaps another.
        var cells = ToolboxLayout.Cells;
        for (int i = 0; i < cells.Count; i++)
            for (int j = i + 1; j < cells.Count; j++)
            {
                TRect a = cells[i].Bounds, b = cells[j].Bounds;
                Assert.False(a.a.x < b.b.x && b.a.x < a.b.x && a.a.y < b.b.y && b.a.y < a.b.y,
                             $"{cells[i].Tool.Label} overlaps {cells[j].Tool.Label}");
            }
        // The window's hosts are exactly the layout's cells.
        Assert.Equal(cells.Select(c => c.Bounds), Palette.Hosts.Select(h => h.GetBounds()));
    }

    [Fact]
    public void Toolbox_KeepsItsOrder()
    {
        // Grid order: InputLine, StaticText / InputLong, Button / Checkbox,
        // ListBox / RadioButton, Scrollbar (Vertical) / Memo, Scrollbar (Horizontal); then
        // Label and MultiCheck in the extra row.
        var expected = new[]
        {
            "Input line", "Static text", "Input longint", "Button", "Check boxes", "List box",
            "Radio buttons", "V. Scrollbar", "Memo", "H. Scrollbar", "Label", "Multi-state check boxes",
        };
        Assert.Equal(expected, ToolboxLayout.Cells.Select(c => c.Tool.Label));
        Assert.Equal(expected, DesignerTools.All.Select(t => t.Label));
    }

    [Fact]
    public void Toolbox_ShowsEveryMiniature_InItsCell()
    {
        Palette.Select();
        var rows = ToolboxRows();
        string Text(DesignControlType type, int dy = 0, DesignScrollBarOrientation? o = null)
        {
            var c = ToolboxLayout.Cells.Single(c => c.Tool.ControlType == type && (o == null || c.Tool.Orientation == o));
            return rows[c.Bounds.a.y + dy].Substring(c.Bounds.a.x, c.Bounds.b.x - c.Bounds.a.x);
        }

        Assert.Equal(" ABC ", Text(DesignControlType.InputLine));
        Assert.Equal(" 123 ", Text(DesignControlType.InputLongint));
        Assert.Equal("Text ", Text(DesignControlType.StaticText));
        Assert.Contains("OK", Text(DesignControlType.Button));
        Assert.Equal(" [X] ", Text(DesignControlType.CheckBoxes));
        Assert.Equal(" ( ) ", Text(DesignControlType.RadioButtons).Replace(Text(DesignControlType.RadioButtons)[2], ' '));
        Assert.NotEqual(' ', Text(DesignControlType.RadioButtons)[2]);   // the selected marker
        Assert.Equal(" [+] ", Text(DesignControlType.MultiCheckBoxes));
        Assert.Equal(" Memo", Text(DesignControlType.Memo));
        Assert.Equal("Label", Text(DesignControlType.Label));
        Assert.Equal(new[] { " One", " Two", " Six" },
                     Enumerable.Range(0, 3).Select(dy => Text(DesignControlType.ListBox, dy)));
        Assert.Equal("▲", Text(DesignControlType.ScrollBar, 0, DesignScrollBarOrientation.Vertical));
        Assert.Equal("▼", Text(DesignControlType.ScrollBar, 2, DesignScrollBarOrientation.Vertical));
        var h = Text(DesignControlType.ScrollBar, 0, DesignScrollBarOrientation.Horizontal);
        Assert.Equal('◄', h[0]);
        Assert.Equal('►', h[^1]);

        // Between and around the cells there is only the window background.
        for (int y = 1; y < Palette.size.y - 1; y++)
            for (int x = 1; x < Palette.size.x - 1; x++)
                if (ToolboxLayout.CellAt(new TPoint(x, y)) == null
                    && !(y == 4 && x >= 9 && x <= 12))   // the button's shadow
                    Assert.Equal(' ', rows[y][x]);
    }

    [Fact]
    public void Toolbox_RedrawsUnchanged_AfterMovingIt()
    {
        Palette.Select();
        var before = ToolboxRows();
        Palette.MoveTo(2, 2);
        Assert.Equal(before, ToolboxRows());
    }

    [Fact]
    public void Toolbox_HasNoSelectionMarker_BeforeDuringOrAfterPlacing()
    {
        ArrangeInactiveWindows();
        Surface.Surface.Select();
        var before = ToolboxCells();
        List<(char, byte)> during = null;
        // Third pass: the Button has been picked up and the pointer moved into the dialog.
        _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.DeskTop.Post(() =>
        {
            Surface.Surface.Select();
            during = ToolboxCells().Select(c => (c.Character, (byte)c.Attr)).ToList();
        }))));

        Dispatch(Carry(InCell(DesignControlType.Button), InDialog(3, 2)));
        Dispatch(Pick(InCell(DesignControlType.Memo)), Hover(InDialog(30, 3)), Click(FreeDesktopSpot()));
        Surface.Surface.Select();
        var after = ToolboxCells();

        Assert.NotNull(during);
        Assert.Equal(before.Select(c => (c.Character, (byte)c.Attr)), during);
        Assert.Equal(before.Select(c => c.Character), after.Select(c => c.Character));
        Assert.Equal(before.Select(c => c.Attr), after.Select(c => c.Attr));
        Assert.Null(_app.DragTracker.ActiveTool);
    }

    // ── Click to pick, click to place ─────────────────────────────────────

    [Fact]
    public void Place_ClickCell_MoveFreely_ClickInDialog_PlacesThere()
    {
        ArrangeInactiveWindows();
        int undo = _app.Session.UndoCount;

        // The button is released on the cell; the pointer then moves with no button held.
        Dispatch(Down(InCell(DesignControlType.Button)), Up(InCell(DesignControlType.Button)),
                 Hover(InDialog(10, 3)), Hover(InDialog(6, 4)), Down(InDialog(6, 4)), Up(InDialog(6, 4)));

        var ctrl = Assert.Single(Dialog.Controls);
        Assert.IsType<DesignButtonData>(ctrl);
        Assert.Equal((6, 4), (ctrl.Bounds.Left, ctrl.Bounds.Top));
        Assert.Equal(ctrl.Id, Surface.SelectedControlId);
        Assert.Equal(undo + 1, _app.Session.UndoCount);
        Assert.Equal(ToolDropResult.Placed, _app.DragTracker.LastResult);
        // The design window is active now; nothing remains of the pick.
        Assert.True(Surface.Surface.GetState(Views.sfSelected));
        Assert.Null(_app.DragTracker.Ghost);
        Assert.Null(_app.DragTracker.ActiveTool);

        _app.Execute(Cmd.Undo);
        Assert.Empty(Dialog.Controls);
    }

    [Fact]
    public void Place_PreviewStaysAttached_AfterTheButtonIsReleased()
    {
        ArrangeInactiveWindows();
        DesignerTool? carried = null;
        TPoint? ghostAt = null;
        bool? droppable = null;
        // Fourth pass: after the pick's release and one free move over the dialog.
        _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.DeskTop.Post(() =>
        {
            carried = _app.DragTracker.ActiveTool;
            ghostAt = _app.DragTracker.Ghost?.MakeGlobal(new TPoint(0, 0));
            droppable = _app.DragTracker.Ghost?.Droppable;
        }))));

        Dispatch(Pick(InCell(DesignControlType.Memo)), Hover(InDialog(5, 2)), Key(Keys.kbEsc));

        Assert.Equal(DesignControlType.Memo, carried?.ControlType);
        Assert.Equal(InDialog(5, 2), ghostAt);
        Assert.True(droppable);
        Assert.Empty(Dialog.Controls);
    }

    [Theory]
    [InlineData(DesignControlType.InputLine, null)]
    [InlineData(DesignControlType.StaticText, null)]
    [InlineData(DesignControlType.InputLongint, null)]
    [InlineData(DesignControlType.Button, null)]
    [InlineData(DesignControlType.CheckBoxes, null)]
    [InlineData(DesignControlType.ListBox, null)]
    [InlineData(DesignControlType.RadioButtons, null)]
    [InlineData(DesignControlType.ScrollBar, DesignScrollBarOrientation.Vertical)]
    [InlineData(DesignControlType.Memo, null)]
    [InlineData(DesignControlType.ScrollBar, DesignScrollBarOrientation.Horizontal)]
    [InlineData(DesignControlType.Label, null)]
    [InlineData(DesignControlType.MultiCheckBoxes, null)]
    public void Place_EveryCell_PlacesItsKind(DesignControlType type, DesignScrollBarOrientation? orientation)
    {
        ArrangeInactiveWindows();
        Dispatch(Carry(InCell(type, 0, 0, orientation), InDialog(2, 2)));
        var ctrl = Assert.Single(Dialog.Controls);
        Assert.Equal(type, ctrl.ControlType);
        if (orientation != null) Assert.Equal(orientation, ((DesignScrollBarData)ctrl).Orientation);
        Assert.Equal((2, 2), (ctrl.Bounds.Left, ctrl.Bounds.Top));
    }

    [Fact]
    public void Place_KeepsTheOffsetWhereTheCellWasClicked()
    {
        ArrangeInactiveWindows();
        // Picked at the third column of the input line miniature: the control's left edge
        // stays two columns left of the pointer.
        Dispatch(Carry(InCell(DesignControlType.InputLine, 2), InDialog(9, 3)));
        var ctrl = Assert.Single(Dialog.Controls);
        Assert.Equal((7, 3), (ctrl.Bounds.Left, ctrl.Bounds.Top));
    }

    [Fact]
    public void Place_ClickOutsideTheDialog_PutsTheControlBack()
    {
        ArrangeInactiveWindows();
        int undo = _app.Session.UndoCount;
        bool dirty = _app.IsModified;
        var desktopSpot = FreeDesktopSpot();
        Assert.Null(ToolDragTracker.TopWindowAt(_app.DeskTop, desktopSpot, null) as TWindow);

        Dispatch(Pick(InCell(DesignControlType.Button)), Hover(InDialog(4, 2)), Hover(desktopSpot), Click(desktopSpot));

        Assert.Empty(Dialog.Controls);
        Assert.Equal(undo, _app.Session.UndoCount);
        Assert.Equal(dirty, _app.IsModified);
        Assert.Equal(ToolDropResult.Outside, _app.DragTracker.LastResult);
        Assert.Null(_app.DragTracker.Ghost);
    }

    [Fact]
    public void Place_ClickOnTheFrame_OrOverAnotherWindow_PutsItBack()
    {
        ArrangeInactiveWindows();
        Dispatch(Carry(InCell(DesignControlType.Button), InDialog(0, 3)));
        Assert.Equal(ToolDropResult.Outside, _app.DragTracker.LastResult);

        // The explorer covers part of the design window: a click there is not a placement.
        var explorer = _app.Explorer;
        Surface.Surface.MoveTo(0, explorer.origin.y - 3);
        explorer.Select();
        var covered = explorer.MakeGlobal(new TPoint(5, 3));
        Assert.True(Surface.Surface.MouseInView(covered));
        Dispatch(Carry(InCell(DesignControlType.Button), covered));
        Assert.Equal(ToolDropResult.Outside, _app.DragTracker.LastResult);
        Assert.Empty(Dialog.Controls);
    }

    [Fact]
    public void Place_EscCancels_WithoutUndoStep()
    {
        ArrangeInactiveWindows();
        int undo = _app.Session.UndoCount;
        Dispatch(Pick(InCell(DesignControlType.Memo)), Hover(InDialog(5, 2)), Key(Keys.kbEsc));

        Assert.Equal(ToolDropResult.Cancelled, _app.DragTracker.LastResult);
        Assert.Empty(Dialog.Controls);
        Assert.Equal(undo, _app.Session.UndoCount);
        Assert.Null(_app.DragTracker.Ghost);

        // The next click in the dialog is ordinary design input: it places nothing.
        Dispatch(Click(InDialog(5, 2)));
        Assert.Empty(Dialog.Controls);
    }

    [Fact]
    public void Place_RightClickCancels()
    {
        ArrangeInactiveWindows();
        Dispatch(Pick(InCell(DesignControlType.Button)), Hover(InDialog(5, 2)), RightDown(InDialog(5, 2)), Up(InDialog(5, 2)));
        Assert.Equal(ToolDropResult.Cancelled, _app.DragTracker.LastResult);
        Assert.Empty(Dialog.Controls);
        Assert.Null(_app.DragTracker.ActiveTool);
    }

    [Fact]
    public void Place_ClickOnAnotherCell_PicksThatControlInstead()
    {
        ArrangeInactiveWindows();
        Dispatch(Pick(InCell(DesignControlType.Button)), Hover(InCell(DesignControlType.Memo)),
                 Pick(InCell(DesignControlType.Memo)), Hover(InDialog(3, 2)), Click(InDialog(3, 2)));
        var ctrl = Assert.Single(Dialog.Controls);
        Assert.Equal(DesignControlType.Memo, ctrl.ControlType);
    }

    [Fact]
    public void Place_ClickOnTheSameCellAgain_PutsItBack()
    {
        ArrangeInactiveWindows();
        var cell = InCell(DesignControlType.Button);
        Dispatch(Pick(cell), Hover(InDialog(3, 2)), Hover(cell), Click(cell));
        Assert.Null(_app.DragTracker.ActiveTool);
        Assert.Equal(ToolDropResult.Outside, _app.DragTracker.LastResult);

        // A later click in the dialog is ordinary design input: it does not place anything.
        Dispatch(Click(InDialog(4, 3)));
        Assert.Empty(Dialog.Controls);
    }

    [Fact]
    public void Place_HeldButtonDrag_DoesNotPlaceOnRelease()
    {
        // Not a held-button drag: releasing over the dialog only lets go of the button;
        // the control stays attached to the pointer until a click.
        ArrangeInactiveWindows();
        Dispatch(Down(InCell(DesignControlType.Button)), Move(InDialog(6, 3)), Up(InDialog(6, 3)), Key(Keys.kbEsc));
        Assert.Empty(Dialog.Controls);
        Assert.Equal(ToolDropResult.Cancelled, _app.DragTracker.LastResult);
    }

    [Fact]
    public void Place_Repeatedly_PlacesOneControlEach()
    {
        ArrangeInactiveWindows();
        Dispatch(Carry(InCell(DesignControlType.StaticText), InDialog(2, 2)));
        Dispatch(Carry(InCell(DesignControlType.StaticText), InDialog(2, 4)));
        Dispatch(Carry(InCell(DesignControlType.CheckBoxes), InDialog(2, 6)));

        Assert.Equal(new[] { (2, 2), (2, 4), (2, 6) }, Dialog.Controls.Select(c => (c.Bounds.Left, c.Bounds.Top)));
        Assert.Equal(3, Dialog.Controls.Select(c => c.Name).Distinct().Count());
        Assert.Equal(Dialog.Controls[2].Id, Surface.SelectedControlId);
    }

    [Fact]
    public void Place_LeavesNoCapture_ControlsCanBeSelectedMovedAndResizedAfterwards()
    {
        ArrangeInactiveWindows();
        Dispatch(Carry(InCell(DesignControlType.Button), InDialog(3, 2)));
        var id = Surface.SelectedControlId;
        Surface.ClearSelection();

        // Ordinary design input reaches the design window again: click selects, drag moves.
        Dispatch(Down(InDialog(4, 2)), Move(InDialog(8, 4)), Up(InDialog(8, 4)));
        Assert.Equal(id, Surface.SelectedControlId);
        Assert.Equal((7, 4), (Dialog.FindControl(id).Bounds.Left, Dialog.FindControl(id).Bounds.Top));

        // Lower right corner resizes.
        var b = Dialog.FindControl(id).Bounds;
        Dispatch(Down(InDialog(b.Right - 1, b.Bottom - 1)), Move(InDialog(b.Right + 1, b.Bottom - 1)), Up(InDialog(b.Right + 1, b.Bottom - 1)));
        Assert.Equal(b.Width + 2, Dialog.FindControl(id).Bounds.Width);
    }

    [Fact]
    public void Place_PreviewFollowsThePointer_AcrossWindows_AndShowsWhereItWouldGo()
    {
        ArrangeInactiveWindows();
        TPoint? ghostOverDialog = null, ghostOutside = null;
        bool? droppableOverDialog = null, droppableOutside = null;
        bool ghostDrawnOverDialog = false;
        string hint = null;
        var outside = FreeDesktopSpot();
        // Posted work runs one item per pass of the event loop, so the chain below runs
        // while the control is carried: after the move over the dialog and after the next.
        _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.DeskTop.Post(() =>
        {
            var g = _app.DragTracker.Ghost;
            ghostOverDialog = g?.MakeGlobal(new TPoint(0, 0));
            droppableOverDialog = g?.Droppable;
            _app.Redraw();
            // The preview draws on top of the design window: the button miniature's text.
            var p = InDialog(5, 3);
            ghostDrawnOverDialog = Row(p.x, p.y, 6).Contains("OK");
            _app.Idle();
            hint = ((TStatusLine)_app.StatusLine).Hint(DialogDesignerMenuBuilder.HcSurface);
            _app.DeskTop.Post(() =>
            {
                ghostOutside = _app.DragTracker.Ghost?.MakeGlobal(new TPoint(0, 0));
                droppableOutside = _app.DragTracker.Ghost?.Droppable;
            });
        }))));

        Dispatch(Pick(InCell(DesignControlType.Button)), Hover(InDialog(5, 3)), Hover(outside), Click(outside));

        Assert.Equal(InDialog(5, 3), ghostOverDialog);
        Assert.True(droppableOverDialog);
        Assert.True(ghostDrawnOverDialog);
        Assert.Equal(outside, ghostOutside);
        Assert.False(droppableOutside);
        Assert.Contains("Button", hint);
        Assert.Null(_app.DragTracker.Ghost);
        Assert.Empty(Dialog.Controls);
    }

    [Fact]
    public void Place_DesignWindowClosedMeanwhile_CancelsWithoutChange()
    {
        ArrangeInactiveWindows();
        int undo = _app.Session.UndoCount;
        _app.DeskTop.Post(() => _app.DeskTop.Post(() => Surface.Close()));

        Dispatch(Carry(InCell(DesignControlType.Button), InDialog(4, 3)));

        Assert.Equal(ToolDropResult.TargetChanged, _app.DragTracker.LastResult);
        Assert.Equal(undo, _app.Session.UndoCount);
        Assert.Empty(_app.CurrentDocument.Dialogs.First().Controls);
        Assert.Null(_app.DragTracker.Ghost);
    }

    [Fact]
    public void Place_OtherDialogOpenedMeanwhile_Cancels()
    {
        _app.Execute(Cmd.NewDialog);   // a second dialog to switch to
        string second = Surface.DialogId;
        string first = _app.CurrentDocument.Dialogs.First().Id;
        _app.OpenResource(first);
        ArrangeInactiveWindows();
        _app.DeskTop.Post(() => _app.DeskTop.Post(() => _app.OpenResource(second)));

        Dispatch(Carry(InCell(DesignControlType.Button), InDialog(4, 3)));

        Assert.Equal(ToolDropResult.TargetChanged, _app.DragTracker.LastResult);
        Assert.All(_app.CurrentDocument.Dialogs, d => Assert.Empty(d.Controls));
    }

    [Fact]
    public void Place_CommandMeanwhile_DropsTheControl_AndIsHandledAfterwards()
    {
        ArrangeInactiveWindows();
        Dispatch(Pick(InCell(DesignControlType.Button)), Hover(InDialog(4, 3)), Command(Cmd.HelpKeys), Click(InDialog(4, 3)));

        Assert.Equal(ToolDropResult.Interrupted, _app.DragTracker.LastResult);
        Assert.Empty(Dialog.Controls);
        // The command was handed back and ran: the help window is open.
        Assert.NotNull(_app.DeskTop.FirstThat((v, _) => v is TWindow w && w.title == "Keys and Mouse", null));
    }

    [Fact]
    public void DoubleClick_OnACell_PlacesAtTheFirstFreeSpot()
    {
        ArrangeInactiveWindows();
        var cell = InCell(DesignControlType.StaticText);
        var second = Down(cell);
        second.mouse.doubleClick = true;
        Dispatch(Down(cell), Up(cell), second, Up(cell));
        var ctrl = Assert.Single(Dialog.Controls);
        Assert.Equal(DesignControlType.StaticText, ctrl.ControlType);
        Assert.Equal((1, 1), (ctrl.Bounds.Left, ctrl.Bounds.Top));
        Assert.Null(_app.DragTracker.ActiveTool);
    }

    [Fact]
    public void KeyboardAddMenu_StillPlacesControls_AfterPlacingWithTheMouse()
    {
        ArrangeInactiveWindows();
        Dispatch(Carry(InCell(DesignControlType.Button), InDialog(20, 2)));
        Dispatch(Command(Cmd.AddCheckBoxes));
        Assert.Equal(new[] { DesignControlType.Button, DesignControlType.CheckBoxes }, Dialog.Controls.Select(c => c.ControlType));
        Assert.Equal(Dialog.Controls[1].Id, Surface.SelectedControlId);
    }

    // ── Selection is red ──────────────────────────────────────────────────

    [Theory]
    [InlineData(DesignControlType.StaticText)]
    [InlineData(DesignControlType.Label)]
    [InlineData(DesignControlType.Button)]
    [InlineData(DesignControlType.InputLine)]
    public void ClickingAControl_SelectsIt_AndDrawsItRed(DesignControlType type)
    {
        ArrangeInactiveWindows();
        Dispatch(Carry(InCell(type), InDialog(3, 2)));
        string id = Surface.SelectedControlId;
        Surface.ClearSelection();
        _app.Redraw();
        var b = Dialog.FindControl(id).Bounds;
        var p = InDialog(b.Left, b.Top);
        Assert.NotEqual(0x40, (byte)Cell(p.x, p.y).Attr & 0xF0);

        Dispatch(Click(p));

        Assert.Equal(id, Surface.SelectedControlId);
        _app.Redraw();
        for (int x = b.Left; x < b.Right - 1; x++)
        {
            var c = InDialog(x, b.Top);
            Assert.Equal(0x40, (byte)Cell(c.x, c.y).Attr & 0xF0);   // red background
        }

        // Deselected again: back to the control's own colors.
        Surface.ClearSelection();
        _app.Redraw();
        Assert.NotEqual(0x40, (byte)Cell(p.x, p.y).Attr & 0xF0);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>Click a toolbox cell (press and release there): picks the control up.</summary>
    private static TEvent[] Pick(TPoint cell) => new[] { Down(cell), Up(cell) };

    private static TEvent[] Click(TPoint p) => new[] { Down(p), Up(p) };

    /// <summary>Pick at <paramref name="cell"/>, move freely to <paramref name="target"/> and click there.</summary>
    private static TEvent[] Carry(TPoint cell, TPoint target)
        => new[] { Down(cell), Up(cell), Hover(target), Down(target), Up(target) };

    private void Dispatch(params object[] parts)
        => base.Dispatch(parts.SelectMany(p => p is TEvent e ? new[] { e } : (TEvent[])p).ToArray());
}
