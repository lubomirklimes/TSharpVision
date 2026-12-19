using TSharpVision;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// Connects the design window of one dialog to the document: turns design input into
/// <see cref="DocumentEditor"/> operations, keeps the selection, and rebuilds the live
/// views whenever the document changes (edit, undo, redo, reload).
/// </summary>
internal sealed class DesignSurfaceController : IDesignSurfaceInput
{
    private readonly DesignSelectionController _selection = new();
    private readonly Dictionary<string, DesignControlHost> _hosts = new();

    private DocumentEditor _editor;
    private DesignSurfaceWindow _surface;
    private string _dialogId;
    private bool _rebuilding;

    // Drag state: the model is changed directly while dragging and recorded as one
    // undo step on release; Esc restores the state from before the drag.
    private enum DragKind { None, Move, Resize }
    private DragKind _drag;
    private TPoint _dragAnchor;
    private Dictionary<string, DesignRect> _dragStart;
    private string _dragControlId;

    public DesignSurfaceController()
    {
        _selection.OnSelectionChanged = () =>
        {
            ApplySelectionColors();
            UpdateTitle();
            _editor?.Session.BreakUndoGroup();
            SelectionChanged?.Invoke();
        };
    }

    /// <summary>Asks the application to edit the primary selection (property dialog).</summary>
    public Action<string, string> EditControlRequested { get; set; }

    /// <summary>Raised when the selection changed (status line, command states).</summary>
    public event Action SelectionChanged;

    /// <summary>Reports a refused operation to the user.</summary>
    public Action<string> ReportError { get; set; }

    public bool IsOpen => _surface?.owner != null;
    public string DialogId => IsOpen ? _dialogId : null;
    internal DesignSurfaceWindow Surface => _surface;
    internal DesignSelectionController Selection => _selection;
    public string SelectedControlId => _selection.SelectedId;
    public IReadOnlyList<string> SelectedControlIds => _selection.SelectedIds;
    public bool HasSelection => _selection.HasSelection;
    public TPoint Pointer { get; private set; }

    private DesignDialogData Dialog => _editor?.Dialog(_dialogId);

    // ── Lifecycle ─────────────────────────────────────────────────────────

    /// <summary>Shows <paramref name="dialogId"/> in the design window (opening it when needed).</summary>
    public void Open(DocumentEditor editor, string dialogId, TProgram app)
    {
        if (_editor != editor)
        {
            if (_editor != null) _editor.Session.Changed -= OnDocumentChanged;
            _editor = editor;
            _editor.Session.Changed += OnDocumentChanged;
        }

        if (IsOpen && _dialogId == dialogId)
        {
            _surface.Select();
            return;
        }

        _dialogId = dialogId;
        _selection.Clear();
        var dialog = Dialog;
        if (dialog == null || app?.DeskTop == null) return;

        if (!IsOpen)
        {
            var win = new DesignSurfaceWindow(WindowBounds(dialog, app.DeskTop.GetExtent()), WindowTitle(dialog), dialogId, this);
            if (app.ValidView(win) is DesignSurfaceWindow valid)
            {
                app.DeskTop.Insert(valid);
                _surface = valid;
            }
        }
        Rebuild();
        _surface?.Select();
    }

    /// <summary>Closes the design window.</summary>
    public void Close()
    {
        if (IsOpen) _surface.Close();
        _surface = null;
        _hosts.Clear();
        _selection.Clear();
        _dialogId = null;
    }

    /// <summary>Stops following the document (the document was closed).</summary>
    public void Detach()
    {
        Close();
        if (_editor != null) _editor.Session.Changed -= OnDocumentChanged;
        _editor = null;
    }

    private void OnDocumentChanged()
    {
        if (!IsOpen || _drag != DragKind.None) return;
        if (Dialog == null)
        {
            Close();   // the dialog was deleted (or undone away)
            return;
        }
        Rebuild();
    }

    /// <summary>Recreates the live views from the model.</summary>
    public void Rebuild()
    {
        if (!IsOpen || _rebuilding) return;
        var dialog = Dialog;
        if (dialog == null) return;
        _rebuilding = true;
        try
        {
            _surface.Lock();
            foreach (var host in _hosts.Values)
            {
                _surface.Remove(host);
                host.ShutDown();
            }
            _hosts.Clear();

            var origin = _surface.origin;
            var desk = _surface.owner?.GetExtent() ?? new TRect(0, 0, 80, 23);
            var bounds = new TRect(origin.x, origin.y, origin.x + dialog.Bounds.Width, origin.y + dialog.Bounds.Height);
            if (bounds.b.x > desk.b.x || bounds.b.y > desk.b.y)
                bounds = WindowBounds(dialog, desk);
            _surface.SyncBounds(bounds);

            foreach (var ctrl in dialog.Controls)
            {
                var host = new DesignControlHost(ToWindowRect(ctrl.Bounds), ctrl);
                _surface.Insert(host);
                _hosts[ctrl.Id] = host;
            }
            _selection.Prune(dialog);
            ApplySelectionColors();
            UpdateTitle();
            _surface.Unlock();
            _surface.DrawView();
        }
        finally
        {
            _rebuilding = false;
        }
    }

    // ── Placement ─────────────────────────────────────────────────────────

    /// <summary>The editor of the document shown (drag targets compare it to notice a document change).</summary>
    internal DocumentEditor Editor => _editor;

    /// <summary>
    /// Adds a control of <paramref name="tool"/> with its top-left corner at a dialog
    /// position (kept inside the frame) as one undo step and selects it. Returns the new
    /// control's id, or <c>null</c> when nothing was added.
    /// </summary>
    public string PlaceControl(DesignerTool tool, TPoint pos)
    {
        var dialog = Dialog;
        if (dialog == null) return null;
        var ctrl = DesignControlFactory.Create(tool, pos, dialog);
        bool added = false;
        Run(() =>
        {
            _editor.AddControl(_dialogId, ctrl);
            added = true;
        });
        if (!added) return null;
        _selection.Select(ctrl.Id);
        return ctrl.Id;
    }

    /// <summary>Places a control of the tool at the first free spot (keyboard Add menu).</summary>
    public bool PlaceAtFreeSpot(DesignerTool tool)
    {
        var dialog = Dialog;
        if (dialog == null) return false;
        var size = DesignControlFactory.DefaultSize(tool);
        var pos = new TPoint(1, 1);
        for (int y = 1; y + size.y <= dialog.Height - 1; y++)
        {
            bool found = false;
            for (int x = 1; x + size.x <= dialog.Width - 1; x++)
            {
                var r = new DesignRect(x, y, x + size.x, y + size.y);
                if (!dialog.Controls.Any(c => Overlaps(c.Bounds, r))) { pos = new TPoint(x, y); found = true; break; }
            }
            if (found) break;
        }
        return PlaceControl(tool, pos) != null;
    }

    private static bool Overlaps(DesignRect a, DesignRect b)
        => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    // ── Selection ─────────────────────────────────────────────────────────

    public DragHitKind HitTest(TPoint pos, out string hitControlId)
    {
        hitControlId = null;
        var dialog = Dialog;
        if (dialog == null) return DragHitKind.None;
        // The last control is drawn on top, so it is hit first.
        for (int i = dialog.Controls.Count - 1; i >= 0; i--)
        {
            var b = dialog.Controls[i].Bounds;
            if (pos.x < b.Left || pos.x >= b.Right || pos.y < b.Top || pos.y >= b.Bottom) continue;
            hitControlId = dialog.Controls[i].Id;
            return pos.x == b.Right - 1 && pos.y == b.Bottom - 1 ? DragHitKind.ResizeCorner : DragHitKind.Body;
        }
        return DragHitKind.None;
    }

    public void SelectOnly(string controlId) => _selection.Select(controlId);
    public void ToggleSelection(string controlId) => _selection.Toggle(controlId);
    public void ClearSelection() => _selection.Clear();
    public bool IsSelected(string controlId) => _selection.IsSelected(controlId);
    public void CycleSelection(bool forward) => _selection.SelectNext(Dialog, forward);

    public void SelectAll()
    {
        var dialog = Dialog;
        if (dialog != null) _selection.SetAll(dialog.Controls.Select(c => c.Id));
    }

    public void SelectInRect(TPoint a, TPoint b, bool add)
    {
        var dialog = Dialog;
        if (dialog == null) return;
        int l = Math.Min(a.x, b.x), r = Math.Max(a.x, b.x) + 1, t = Math.Min(a.y, b.y), btm = Math.Max(a.y, b.y) + 1;
        var inside = dialog.Controls
            .Where(c => c.Bounds.Left >= l && c.Bounds.Right <= r && c.Bounds.Top >= t && c.Bounds.Bottom <= btm)
            .Select(c => c.Id);
        _selection.SetAll(add ? _selection.SelectedIds.Concat(inside) : inside);
    }

    // ── Keyboard editing ──────────────────────────────────────────────────

    public void MoveSelected(int dx, int dy)
    {
        if (!_selection.HasSelection) return;
        var ids = _selection.SelectedIds.ToList();
        Run(() => _editor.MoveControls(_dialogId, ids, dx, dy, "nudge:" + string.Join(",", ids)));
    }

    public void ResizeSelected(int dw, int dh)
    {
        string id = _selection.SelectedId;
        if (id == null) return;
        Run(() => _editor.ResizeControl(_dialogId, id, dw, dh, "size:" + id));
    }

    public void DeleteSelected()
    {
        if (!_selection.HasSelection) return;
        var ids = _selection.SelectedIds.ToList();
        Run(() => _editor.DeleteControls(_dialogId, ids));
        _selection.Clear();
    }

    public void DuplicateSelected()
    {
        if (!_selection.HasSelection) return;
        var ids = _selection.SelectedIds.ToList();
        List<string> copies = null;
        Run(() => copies = _editor.DuplicateControls(_dialogId, ids));
        if (copies != null) _selection.SetAll(copies);
    }

    public void EditSelected()
    {
        if (_selection.SelectedId != null)
            EditControlRequested?.Invoke(_dialogId, _selection.SelectedId);
    }

    // ── Mouse drag ────────────────────────────────────────────────────────

    public void BeginMove(TPoint anchor)
    {
        var dialog = Dialog;
        if (dialog == null || !_selection.HasSelection) return;
        _drag = DragKind.Move;
        _dragAnchor = anchor;
        _dragStart = _selection.SelectedIds.Select(dialog.FindControl).Where(c => c != null)
                                .ToDictionary(c => c.Id, c => c.Bounds.Clone());
        _editor.Session.BeginEdit("MoveControls", "Move");
    }

    public void BeginResize(string controlId, TPoint anchor)
    {
        var ctrl = Dialog?.FindControl(controlId);
        if (ctrl == null) return;
        _selection.Select(controlId);
        _drag = DragKind.Resize;
        _dragAnchor = anchor;
        _dragControlId = controlId;
        _dragStart = new Dictionary<string, DesignRect> { [controlId] = ctrl.Bounds.Clone() };
        _editor.Session.BeginEdit("ResizeControl", "Resize");
    }

    public void UpdateDrag(TPoint current)
    {
        var dialog = Dialog;
        if (_drag == DragKind.None || dialog == null) return;
        int dx = current.x - _dragAnchor.x, dy = current.y - _dragAnchor.y;
        foreach (var (id, start) in _dragStart)
        {
            var ctrl = dialog.FindControl(id);
            if (ctrl == null) continue;
            ctrl.Bounds = _drag == DragKind.Move
                ? Geometry.Moved(start, dx, dy, dialog.Width, dialog.Height)
                : Geometry.Resized(start, dx, dy, dialog.Width, dialog.Height);
            if (_hosts.TryGetValue(id, out var host))
            {
                _surface.Remove(host);
                host.ShutDown();
                var fresh = new DesignControlHost(ToWindowRect(ctrl.Bounds), ctrl);
                _surface.Insert(fresh);
                _hosts[id] = fresh;
            }
        }
        Pointer = current;
        ApplySelectionColors();
        UpdateTitle();
    }

    public void CommitDrag()
    {
        if (_drag == DragKind.None) return;
        _drag = DragKind.None;
        _dragStart = null;
        _editor.Session.EndEdit();
        Rebuild();
    }

    public void CancelDrag()
    {
        if (_drag == DragKind.None) return;
        _drag = DragKind.None;
        _dragStart = null;
        _editor.Session.CancelEdit();
        Rebuild();
    }

    public void SurfaceResized(int width, int height)
    {
        if (_rebuilding || Dialog == null) return;
        Run(() => _editor.ResizeDialog(_dialogId, width, height, "dlgsize:" + _dialogId));
    }

    public void PointerAt(TPoint pos)
    {
        Pointer = pos;
        UpdateTitle();
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (DesignEditException ex)
        {
            ReportError?.Invoke(ex.Message);
        }
    }

    private void ApplySelectionColors()
    {
        string primary = _selection.SelectedId;
        foreach (var (id, host) in _hosts)
            host.SetSelected(_selection.IsSelected(id), id == primary);
    }

    private void UpdateTitle()
    {
        if (!IsOpen) return;
        var dialog = Dialog;
        if (dialog == null) return;
        string title = WindowTitle(dialog);
        var ctrl = dialog.FindControl(_selection.SelectedId);
        if (ctrl != null)
        {
            var b = ctrl.Bounds;
            string name = string.IsNullOrEmpty(ctrl.Name) ? DocumentEditor.DisplayName(ctrl.ControlType) : ctrl.Name;
            title += $" [{name} X:{b.Left} Y:{b.Top} W:{b.Width} H:{b.Height}]";
            if (_selection.SelectedIds.Count > 1) title += $" +{_selection.SelectedIds.Count - 1}";
        }
        else
        {
            title += $" X:{Pointer.x} Y:{Pointer.y}";
        }
        if (_surface.title != title)
        {
            _surface.title = title;
            _surface.frame?.DrawView();
        }
    }

    private static string WindowTitle(DesignDialogData dialog)
        => string.IsNullOrEmpty(dialog.Title) ? dialog.Key : $"{dialog.Title} ({dialog.Key})";

    /// <summary>Control bounds are window-local already (the frame is part of the dialog's coordinates).</summary>
    internal static TRect ToWindowRect(DesignRect r) => new(r.Left, r.Top, r.Right, r.Bottom);

    /// <summary>
    /// The dialog's size (shrunk only to the desktop), at the design position of the workspace
    /// layout: right of the toolbox and above the explorer. Only the window is placed; the
    /// dialog's bounds in the model are not changed.
    /// </summary>
    internal static TRect WindowBounds(DesignDialogData dialog, TRect desktop)
    {
        int deskW = desktop.b.x - desktop.a.x, deskH = desktop.b.y - desktop.a.y;
        int w = Math.Min(Math.Max(dialog.Bounds.Width, Geometry.MinDialogWidth), deskW);
        int h = Math.Min(Math.Max(dialog.Bounds.Height, Geometry.MinDialogHeight), deskH);
        var origin = Workspace.WorkspaceLayout.For(desktop).DesignOrigin(w, h);
        return new TRect(origin.x, origin.y, origin.x + w, origin.y + h);
    }
}
