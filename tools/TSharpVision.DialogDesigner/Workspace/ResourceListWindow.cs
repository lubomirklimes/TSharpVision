using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// Editor window of a menu bar, status line or string table: the entries as a list
/// (submenus and ranges indented) with buttons to add, edit, delete and reorder them.
/// Every change is one undoable step of the document; the list follows undo and redo.
/// </summary>
internal sealed class ResourceListWindow : TWindow
{
    public const ushort CmAdd = 591, CmAddSubmenu = 592, CmAddSeparator = 593, CmEditRow = 594,
                        CmDeleteRow = 595, CmUp = 596, CmDown = 597, CmAddRange = 598;

    private readonly DocumentEditor _editor;
    private readonly TProgram _app;

    /// <summary>
    /// The command picker of one entry property dialog (the Constants Manager in pick mode on
    /// <paramref name="stage"/>: a constant created there is declared only when the entry is confirmed).
    /// </summary>
    private Properties.IdentifierServices IdentifiersFor(ConstantStage stage) => new()
    {
        Pick = (app, category, current) => ConstantsDialog.Pick(app, _editor, category, current, stage: stage),
    };
    private readonly RowList _list;
    private List<ResourceRow> _rows = new();

    public string ResourceId { get; }

    public ResourceListWindow(TRect bounds, DocumentEditor editor, string resourceId, TProgram app)
        : base(bounds, string.Empty, Views.wnNoNumber)
    {
        _editor = editor;
        _app = app;
        ResourceId = resourceId;
        flags = (byte)(Views.wfMove | Views.wfGrow | Views.wfClose | Views.wfZoom);
        options |= Views.ofTileable;

        int buttonsLeft = size.x - 18;
        var vsb = new TScrollBar(new TRect(buttonsLeft - 2, 1, buttonsLeft - 1, size.y - 1));
        vsb.growMode = Views.gfGrowLoX | Views.gfGrowHiX | Views.gfGrowHiY;
        Insert(vsb);
        _list = new RowList(new TRect(1, 1, buttonsLeft - 2, size.y - 1), vsb)
        {
            growMode = Views.gfGrowHiX | Views.gfGrowHiY,
        };
        Insert(_list);

        var kind = Resource?.Kind ?? DesignResourceKind.Strings;
        var buttons = new List<(string, ushort)>();
        switch (kind)
        {
            case DesignResourceKind.Menu:
                buttons.Add(("~A~dd item", CmAdd));
                buttons.Add(("Add ~s~ubmenu", CmAddSubmenu));
                buttons.Add(("Add se~p~arator", CmAddSeparator));
                break;
            case DesignResourceKind.StatusBar:
                buttons.Add(("~A~dd item", CmAdd));
                buttons.Add(("Add ~r~ange", CmAddRange));
                break;
            default:
                buttons.Add(("~A~dd string", CmAdd));
                break;
        }
        buttons.Add(("~E~dit...", CmEditRow));
        buttons.Add(("~D~elete", CmDeleteRow));
        buttons.Add(("Move ~u~p", CmUp));
        buttons.Add(("Move do~w~n", CmDown));

        int y = 1;
        foreach (var (title, cmd) in buttons)
        {
            if (y + 2 > size.y - 1) break;
            var b = new TButton(new TRect(buttonsLeft, y, size.x - 2, y + 2), title, cmd, ButtonConstants.bfNormal)
            {
                growMode = Views.gfGrowLoX | Views.gfGrowHiX,
            };
            Insert(b);
            y += 2;
        }

        _editor.Session.Changed += Refresh;
        Refresh();
        _list.Select();
    }

    private DesignResource Resource => _editor.Session.Document.FindResource(ResourceId);

    /// <summary>The rows shown (for tests and the status line).</summary>
    public IReadOnlyList<ResourceRow> Rows => _rows;

    public int FocusedRow => _rows.Count == 0 ? -1 : Math.Clamp(_list.focused, 0, _rows.Count - 1);

    public void FocusRow(int row)
    {
        if (row >= 0 && row < _rows.Count) _list.FocusItem(row);
    }

    public override void ShutDown()
    {
        _editor.Session.Changed -= Refresh;
        base.ShutDown();
    }

    /// <summary>Re-reads the resource (after any document change); closes when it no longer exists.</summary>
    public void Refresh()
    {
        var r = Resource;
        if (r == null)
        {
            if (owner != null) Close();
            return;
        }
        title = $"{DesignResource.KindDisplayName(r.Kind)}: {r.Key}";
        frame?.DrawView();
        int keep = _list.focused;
        _rows = ResourceRows.Rows(r);
        var items = new TStringCollection();
        foreach (var row in _rows) items.Insert(row.Text);
        _list.NewList(items);
        if (_rows.Count > 0) _list.FocusItem(Math.Clamp(keep, 0, _rows.Count - 1));
        _list.DrawView();
    }

    private void FocusPath(IReadOnlyList<int> path)
    {
        int index = _rows.FindIndex(r => r.Path.SequenceEqual(path));
        if (index >= 0) _list.FocusItem(index);
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evBroadcast && ev.message.command == Views.cmListItemSelected
            && ReferenceEquals(ev.message.infoPtr, _list))
        {
            ClearEvent(ref ev);
            Execute(CmEditRow);
            return;
        }
        if (ev.What == Events.evKeyDown && GetState(Views.sfSelected))
        {
            ushort cmd = ev.keyDown.keyCode switch
            {
                Keys.kbIns => CmAdd,
                Keys.kbDel => CmDeleteRow,
                _ => 0,
            };
            if (cmd != 0)
            {
                ClearEvent(ref ev);
                Execute(cmd);
                return;
            }
        }
        if (ev.What == Events.evCommand && ev.message.command is >= CmAdd and <= CmAddRange)
        {
            ushort cmd = ev.message.command;
            ClearEvent(ref ev);
            Execute(cmd);
        }
    }

    /// <summary>Performs one of the window's commands on the focused row.</summary>
    public void Execute(ushort command)
    {
        var resource = Resource;
        if (resource == null) return;
        var row = FocusedRow >= 0 ? _rows[FocusedRow] : null;
        try
        {
            switch (resource)
            {
                case DesignMenuData m:      ExecuteMenu(m, row, command); break;
                case DesignStatusBarData s: ExecuteStatus(s, row, command); break;
                case DesignStringTableData t: ExecuteStrings(t, row, command); break;
            }
        }
        catch (DesignEditException ex)
        {
            MsgBox.MessageBox(_app.DeskTop, ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
        _list.Select();
    }

    private void Apply(DesignResource copy, string label, IReadOnlyList<int> focus, ConstantStage stage = null)
    {
        _editor.ReplaceResource(copy, label, stage: stage);
        if (focus != null) FocusPath(focus);
    }

    private bool ConfirmDelete(string what)
        => MsgBox.MessageBox(_app.DeskTop, $"Delete {what}?", MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton)
           == Views.cmYes;

    private void ExecuteMenu(DesignMenuData menu, ResourceRow row, ushort command)
    {
        var path = row?.Path;
        switch (command)
        {
            case CmAdd:
            case CmAddSubmenu:
            case CmAddSeparator:
            {
                var entry = command switch
                {
                    CmAddSubmenu   => new DesignMenuEntry { Kind = DesignMenuEntryKind.Submenu, Title = "~N~ew" },
                    CmAddSeparator => new DesignMenuEntry { Kind = DesignMenuEntryKind.Separator },
                    _              => new DesignMenuEntry { Title = "~N~ew item" },
                };
                var stage = new ConstantStage(_editor);
                if (entry.Kind != DesignMenuEntryKind.Separator && !PropertyDialog.Run(_app, PropertySheets.ForMenuEntry(entry, stage, IdentifiersFor(stage))))
                    return;
                var (copy, newPath) = ResourceRows.InsertMenuEntry(menu, path, entry);
                Apply(copy, "Add Menu Entry", newPath, stage);
                break;
            }
            case CmEditRow when path != null:
            {
                var entry = ResourceRows.MenuEntryAt(menu.Items, path).Clone();
                if (entry.Kind == DesignMenuEntryKind.Separator) return;
                var stage = new ConstantStage(_editor);
                if (PropertyDialog.Run(_app, PropertySheets.ForMenuEntry(entry, stage, IdentifiersFor(stage))))
                    Apply(ResourceRows.ReplaceMenuEntry(menu, path, entry), "Edit Menu Entry", path, stage);
                break;
            }
            case CmDeleteRow when path != null:
            {
                var entry = ResourceRows.MenuEntryAt(menu.Items, path);
                if (entry.Kind == DesignMenuEntryKind.Submenu && entry.Children.Count > 0
                    && !ConfirmDelete($"the submenu \"{entry.Title}\" and its {entry.Children.Count} entries"))
                    return;
                Apply(ResourceRows.DeleteMenuEntry(menu, path), "Delete Menu Entry", null);
                break;
            }
            case CmUp when path != null:
            case CmDown when path != null:
            {
                var moved = ResourceRows.MoveMenuEntry(menu, path, command == CmUp ? -1 : 1);
                if (moved != null) Apply(moved.Value.Menu, "Move Menu Entry", moved.Value.Path);
                break;
            }
        }
    }

    private void ExecuteStatus(DesignStatusBarData bar, ResourceRow row, ushort command)
    {
        var path = row?.Path;
        switch (command)
        {
            case CmAddRange:
            {
                var range = new DesignStatusRange { Min = 0, Max = 65535 };
                if (!PropertyDialog.Run(_app, PropertySheets.ForStatusRange(range))) return;
                var (copy, newPath) = ResourceRows.InsertStatusRange(bar, path is { Count: > 0 } ? new[] { path[0] } : null, range);
                Apply(copy, "Add Status Range", newPath);
                break;
            }
            case CmAdd:
            {
                if (bar.Ranges.Count == 0)
                    throw new DesignEditException("Add a range first; status items belong to a help-context range.");
                var item = new DesignStatusItem { Text = "~F1~ Help", Command = "cmHelp", KeyText = "F1" };
                var stage = new ConstantStage(_editor);
                if (!PropertyDialog.Run(_app, PropertySheets.ForStatusItem(item, stage, IdentifiersFor(stage)))) return;
                var inserted = ResourceRows.InsertStatusItem(bar, path, item);
                if (inserted != null) Apply(inserted.Value.Bar, "Add Status Item", inserted.Value.Path, stage);
                break;
            }
            case CmEditRow when path != null:
            {
                var copy = (DesignStatusBarData)bar.Clone();
                var stage = new ConstantStage(_editor);
                bool ok = path.Count == 1
                    ? PropertyDialog.Run(_app, PropertySheets.ForStatusRange(copy.Ranges[path[0]]))
                    : PropertyDialog.Run(_app, PropertySheets.ForStatusItem(copy.Ranges[path[0]].Items[path[1]], stage, IdentifiersFor(stage)));
                if (ok) Apply(copy, path.Count == 1 ? "Edit Status Range" : "Edit Status Item", path, stage);
                break;
            }
            case CmDeleteRow when path != null:
                if (path.Count == 1 && bar.Ranges[path[0]].Items.Count > 0
                    && !ConfirmDelete($"the range and its {bar.Ranges[path[0]].Items.Count} items"))
                    return;
                Apply(ResourceRows.DeleteStatusRow(bar, path), "Delete Status Entry", null);
                break;
            case CmUp when path != null:
            case CmDown when path != null:
            {
                var moved = ResourceRows.MoveStatusRow(bar, path, command == CmUp ? -1 : 1);
                if (moved != null) Apply(moved.Value.Bar, "Move Status Entry", moved.Value.Path);
                break;
            }
        }
    }

    private void ExecuteStrings(DesignStringTableData table, ResourceRow row, ushort command)
    {
        var path = row?.Path;
        switch (command)
        {
            case CmAdd:
            {
                var entry = new DesignStringEntry { Key = ResourceRows.UniqueStringKey(table) };
                if (!PropertyDialog.Run(_app, PropertySheets.ForStringEntry(entry))) return;
                if (table.Entries.Any(e => e.Key == entry.Key))
                    throw new DesignEditException($"The key \"{entry.Key}\" is already used in this table.");
                var (copy, newPath) = ResourceRows.InsertString(table, path, entry);
                Apply(copy, "Add String", newPath);
                break;
            }
            case CmEditRow when path != null:
            {
                var entry = table.Entries[path[0]].Clone();
                if (PropertyDialog.Run(_app, PropertySheets.ForStringEntry(entry)))
                    Apply(ResourceRows.ReplaceString(table, path, entry), "Edit String", path);
                break;
            }
            case CmDeleteRow when path != null:
                Apply(ResourceRows.DeleteString(table, path), "Delete String", null);
                break;
            case CmUp when path != null:
            case CmDown when path != null:
            {
                var moved = ResourceRows.MoveString(table, path, command == CmUp ? -1 : 1);
                if (moved != null) Apply(moved.Value.Table, "Move String", moved.Value.Path);
                break;
            }
        }
    }

    private static readonly TPalette DialogPalette = new(
        "\x20\x21\x22\x23\x24\x25\x26\x27\x28\x29\x2A\x2B\x2C\x2D\x2E\x2F" +
        "\x30\x31\x32\x33\x34\x35\x36\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F",
        32);

    public override TPalette GetPalette() => DialogPalette;

    /// <summary>The list of rows; Enter or a double click edits the focused row.</summary>
    private sealed class RowList : TListBox
    {
        public RowList(TRect bounds, TScrollBar vsb) : base(bounds, 1, vsb) { }
    }
}
