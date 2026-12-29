using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// The window that shows the dialog being designed, with its controls as live views.
/// The window has the dialog's size and coordinates, frame included; resizing it resizes
/// the dialog. All keyboard and mouse input inside it is design input.
/// </summary>
/// <remarks>
/// Keys: arrows move the selection (Ctrl: 4 columns), Shift+arrows resize, Tab and
/// Shift+Tab select the next/previous control, Del deletes, Enter edits, Ins duplicates.
/// New controls are dragged in from the toolbox (<see cref="ToolDragTracker"/>). Mouse: click selects, Shift+click adds or removes,
/// dragging empty space selects a rectangle, dragging a control moves the selection,
/// dragging its lower-right cell resizes it, Ctrl+click duplicates, a right click or a
/// double click edits. Esc during a drag restores the state before the drag.
/// </remarks>
internal sealed class DesignSurfaceWindow : TWindow
{
    private readonly IDesignSurfaceInput _input;
    private bool _syncingBounds;

    public string DialogId { get; }

    public DesignSurfaceWindow(TRect bounds, string title, string dialogId, IDesignSurfaceInput input)
        : base(bounds, title, Views.wnNoNumber)
    {
        DialogId = dialogId;
        _input = input;
        flags = (byte)(Views.wfMove | Views.wfGrow | Views.wfClose);
        growMode = 0;
        // The click that activates the window is design input too (select, drag).
        options |= Views.ofFirstClick;
    }

    // The dialog palette (32 entries, gray dialog) plus the three selection colors used
    // by DesignControlHost: plain text, emphasis and shortcut on blue.
    private static readonly TPalette SurfacePalette = new(
        "\x20\x21\x22\x23\x24\x25\x26\x27\x28\x29\x2A\x2B\x2C\x2D\x2E\x2F" +
        "\x30\x31\x32\x33\x34\x35\x36\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F" +
        "\x08\x09\x0D",
        35);

    public override TPalette GetPalette() => SurfacePalette;

    /// <summary>Sets the window bounds from the model without reporting a user resize.</summary>
    public void SyncBounds(TRect bounds)
    {
        _syncingBounds = true;
        try { Locate(bounds); }
        finally { _syncingBounds = false; }
    }

    public override void ChangeBounds(TRect bounds)
    {
        var old = size;
        base.ChangeBounds(bounds);
        if (!_syncingBounds && (size.x != old.x || size.y != old.y))
            _input?.SurfaceResized(size.x, size.y);
    }

    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min.x = Editing.Geometry.MinDialogWidth;
        min.y = Editing.Geometry.MinDialogHeight;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (_input != null && (GetState(Views.sfSelected) || ev.What == Events.evMouseDown))
        {
            if (ev.What == Events.evKeyDown && HandleKey(ev))
            {
                ClearEvent(ref ev);
                return;
            }
            if (ev.What == Events.evMouseDown && HandleMouse(ref ev))
            {
                ClearEvent(ref ev);
                return;
            }
            if (ev.What == Events.evMouseMove)
            {
                var local = MakeLocal(ev.mouse.where);
                if (InClient(local)) _input.PointerAt(ToDialog(local));
            }
        }
        base.HandleEvent(ref ev);
    }

    private bool HandleKey(TEvent ev)
    {
        uint ks = ev.keyDown.controlKeyState;
        bool shift = (ks & Keys.kbShift) != 0;
        bool ctrl = (ks & Keys.kbCtrlShift) != 0;
        int step = ctrl ? 4 : 1;

        switch (ev.keyDown.keyCode)
        {
            case Keys.kbLeft:  Nudge(-step, 0, shift); return true;
            case Keys.kbRight: Nudge(step, 0, shift);  return true;
            case Keys.kbUp:    Nudge(0, -1, shift);    return true;
            case Keys.kbDown:  Nudge(0, 1, shift);     return true;
            case Keys.kbCtrlLeft:  Nudge(-4, 0, false); return true;
            case Keys.kbCtrlRight: Nudge(4, 0, false);  return true;
            case Keys.kbDel:   _input.DeleteSelected(); return true;
            case Keys.kbIns:   _input.DuplicateSelected(); return true;
            case Keys.kbEnter: _input.EditSelected(); return true;
            case Keys.kbTab:   _input.CycleSelection(true); return true;
            case Keys.kbShiftTab: _input.CycleSelection(false); return true;
        }
        return false;
    }

    private void Nudge(int dx, int dy, bool resize)
    {
        if (resize) _input.ResizeSelected(dx, dy);
        else _input.MoveSelected(dx, dy);
    }

    private bool InClient(TPoint local)
        => local.x >= 1 && local.x <= size.x - 2 && local.y >= 1 && local.y <= size.y - 2;

    /// <summary>True for a window-local point inside the frame, where controls can be placed.</summary>
    internal bool IsClientPoint(TPoint local) => InClient(local);

    // Control coordinates are window-local, frame included, as in the compiled dialog.
    private static TPoint ToDialog(TPoint local) => local;

    private bool HandleMouse(ref TEvent ev)
    {
        TPoint local = MakeLocal(ev.mouse.where);
        if (!InClient(local)) return false;   // frame: move, resize, close as usual

        if (!GetState(Views.sfSelected)) Select();
        var pos = ToDialog(local);
        uint ks = ev.mouse.controlKeyState;
        bool shift = (ks & Keys.kbShift) != 0;
        bool ctrl = (ks & Keys.kbCtrlShift) != 0;
        bool right = (ev.mouse.buttons & Events.mbRightButton) != 0;

        var hit = _input.HitTest(pos, out string id);

        if (right || ev.mouse.doubleClick)
        {
            if (id != null)
            {
                _input.SelectOnly(id);
                _input.EditSelected();
            }
            return true;
        }

        if (hit == DragHitKind.None)
        {
            if (!shift) _input.ClearSelection();
            TrackRubberBand(pos, shift);
            return true;
        }

        if (shift)
        {
            _input.ToggleSelection(id);
            return true;
        }

        if (!_input.IsSelected(id)) _input.SelectOnly(id);

        if (ctrl)
        {
            _input.DuplicateSelected();
            return true;
        }

        if (hit == DragHitKind.ResizeCorner)
            _input.BeginResize(id, pos);
        else
            _input.BeginMove(pos);
        TrackDrag(pos);
        return true;
    }

    private const ushort Tracked = (ushort)(Events.evMouseMove | Events.evMouseAuto | Events.evKeyDown);

    /// <summary>Follows the mouse until the button is released (commit) or Esc is pressed (cancel).</summary>
    private void TrackDrag(TPoint start)
    {
        TPoint last = start;
        while (true)
        {
            TEvent e = default;
            if (!MouseEvent(ref e, Tracked)) // keeps a screen resize for the program
            {
                _input.CommitDrag();
                return;
            }
            if (e.What == Events.evKeyDown && e.keyDown.keyCode == Keys.kbEsc)
            {
                _input.CancelDrag();
                return;
            }
            if ((e.What & (Events.evMouseMove | Events.evMouseAuto)) != 0)
            {
                var p = ClampToClient(MakeLocal(e.mouse.where));
                if (p.x != last.x || p.y != last.y)
                {
                    last = p;
                    _input.UpdateDrag(p);
                }
            }
        }
    }

    private void TrackRubberBand(TPoint start, bool add)
    {
        TPoint last = start;
        while (true)
        {
            TEvent e = default;
            if (!MouseEvent(ref e, Tracked))
            {
                if (last.x != start.x || last.y != start.y)
                    _input.SelectInRect(start, last, add);
                return;
            }
            if (e.What == Events.evKeyDown && e.keyDown.keyCode == Keys.kbEsc)
                return;
            if ((e.What & (Events.evMouseMove | Events.evMouseAuto)) != 0)
            {
                last = ClampToClient(MakeLocal(e.mouse.where));
                _input.PointerAt(last);
            }
        }
    }

    private TPoint ClampToClient(TPoint local)
        => new(Math.Max(1, Math.Min(size.x - 2, local.x)), Math.Max(1, Math.Min(size.y - 2, local.y)));
}
