using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// One toolbox cell: a live miniature of the control kind, exactly as large as the
/// miniature. The miniature takes no input; a mouse press on the cell starts dragging a
/// new control of this kind (the toolbox has no "chosen tool" state).
/// </summary>
internal sealed class ToolPreviewHost : TGroup
{
    private readonly ToolPressed _onPressed;

    /// <summary>Called with the cell and the mouse-down event that pressed it.</summary>
    public delegate void ToolPressed(ToolPreviewHost host, ref TEvent mouseDown);

    public DesignerTool Tool { get; }

    public ToolPreviewHost(TRect bounds, DesignerTool tool, ToolPressed onPressed)
        : base(bounds)
    {
        Tool = tool;
        _onPressed = onPressed;
        options = Views.ofFirstClick;
        eventMask = Events.evMouseDown;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evMouseDown)
        {
            _onPressed?.Invoke(this, ref ev);
            ClearEvent(ref ev);
        }
    }

    // Pass-through palette: the miniatures resolve through the toolbox window's dialog palette.
    private static readonly TPalette EmptyPalette = new(new byte[] { 0 });
    public override TPalette GetPalette() => EmptyPalette;
}
