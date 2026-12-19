using TSharpVision;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>Opens, positions and remembers the single toolbox window.</summary>
internal sealed class ToolPaletteController
{
    private ToolPaletteWindow _palette;

    public bool IsOpen => _palette?.owner != null;

    internal ToolPaletteWindow Palette => IsOpen ? _palette : null;

    /// <summary>Called when the mouse button goes down on a toolbox cell (start of a drag).</summary>
    public Action<DesignerTool, TEvent, TView> DragRequested { get; set; }

    /// <summary>Opens the toolbox at the left of the desktop (<see cref="Workspace.WorkspaceLayout"/>), or brings it to the front.</summary>
    public void Open(TProgram app, bool focus = true)
    {
        if (IsOpen)
        {
            if (focus) _palette.Select();
            return;
        }
        if (app?.DeskTop == null) return;
        var win = new ToolPaletteWindow
        {
            DragRequested = (t, ev, source) => DragRequested?.Invoke(t, ev, source),
        };
        if (app.ValidView(win) is not ToolPaletteWindow valid) return;
        var origin = Workspace.WorkspaceLayout.For(app.DeskTop.GetExtent()).ToolboxOrigin;
        valid.MoveTo(origin.x, origin.y);
        var previous = app.DeskTop.current;
        app.DeskTop.Insert(valid);
        _palette = valid;
        if (!focus && previous != null && previous.owner != null) previous.Select();
    }

    public void Close()
    {
        if (IsOpen) _palette.Close();
        _palette = null;
    }
}
