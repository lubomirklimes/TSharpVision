using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// The floating toolbox: live miniatures of every control kind in the two-column grid
/// of the toolbox layout (see <see cref="ToolboxLayout"/>).
/// <para>
/// Press the mouse button on a miniature and drag it into the dialog: the control is
/// placed where the button is released. A double click places the control at the first
/// free spot of the dialog. Nothing stays chosen in the toolbox.
/// </para>
/// </summary>
internal sealed class ToolPaletteWindow : TWindow
{
    public static readonly TRect PaletteBounds = new(0, 0, ToolboxLayout.WindowSize.x, ToolboxLayout.WindowSize.y);

    private readonly List<ToolPreviewHost> _hosts = new();

    /// <summary>
    /// Called when the mouse button goes down on a miniature: the handler picks the control
    /// up and carries it until the placing click (the event is the mouse-down; its position
    /// is global).
    /// </summary>
    public Action<DesignerTool, TEvent, TView> DragRequested { get; set; }

    public ToolPaletteWindow() : base(PaletteBounds, "Tools", Views.wnNoNumber)
    {
        // No close box, so the title has room (Ctrl+F6 shows it,
        // Alt+F3 closes it).
        flags = Views.wfMove;
        // The click that activates the toolbox already picks the control.
        options |= Views.ofFirstClick;
        foreach (var cell in ToolboxLayout.Cells)
        {
            var host = new ToolPreviewHost(cell.Bounds, cell.Tool, OnPressed);
            var preview = ToolMiniature.Create(cell.Tool, cell.Bounds.b - cell.Bounds.a);
            if (preview != null) host.Insert(preview);
            _hosts.Add(host);
            Insert(host);
        }
    }

    internal IReadOnlyList<ToolPreviewHost> Hosts => _hosts;

    // The toolbox is narrower than a standard window's minimum size.
    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min = ToolboxLayout.WindowSize;
    }

    private void OnPressed(ToolPreviewHost host, ref TEvent ev)
    {
        // A press picks the control up; the application carries it until the next click.
        if ((ev.mouse.buttons & Events.mbLeftButton) == 0) return;
        DragRequested?.Invoke(host.Tool, ev, host);
    }

    private static readonly TPalette DialogPalette = new(
        "\x20\x21\x22\x23\x24\x25\x26\x27\x28\x29\x2A\x2B\x2C\x2D\x2E\x2F" +
        "\x30\x31\x32\x33\x34\x35\x36\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F",
        32);

    public override TPalette GetPalette() => DialogPalette;
}

/// <summary>The small live control drawn in a toolbox cell (and under the mouse while dragging).</summary>
internal static class ToolMiniature
{
    /// <summary>A view of <paramref name="size"/> at (0, 0) showing a miniature of the tool.</summary>
    public static TView Create(DesignerTool tool, TPoint size)
    {
        int w = Math.Max(size.x, 1), h = Math.Max(size.y, 1);
        var r = new TRect(0, 0, w, h);
        switch (tool.ControlType)
        {
            case DesignControlType.InputLine:    return Input(r, "ABC");
            case DesignControlType.InputLongint: return Input(r, "123");
            case DesignControlType.StaticText:   return new TStaticText(r, "Text");
            case DesignControlType.Label:
                // A label draws its text from column 1; shift it left by one so the text
                // starts in the first column of the cell like the other miniatures.
                return new TLabel(new TRect(-1, 0, w, 1), "~L~abel", null);
            case DesignControlType.Button:       return new TButton(r, "O~K~", Views.cmOK, 0);
            case DesignControlType.CheckBoxes:   return new TCheckBoxes(r, new TSItem("", null)) { value = 1 };
            case DesignControlType.RadioButtons: return new TRadioButtons(r, new TSItem("", null));
            case DesignControlType.MultiCheckBoxes:
                return new TMultiCheckBoxes(r, new TSItem("", null), 3, 0x0203, " +-") { value = 1 };
            case DesignControlType.ListBox:
            {
                var lb = new TListBox(r, 1, null);
                var items = new TStringCollection();
                items.Insert("One");
                items.Insert("Two");
                items.Insert("Six");
                lb.NewList(items);
                return lb;
            }
            case DesignControlType.Memo:
            {
                const string text = " Memo";
                var memo = new TMemo(r, null, null, null, 16);
                var data = new TMemoData(16) { length = (uint)text.Length };
                text.CopyTo(0, data.buffer, 0, text.Length);
                memo.SetData(data);
                return memo;
            }
            case DesignControlType.ScrollBar:
            {
                var sb = new TScrollBar(r);
                sb.SetParams(tool.Orientation == DesignScrollBarOrientation.Horizontal ? 0 : 3, 0, 10, 1, 1);
                return sb;
            }
            default:
                return null;
        }
    }

    private static TView Input(TRect r, string text)
    {
        var il = new TInputLine(r, 16);
        il.SetData(text);
        return il;
    }
}
