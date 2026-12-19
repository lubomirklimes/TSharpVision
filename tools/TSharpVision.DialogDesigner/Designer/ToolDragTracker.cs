using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>How picking up and placing a toolbox control ended.</summary>
internal enum ToolDropResult
{
    /// <summary>The control was added to the dialog (one undo step) and selected.</summary>
    Placed,

    /// <summary>Esc or the right mouse button cancelled it.</summary>
    Cancelled,

    /// <summary>The placing click was outside the dialog's client area (or over another window).</summary>
    Outside,

    /// <summary>The design window was closed, or shows another dialog or document, meanwhile.</summary>
    TargetChanged,

    /// <summary>A command arrived meanwhile; it is handed back to the application.</summary>
    Interrupted,

    /// <summary>The model refused the new control (nothing changed).</summary>
    Refused,
}

/// <summary>
/// Places a new control from the toolbox:
/// click a toolbox cell to pick the control up, move the mouse freely (no button held)
/// with a preview of the control attached to the pointer, and click in the dialog to put
/// it down.
/// <para>
/// The tracker runs the classic Turbo Vision tracking loop: after the mouse-down that
/// picked the control it reads every following event itself through
/// <see cref="TView.GetEvent"/> (the program's event queue, so Console, Terminal and SDL
/// input behave the same) until the placing click. While the loop runs it owns the mouse:
/// moves arrive here wherever the pointer is, across window borders, and no other view
/// sees them. The preview (<see cref="ToolDragGhost"/>) shows the real control over the
/// dialog and a hatched outline elsewhere.
/// </para>
/// <para>
/// A left click in the client area of the design window creates the control with its
/// top-left corner under the pointer (minus where the cell was picked), as one undo
/// step, and selects it. Esc, a right click, a left click anywhere else, a closed or
/// changed design window, or an arriving command end it without touching the document;
/// the click that ended it is consumed (<see cref="LastClick"/> tells the application
/// where it was, so a click on another toolbox cell can pick that control instead).
/// </para>
/// </summary>
internal sealed class ToolDragTracker
{
    private readonly DesignSurfaceController _surface;

    public ToolDragTracker(DesignSurfaceController surface) => _surface = surface;

    /// <summary>The control being carried, or <c>null</c> when nothing is picked up.</summary>
    public DesignerTool? ActiveTool { get; private set; }

    /// <summary>True while the pointer is over a place where a click would put the control down.</summary>
    public bool OverTarget { get; private set; }

    /// <summary>How the last pick ended.</summary>
    public ToolDropResult? LastResult { get; private set; }

    /// <summary>The left click that ended the last pick (placed it or clicked elsewhere), if any.</summary>
    public TEvent? LastClick { get; private set; }

    /// <summary>The preview that follows the pointer while a control is carried (tests).</summary>
    internal ToolDragGhost Ghost { get; private set; }

    /// <summary>
    /// Carries the control picked with <paramref name="mouseDown"/> on <paramref name="source"/>
    /// (a toolbox cell) until it is placed or cancelled, and returns how it ended.
    /// </summary>
    public ToolDropResult Track(DesignerTool tool, TEvent mouseDown, TView source, TGroup desktop)
    {
        LastClick = null;
        if (ActiveTool != null || source?.owner == null || desktop == null)
            return Finish(ToolDropResult.Cancelled);

        var targetWindow = _surface.Surface;
        string dialogId = _surface.DialogId;
        var editor = _surface.Editor;
        if (targetWindow == null || dialogId == null)
            return Finish(ToolDropResult.TargetChanged);

        var size = DesignControlFactory.DefaultSize(tool);
        var grabLocal = source.MakeLocal(mouseDown.mouse.where);
        var grab = new TPoint(Math.Clamp(grabLocal.x, 0, size.x - 1), Math.Clamp(grabLocal.y, 0, size.y - 1));

        ActiveTool = tool;
        var ghost = new ToolDragGhost(tool, size);
        Ghost = ghost;
        try
        {
            var start = desktop.MakeLocal(mouseDown.mouse.where);
            ghost.MoveTo(start.x - grab.x, start.y - grab.y);
            desktop.Insert(ghost);
            Follow(mouseDown.mouse.where);

            while (true)
            {
                TEvent e = default;
                source.GetEvent(ref e);

                if (!TargetUnchanged())
                    return Finish(ToolDropResult.TargetChanged);

                switch (e.What)
                {
                    case Events.evMouseMove:
                    case Events.evMouseAuto:
                        Follow(e.mouse.where);
                        break;

                    case Events.evMouseUp:
                        // The release of the picking click (or of any button): the control
                        // stays attached to the pointer until the next click.
                        Follow(e.mouse.where);
                        break;

                    case Events.evMouseDown:
                    {
                        if ((e.mouse.buttons & Events.mbLeftButton) == 0)
                            return Finish(ToolDropResult.Cancelled);   // right click
                        LastClick = e;
                        Follow(e.mouse.where);
                        if (!OverTarget) return Finish(ToolDropResult.Outside);
                        var at = targetWindow.MakeLocal(e.mouse.where);
                        RemoveGhost(desktop);
                        string id = _surface.PlaceControl(tool, new TPoint(at.x - grab.x, at.y - grab.y));
                        if (id == null) return Finish(ToolDropResult.Refused);
                        if (targetWindow.owner != null) targetWindow.Select();
                        return Finish(ToolDropResult.Placed);
                    }

                    case Events.evKeyDown:
                        if (e.keyDown.keyCode == Keys.kbEsc)
                            return Finish(ToolDropResult.Cancelled);
                        break;   // other keys do nothing while a control is carried

                    case Events.evCommand:
                        // A command (a native close request, a posted command) is not ours:
                        // drop the control and hand the command back to the application.
                        source.PutEvent(ref e);
                        return Finish(ToolDropResult.Interrupted);
                }
            }
        }
        finally
        {
            RemoveGhost(desktop);
            ActiveTool = null;
            OverTarget = false;
        }

        bool TargetUnchanged()
            => _surface.Surface == targetWindow && targetWindow.owner != null
               && _surface.DialogId == dialogId && _surface.Editor == editor;

        void Follow(TPoint where)
        {
            var p = desktop.MakeLocal(where);
            if (ghost.origin.x != p.x - grab.x || ghost.origin.y != p.y - grab.y)
                ghost.MoveTo(p.x - grab.x, p.y - grab.y);

            bool over = TopWindowAt(desktop, where, ghost) == targetWindow
                        && targetWindow.IsClientPoint(targetWindow.MakeLocal(where));
            if (over)
            {
                var at = targetWindow.MakeLocal(where);
                _surface.PointerAt(new TPoint(at.x - grab.x, at.y - grab.y));
            }
            if (over != OverTarget)
            {
                OverTarget = over;
                ghost.SetDroppable(over);
            }
        }
    }

    private ToolDropResult Finish(ToolDropResult result)
    {
        LastResult = result;
        return result;
    }

    private void RemoveGhost(TGroup desktop)
    {
        var ghost = Ghost;
        if (ghost == null) return;
        Ghost = null;
        if (ghost.owner == desktop) desktop.Remove(ghost);
        ghost.ShutDown();
    }

    /// <summary>The frontmost visible desktop window under a global point, ignoring <paramref name="skip"/>.</summary>
    internal static TView TopWindowAt(TGroup desktop, TPoint where, TView skip)
    {
        for (var v = desktop.First(); v != null; v = v.NextView())
        {
            if (v == skip || (v.state & Views.sfVisible) == 0) continue;
            if (v.MouseInView(where)) return v;
        }
        return null;
    }
}

/// <summary>
/// The control that follows the pointer while it is carried from the toolbox: the live
/// miniature at the control's default size where a click would place it, a hatched
/// outline of the same size elsewhere. It never takes input.
/// </summary>
internal sealed class ToolDragGhost : TGroup
{
    private bool _droppable;

    public DesignerTool Tool { get; }

    public bool Droppable => _droppable;

    public ToolDragGhost(DesignerTool tool, TPoint size) : base(new TRect(0, 0, size.x, size.y))
    {
        Tool = tool;
        options = 0;
        eventMask = 0;
        var view = ToolMiniature.Create(tool, size);
        if (view != null) Insert(view);
    }

    public void SetDroppable(bool droppable)
    {
        if (_droppable == droppable) return;
        _droppable = droppable;
        DrawView();
    }

    public override void Draw()
    {
        if (_droppable)
        {
            base.Draw();
            return;
        }
        ushort color = GetColor(2);
        for (int y = 0; y < size.y; y++)
        {
            var b = new TDrawBuffer();
            b.moveChar(0, '░', color, size.x);
            WriteLine(0, y, size.x, 1, b);
        }
    }

    public override void HandleEvent(ref TEvent ev)
    {
    }

    private static readonly TPalette DialogPalette = new(
        "\x20\x21\x22\x23\x24\x25\x26\x27\x28\x29\x2A\x2B\x2C\x2D\x2E\x2F" +
        "\x30\x31\x32\x33\x34\x35\x36\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F",
        32);

    public override TPalette GetPalette() => DialogPalette;
}
