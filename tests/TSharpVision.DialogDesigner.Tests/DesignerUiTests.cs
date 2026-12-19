using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Designer;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// Headless tests of the running application: real views on a 80×25 null display,
/// input delivered as Turbo Vision events (keys through the driver, mouse through the
/// event queue). These are automated driver tests, not interactive sessions.
/// </summary>
[Collection("NonParallel")]
public sealed class DesignerUiTests : IDisposable
{
    private readonly DriverScope _driver;
    private readonly DialogDesignerApp _app;
    private readonly List<string> _messages = new();
    private ushort _answer = Views.cmYes;

    public DesignerUiTests() : this(80, 25) { }

    private DesignerUiTests(ushort cols, ushort rows)
    {
        _driver = new DriverScope(cols, rows);
        _app = new DialogDesignerApp();
        DrainEvents();
        _app.MessageBoxHandler = (text, _) =>
        {
            _messages.Add(text);
            return _answer;
        };
    }

    /// <summary>Removes events a test left in the shared queue so they cannot leak into the next one.</summary>
    internal static void DrainEvents()
    {
        for (int i = 0; i < 1000; i++)
        {
            TEvent e = default;
            TEventQueue.GetNextEvent(ref e);
            if (e.What == Events.evNothing) return;
        }
    }

    public void Dispose()
    {
        DrainEvents();
        _app.ShutDown();
        _driver.Dispose();
    }

    private DesignSurfaceController Surface => _app.Controller;
    private DesignDialogData Dialog => _app.Editor.Dialog(Surface.DialogId);

    private string AddButton(int x, int y)
    {
        var tool = DesignerTools.Find(DesignControlType.Button);
        Assert.NotNull(Surface.PlaceControl(tool, new TPoint(x, y)));
        return Surface.SelectedControlId;
    }

    private static TEvent Key(ushort keyCode, uint shift = 0)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = keyCode;
        ev.keyDown.controlKeyState = shift;
        return ev;
    }

    private static TEvent Mouse(ushort what, TPoint global, uint shift = 0, byte buttons = (byte)Events.mbLeftButton)
    {
        var ev = new TEvent { What = what };
        ev.mouse.where = global;
        ev.mouse.buttons = what == Events.evMouseUp ? (byte)0 : buttons;
        ev.mouse.controlKeyState = shift;
        return ev;
    }

    private TPoint Global(int dialogX, int dialogY) => Surface.Surface.MakeGlobal(new TPoint(dialogX, dialogY));

    private void Send(TView view, TEvent ev) => view.HandleEvent(ref ev);

    private static TEvent _scratch;
    private static ref TEvent Ref(TEvent ev) { _scratch = ev; return ref _scratch; }

    private static TScreenChar Cell(int x, int y)
    {
        var buffer = TScreen.ScreenBuffer;
        return buffer.Data[(int)(y * buffer.Width + x)];
    }

    // ── Startup workspace ─────────────────────────────────────────────────

    [Fact]
    public void Startup_OpensExplorerDesignWindowAndToolbox()
    {
        Assert.NotNull(_app.Explorer);
        Assert.True(Surface.IsOpen);
        Assert.True(_app.PaletteController.IsOpen);
        Assert.Equal(_app.CurrentDocument.Dialogs.First().Id, Surface.DialogId);
        Assert.False(_app.IsModified);
    }

    [Fact]
    public void Startup_WindowsFitThe80x25Desktop()
    {
        var desk = _app.DeskTop.GetExtent();
        foreach (TView w in new TView[] { _app.Explorer, Surface.Surface, _app.PaletteController.Palette })
        {
            var b = w.GetBounds();
            Assert.True(b.a.x >= desk.a.x && b.a.y >= desk.a.y && b.b.x <= desk.b.x && b.b.y <= desk.b.y, $"{w.GetType().Name} {b}");
        }
    }

    [Fact]
    public void MenuBar_HasDesignerMenusInOrder()
    {
        var names = new List<string>();
        for (var item = _app.MenuBar.Menu.Items; item != null; item = item.Next) names.Add(item.Name);
        Assert.Equal(new[] { "~F~ile", "~E~dit", "~R~esource", "~A~dd", "~O~perations", "O~p~tions", "~W~indow", "~H~elp" }, names);
    }

    [Fact]
    public void EveryDesignerMenuCommand_IsManaged_AndHasAHint()
    {
        var managed = CommandStates.Compute(new DesignerState());
        var commands = new List<ushort>();
        void Walk(TMenu menu)
        {
            for (var item = menu?.Items; item != null; item = item.Next)
            {
                if (item.SubMenu != null && item.Command == 0) Walk(item.SubMenu);
                else if (item.Name != null && item.Command >= 500 && item.Command < 600) commands.Add(item.Command);
            }
        }
        Walk(_app.MenuBar.Menu);
        Assert.True(commands.Count >= 40, $"only {commands.Count} designer commands found");
        foreach (ushort c in commands)
        {
            Assert.True(managed.ContainsKey(c), $"command {c} is not enabled/disabled by CommandStates");
            Assert.False(string.IsNullOrEmpty(DialogDesignerMenuBuilder.HintFor(c)), $"command {c} has no status hint");
        }
    }

    [Fact]
    public void CommandStates_FollowUndoAndSelection()
    {
        _app.UpdateCommandStates();
        Assert.False(TView.CommandEnabled(Cmd.Undo));
        Assert.False(TView.CommandEnabled(Cmd.DeleteSelected));
        Assert.True(TView.CommandEnabled(Cmd.Save));

        AddButton(2, 2);
        _app.UpdateCommandStates();
        Assert.True(TView.CommandEnabled(Cmd.Undo));
        Assert.True(TView.CommandEnabled(Cmd.DeleteSelected));
        Assert.False(TView.CommandEnabled(Cmd.Redo));

        _app.Execute(Cmd.Undo);
        _app.UpdateCommandStates();
        Assert.True(TView.CommandEnabled(Cmd.Redo));
        Assert.False(TView.CommandEnabled(Cmd.DeleteSelected));
    }

    // ── Placing controls ──────────────────────────────────────────────────

    // Toolbox drag-and-drop and its replaced click-to-place tests: ToolboxDragTests.

    [Theory]
    [InlineData(Cmd.AddStaticText, DesignControlType.StaticText)]
    [InlineData(Cmd.AddInputLine, DesignControlType.InputLine)]
    [InlineData(Cmd.AddInputLongint, DesignControlType.InputLongint)]
    [InlineData(Cmd.AddButton, DesignControlType.Button)]
    [InlineData(Cmd.AddCheckBoxes, DesignControlType.CheckBoxes)]
    [InlineData(Cmd.AddMultiCheckBoxes, DesignControlType.MultiCheckBoxes)]
    [InlineData(Cmd.AddRadioButtons, DesignControlType.RadioButtons)]
    [InlineData(Cmd.AddListBox, DesignControlType.ListBox)]
    [InlineData(Cmd.AddMemo, DesignControlType.Memo)]
    [InlineData(Cmd.AddHScrollBar, DesignControlType.ScrollBar)]
    [InlineData(Cmd.AddVScrollBar, DesignControlType.ScrollBar)]
    [InlineData(Cmd.AddLabel, DesignControlType.Label)]
    public void AddMenu_PlacesEveryKindInsideTheFrame(ushort command, DesignControlType type)
    {
        Assert.True(_app.Execute(command));
        var ctrl = Assert.Single(Dialog.Controls);
        Assert.Equal(type, ctrl.ControlType);
        Assert.True(ctrl.Bounds.Left >= 1 && ctrl.Bounds.Top >= 1);
        Assert.True(ctrl.Bounds.Right <= Dialog.Width - 1 && ctrl.Bounds.Bottom <= Dialog.Height - 1);
        if (command == Cmd.AddHScrollBar) Assert.Equal(DesignScrollBarOrientation.Horizontal, ((DesignScrollBarData)ctrl).Orientation);
        if (command == Cmd.AddVScrollBar) Assert.Equal(DesignScrollBarOrientation.Vertical, ((DesignScrollBarData)ctrl).Orientation);
        _app.Redraw();
    }

    [Fact]
    public void AddMenu_TwiceUsesFreeSpot()
    {
        _app.Execute(Cmd.AddStaticText);
        _app.Execute(Cmd.AddStaticText);
        var a = Dialog.Controls[0].Bounds;
        var b = Dialog.Controls[1].Bounds;
        Assert.False(a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom, "controls overlap");
    }

    // ── Keyboard editing ──────────────────────────────────────────────────

    [Fact]
    public void Arrows_MoveSelection_ShiftArrowsResize_OneUndoStepPerRun()
    {
        string id = AddButton(2, 2);
        var before = Dialog.FindControl(id).Bounds.Clone();
        Send(Surface.Surface, Key(Keys.kbRight));
        Send(Surface.Surface, Key(Keys.kbRight));
        Send(Surface.Surface, Key(Keys.kbDown));
        var moved = Dialog.FindControl(id).Bounds;
        Assert.Equal((before.Left + 2, before.Top + 1), (moved.Left, moved.Top));

        Send(Surface.Surface, Key(Keys.kbRight, Keys.kbShift));
        Assert.Equal(before.Width + 1, Dialog.FindControl(id).Bounds.Width);

        _app.Execute(Cmd.Undo);   // the resize
        _app.Execute(Cmd.Undo);   // the three moves
        Assert.Equal(before.ToString(), Dialog.FindControl(id).Bounds.ToString());
    }

    [Fact]
    public void Del_DeletesSelection_Ins_Duplicates_Tab_Cycles()
    {
        string a = AddButton(2, 2);
        string b = AddButton(2, 6);
        Send(Surface.Surface, Key(Keys.kbTab));
        Assert.Equal(a, Surface.SelectedControlId);
        Send(Surface.Surface, Key(Keys.kbIns));
        Assert.Equal(3, Dialog.Controls.Count);
        Send(Surface.Surface, Key(Keys.kbDel));
        Assert.Equal(new[] { a, b }, Dialog.Controls.Select(c => c.Id));
        Send(Surface.Surface, Key(Keys.kbShiftTab));
        Assert.Equal(b, Surface.SelectedControlId);
    }

    [Fact]
    public void SelectAll_ThenDelete_RemovesEverything_UndoRestores()
    {
        AddButton(2, 2);
        AddButton(2, 6);
        _app.Execute(Cmd.SelectAll);
        Assert.Equal(2, Surface.SelectedControlIds.Count);
        _app.Execute(Cmd.DeleteSelected);
        Assert.Empty(Dialog.Controls);
        _app.Execute(Cmd.Undo);
        Assert.Equal(2, Dialog.Controls.Count);
    }

    // ── Mouse editing ─────────────────────────────────────────────────────

    [Fact]
    public void MouseDrag_MovesControl_AsOneUndoStep()
    {
        string id = AddButton(2, 2);
        Surface.ClearSelection();
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, Global(5, 3)));
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, Global(8, 4)));
        TEventQueue.Enqueue(Mouse(Events.evMouseUp, Global(8, 4)));
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(3, 2)));

        var b = Dialog.FindControl(id).Bounds;
        Assert.Equal((7, 4), (b.Left, b.Top));
        Assert.Equal(id, Surface.SelectedControlId);
        _app.Execute(Cmd.Undo);
        Assert.Equal((2, 2), (Dialog.FindControl(id).Bounds.Left, Dialog.FindControl(id).Bounds.Top));
    }

    [Fact]
    public void MouseDrag_EscCancels_WithoutUndoStep()
    {
        string id = AddButton(2, 2);
        bool couldUndo = _app.Session.CanUndo;
        string label = _app.Session.UndoLabel;
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, Global(9, 6)));
        _driver.Driver.EnqueueKey(Key(Keys.kbEsc));
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(3, 2)));

        Assert.Equal((2, 2), (Dialog.FindControl(id).Bounds.Left, Dialog.FindControl(id).Bounds.Top));
        Assert.Equal(couldUndo, _app.Session.CanUndo);
        Assert.Equal(label, _app.Session.UndoLabel);
    }

    [Fact]
    public void MouseDrag_OnCorner_Resizes()
    {
        string id = AddButton(2, 2);
        var b = Dialog.FindControl(id).Bounds;
        var corner = new TPoint(b.Right - 1, b.Bottom - 1);
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, Global(corner.x + 3, corner.y + 1)));
        TEventQueue.Enqueue(Mouse(Events.evMouseUp, Global(corner.x + 3, corner.y + 1)));
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(corner.x, corner.y)));

        var r = Dialog.FindControl(id).Bounds;
        Assert.Equal((b.Left, b.Top, b.Width + 3, b.Height + 1), (r.Left, r.Top, r.Width, r.Height));
    }

    [Fact]
    public void MouseDrag_IsClampedInsideFrame()
    {
        string id = AddButton(2, 2);
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, Global(200, 200)));
        TEventQueue.Enqueue(Mouse(Events.evMouseUp, Global(200, 200)));
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(2, 2)));
        var r = Dialog.FindControl(id).Bounds;
        Assert.True(r.Right <= Dialog.Width - 1 && r.Bottom <= Dialog.Height - 1);
    }

    [Fact]
    public void RubberBand_SelectsEnclosedControls()
    {
        string a = AddButton(2, 2);
        string b = AddButton(2, 6);
        Surface.ClearSelection();
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, Global(Dialog.Width - 2, Dialog.Height - 2)));
        TEventQueue.Enqueue(Mouse(Events.evMouseUp, Global(Dialog.Width - 2, Dialog.Height - 2)));
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(1, 1)));
        Assert.Equal(new[] { a, b }.OrderBy(x => x), Surface.SelectedControlIds.OrderBy(x => x));
    }

    [Fact]
    public void ShiftClick_TogglesSelection()
    {
        string a = AddButton(2, 2);
        string b = AddButton(2, 6);
        Surface.SelectOnly(a);
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(3, 6), Keys.kbShift));
        Assert.Equal(2, Surface.SelectedControlIds.Count);
        Send(Surface.Surface, Mouse(Events.evMouseDown, Global(3, 2), Keys.kbShift));
        Assert.Equal(b, Assert.Single(Surface.SelectedControlIds));
    }

    [Fact]
    public void ClickOnFrame_IsNotDesignInput()
    {
        AddButton(2, 2);
        int before = Dialog.Controls.Count;
        var ev = Mouse(Events.evMouseDown, Global(0, 3));
        // The frame handles it (or nothing does); no control may be placed on the frame.
        TEventQueue.Enqueue(Mouse(Events.evMouseUp, Global(0, 3)));
        Send(Surface.Surface, ev);
        Assert.Equal(before, Dialog.Controls.Count);
    }

    // ── Rendering ─────────────────────────────────────────────────────────

    [Fact]
    public void Selection_IsVisible_AndShowsResizeHandle()
    {
        string id = AddButton(2, 2);
        Surface.ClearSelection();
        _app.Redraw();
        var b = Dialog.FindControl(id).Bounds;
        var corner = Global(b.Right - 1, b.Bottom - 1);
        var topLeft = Global(b.Left, b.Top);
        var normal = Cell(topLeft.x, topLeft.y).Attr;

        Surface.SelectOnly(id);
        _app.Redraw();
        Assert.NotEqual(normal, Cell(topLeft.x, topLeft.y).Attr);
        Assert.Equal('┘', Cell(corner.x, corner.y).Character);
    }

    [Fact]
    public void SecondarySelection_HasNoHandle()
    {
        string a = AddButton(2, 2);
        string b = AddButton(2, 6);
        Surface.SelectOnly(a);
        Surface.ToggleSelection(b);
        _app.Redraw();
        var ba = Dialog.FindControl(a).Bounds;
        Assert.NotEqual('┘', Cell(Global(ba.Right - 1, ba.Bottom - 1).x, Global(ba.Right - 1, ba.Bottom - 1).y).Character);
    }

    [Fact]
    public void Screen_HasNoInvisibleText_WithEveryControlKind()
    {
        foreach (ushort c in new[] { Cmd.AddStaticText, Cmd.AddInputLine, Cmd.AddButton, Cmd.AddCheckBoxes, Cmd.AddListBox,
                                     Cmd.AddMemo, Cmd.AddVScrollBar, Cmd.AddLabel, Cmd.AddRadioButtons, Cmd.AddMultiCheckBoxes })
            _app.Execute(c);
        _app.Execute(Cmd.SelectAll);
        _app.Execute(Cmd.HelpKeys);
        _app.Redraw();
        var buffer = TScreen.ScreenBuffer;
        for (int y = 0; y < buffer.Height; y++)
            for (int x = 0; x < buffer.Width; x++)
            {
                var cell = Cell(x, y);
                if (cell.Character is ' ' or '\0') continue;
                Assert.False(cell.Attr.Foreground == cell.Attr.Background >> 4,
                             $"invisible '{cell.Character}' at {x},{y} attr {cell.Attr.Foreground:X}/{cell.Attr.Background:X}");
            }
    }

    [Fact]
    public void DesignWindow_ShowsControlsAtCompiledPositions()
    {
        Surface.PlaceControl(DesignerTools.Find(DesignControlType.StaticText), new TPoint(3, 2));
        var ctrl = (DesignStaticTextData)Dialog.Controls.Single();
        var copy = (DesignStaticTextData)ctrl.Clone();
        copy.Text = "Hello";
        _app.Editor.UpdateControl(Dialog.Id, copy);
        Surface.ClearSelection();
        _app.Redraw();

        // A TStaticText at bounds (3, 2) inside a dialog draws its first character at
        // dialog-local (3, 2): the same cell the compiled dialog would use.
        var at = Global(3, 2);
        Assert.Equal('H', Cell(at.x, at.y).Character);
    }

    // ── Window resize and focus ───────────────────────────────────────────

    [Fact]
    public void ResizingDesignWindow_ResizesDialog_Undoable()
    {
        int width = Dialog.Width;
        var r = Surface.Surface.GetBounds();
        r.b.x += 4;
        Surface.Surface.ChangeBounds(r);
        Assert.Equal(width + 4, Dialog.Width);
        _app.Execute(Cmd.Undo);
        Assert.Equal(width, Dialog.Width);
        Assert.Equal(width, Surface.Surface.size.x);
    }

    [Fact]
    public void UndoRedo_RebuildsLiveViews()
    {
        AddButton(2, 2);
        int hosts = CountHosts();
        _app.Execute(Cmd.Undo);
        Assert.Equal(hosts - 1, CountHosts());
        _app.Execute(Cmd.Redo);
        Assert.Equal(hosts, CountHosts());
    }

    private int CountHosts()
    {
        int n = 0;
        Surface.Surface.ForEachView(v => { if (v is DesignControlHost) n++; });
        return n;
    }

    [Fact]
    public void DeletingTheDialogResource_ClosesDesignWindow()
    {
        string id = Surface.DialogId;
        _app.Explorer.SelectResource(id);
        _app.Execute(Cmd.DeleteResource);
        Assert.False(Surface.IsOpen);
        _app.Execute(Cmd.Undo);
        Assert.Single(_app.CurrentDocument.Dialogs);
    }

    // ── Resource explorer ─────────────────────────────────────────────────

    [Fact]
    public void Explorer_ListsResources_AndFollowsChanges()
    {
        Assert.Single(_app.Explorer.RowTexts);
        _app.Execute(Cmd.NewMenu);
        _app.Execute(Cmd.NewStatusLine);
        _app.Execute(Cmd.NewStringTable);
        Assert.Equal(4, _app.Explorer.RowTexts.Count);
        Assert.Contains("Status line", _app.Explorer.RowTexts[2]);
        _app.Execute(Cmd.Undo);
        Assert.Equal(3, _app.Explorer.RowTexts.Count);
    }

    [Fact]
    public void Explorer_TitleShowsModifiedMark()
    {
        Assert.DoesNotContain("*", _app.Explorer.title);
        AddButton(2, 2);
        Assert.EndsWith(" *", _app.Explorer.title);
        _app.Execute(Cmd.Undo);
        Assert.DoesNotContain("*", _app.Explorer.title);
    }

    [Fact]
    public void Explorer_DuplicateAndDelete_WithConfirmation()
    {
        string id = _app.CurrentDocument.Resources[0].Id;
        _app.Explorer.SelectResource(id);
        _app.Execute(Cmd.DuplicateResource);
        Assert.Equal(2, _app.CurrentDocument.Resources.Count);

        _answer = Views.cmNo;
        _app.Explorer.SelectResource(id);
        _app.Execute(Cmd.DeleteResource);
        Assert.Equal(2, _app.CurrentDocument.Resources.Count);
        Assert.Contains("Delete", _messages.Last());

        _answer = Views.cmYes;
        _app.Execute(Cmd.DeleteResource);
        Assert.Single(_app.CurrentDocument.Resources);
    }

    [Fact]
    public void NewDialog_OpensItInDesignWindow()
    {
        _app.Execute(Cmd.NewDialog);
        Assert.Equal(2, _app.CurrentDocument.Dialogs.Count());
        Assert.Equal(_app.CurrentDocument.Dialogs.Last().Id, Surface.DialogId);
    }

    // ── Entry editors ─────────────────────────────────────────────────────

    [Fact]
    public void MenuResource_OpensListEditor_DeleteAndMove()
    {
        _app.Execute(Cmd.NewMenu);
        var window = _app.ListWindows.Values.Single();
        Assert.Equal(2, window.Rows.Count);   // ~F~ile and its E~x~it item
        window.FocusRow(1);
        window.Execute(ResourceListWindow.CmDeleteRow);
        Assert.Single(window.Rows);
        _app.Execute(Cmd.Undo);
        Assert.Equal(2, window.Rows.Count);
    }

    [Fact]
    public void StatusAndStringEditors_ShowRows()
    {
        _app.Execute(Cmd.NewStatusLine);
        var status = _app.ListWindows.Values.Single();
        Assert.Equal(RowKind.StatusRange, status.Rows[0].Kind);
        _app.Execute(Cmd.NewStringTable);
        var strings = _app.ListWindows.Values.Single(w => w != status);
        Assert.Empty(strings.Rows);
    }

    [Fact]
    public void ListEditor_ClosesWhenResourceDeleted()
    {
        string id = _app.AddResource(DesignResourceKind.StatusBar);
        var window = _app.ListWindows[id];
        _app.Editor.DeleteResource(id);
        Assert.Null(window.owner);
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    [Fact]
    public void Exit_WithUnsavedChanges_Cancel_KeepsRunning()
    {
        AddButton(2, 2);
        _answer = Views.cmCancel;
        Assert.False(_app.Valid(Views.cmQuit));
        Assert.Contains("unsaved", _messages.Last());
    }

    [Fact]
    public void Exit_WithUnsavedChanges_Discard_Quits()
    {
        AddButton(2, 2);
        _answer = Views.cmNo;
        Assert.True(_app.Valid(Views.cmQuit));
    }

    [Fact]
    public void Exit_Clean_DoesNotAsk()
    {
        Assert.True(_app.Valid(Views.cmQuit));
        Assert.Empty(_messages);
    }

    [Fact]
    public void Exit_SaveChosen_ButSaveAsCancelled_KeepsRunning()
    {
        AddButton(2, 2);
        _answer = Views.cmYes;
        _app.FileNameHandler = (_, _, _) => null;
        Assert.False(_app.Valid(Views.cmQuit));
    }

    [Fact]
    public void SaveAs_Then_OpenFile_RoundTrip()
    {
        using var dir = new TempDir();
        AddButton(2, 2);
        string path = dir.File("ui.trc");
        _app.FileNameHandler = (_, _, _) => path;
        Assert.True(_app.SaveAs());
        Assert.False(_app.IsModified);

        _app.Execute(Cmd.NewDocument);
        Assert.True(_app.Session.IsUntitled);
        Assert.True(_app.OpenFile(path));
        Assert.Single(_app.CurrentDocument.Dialogs.First().Controls);
        Assert.True(Surface.IsOpen);
    }

    [Fact]
    public void SaveAs_ExistingFile_Declined_DoesNotWrite()
    {
        using var dir = new TempDir();
        string path = dir.Write("exists.trc", "// keep\n");
        _app.FileNameHandler = (_, _, _) => path;
        _answer = Views.cmNo;
        Assert.False(_app.SaveAs());
        Assert.Equal("// keep\n", File.ReadAllText(path));
        Assert.Contains("already exists", _messages.Last());
    }

    [Fact]
    public void SaveAs_WithoutExtension_AddsTrc()
    {
        using var dir = new TempDir();
        _app.FileNameHandler = (_, _, _) => Path.Combine(dir.Path, "noext");
        Assert.True(_app.SaveAs());
        Assert.True(File.Exists(Path.Combine(dir.Path, "noext.trc")));
    }

    [Fact]
    public void OpenFile_Broken_ReportsAndKeepsCurrentDocument()
    {
        using var dir = new TempDir();
        string path = dir.Write("broken.trc", "resource dialog \"x\" {\n  bounds (0, 0;\n}\n");
        var before = _app.Session;
        Assert.False(_app.OpenFile(path));
        Assert.Same(before, _app.Session);
        Assert.Contains("2:", _messages.Last());
    }

    [Fact]
    public void Reload_AsksWhenDirty()
    {
        using var dir = new TempDir();
        string path = dir.Write("r.trc", Scripts.Dialog);
        Assert.True(_app.OpenFile(path));
        _app.Execute(Cmd.AddLabel);
        _answer = Views.cmNo;
        _app.Execute(Cmd.Reload);
        Assert.True(_app.IsModified);
        _answer = Views.cmYes;
        _app.Execute(Cmd.Reload);
        Assert.False(_app.IsModified);
        Assert.Equal(2, _app.CurrentDocument.Dialogs.First().Controls.Count);
    }

    [Fact]
    public void CloseDocument_LeavesEmptyScript()
    {
        _app.Execute(Cmd.CloseDocument);
        Assert.Empty(_app.CurrentDocument.Resources);
        Assert.False(Surface.IsOpen);
        Assert.NotNull(_app.Explorer);
        Assert.False(_app.IsModified);
    }

    [Fact]
    public void ViewSource_OpensTextWindow_WithScript()
    {
        _app.Execute(Cmd.ViewSource);
        TextViewWindow window = null;
        _app.DeskTop.ForEachView(v => window ??= v as TextViewWindow);
        Assert.NotNull(window);
        Assert.Contains(window.Lines, l => l.StartsWith("resource dialog", StringComparison.Ordinal));
    }

    [Fact]
    public void Check_CleanDocument_ReportsNoProblems()
    {
        _app.Execute(Cmd.CheckDocument);
        Assert.Equal("No problems found.", _messages.Last());
    }

    [Fact]
    public void TryTarget_IsTheDesignedDialog()
        => Assert.Equal(Surface.DialogId, _app.TryTarget().Id);

    [Fact]
    public void HelpText_FitsAn80ColumnWindow()
        => Assert.All(HelpText.Lines, l => Assert.True(l.Length <= 76, l));

    [Fact]
    public void TabOrderDialog_MovesFocusedControl()
    {
        var dlg = new TabOrderDialog(new[] { ("a", "A"), ("b", "B"), ("c", "C") });
        dlg.FocusRow(2);
        dlg.MoveFocused(-1);
        Assert.Equal(new[] { "a", "c", "b" }, dlg.Order);
        dlg.MoveFocused(-1);
        dlg.MoveFocused(-1);
        Assert.Equal(new[] { "c", "a", "b" }, dlg.Order);
        dlg.ShutDown();
    }

    [Fact]
    public void ConstantsSheet_RefusesDuplicateName()
    {
        var a = new DesignConstItem { Name = "cmA", Value = 1 };
        var b = new DesignConstItem { Name = "cmB", Value = 2 };
        var sheet = ConstantsDialog.SheetFor(b, new[] { a, b });
        Assert.NotEmpty(sheet.TryApply(new Dictionary<string, object> { ["Name"] = "cmA" }));
        Assert.Empty(sheet.TryApply(new Dictionary<string, object> { ["Name"] = "cmC", ["Value"] = "0x10" }));
        Assert.Equal(("cmC", 16), (b.Name, b.Value));
    }
}

/// <summary>The designer at a larger screen size.</summary>
[Collection("NonParallel")]
public sealed class DesignerLargeScreenTests : IDisposable
{
    private readonly DriverScope _driver = new(132, 43);

    public void Dispose() => _driver.Dispose();

    [Fact]
    public void Startup_At132x43_WindowsFitAndToolboxIsLeftAligned()
    {
        var app = new DialogDesignerApp();
        try
        {
            var desk = app.DeskTop.GetExtent();
            var palette = app.PaletteController.Palette.GetBounds();
            Assert.Equal(1, palette.a.x);
            Assert.True(app.Controller.Surface.GetBounds().b.y <= app.Explorer.GetBounds().a.y);
            Assert.Equal(desk.b.y, app.Explorer.GetBounds().b.y);
            app.Redraw();
        }
        finally
        {
            app.ShutDown();
        }
    }
}
