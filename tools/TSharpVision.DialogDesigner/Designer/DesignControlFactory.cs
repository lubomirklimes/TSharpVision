using TSharpVision;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>Creates new controls with sensible defaults for a toolbox tool.</summary>
internal static class DesignControlFactory
{
    /// <summary>Default size (width, height) of a new control.</summary>
    public static TPoint DefaultSize(DesignerTool tool) => tool.ControlType switch
    {
        DesignControlType.Label           => new TPoint(12, 1),
        DesignControlType.InputLine       => new TPoint(20, 1),
        DesignControlType.InputLongint    => new TPoint(12, 1),
        DesignControlType.Memo            => new TPoint(20, 4),
        DesignControlType.StaticText      => new TPoint(14, 1),
        DesignControlType.Button          => new TPoint(10, 2),
        DesignControlType.ListBox         => new TPoint(20, 5),
        DesignControlType.CheckBoxes      => new TPoint(20, 2),
        DesignControlType.MultiCheckBoxes => new TPoint(20, 2),
        DesignControlType.RadioButtons    => new TPoint(20, 2),
        DesignControlType.ScrollBar       => tool.Orientation == DesignScrollBarOrientation.Horizontal
                                                 ? new TPoint(15, 1) : new TPoint(1, 5),
        _                                 => new TPoint(10, 1),
    };

    /// <summary>
    /// A new control for <paramref name="tool"/> with its top-left corner at
    /// <paramref name="pos"/> (kept inside the dialog frame) and a unique name.
    /// </summary>
    public static DesignControlData Create(DesignerTool tool, TPoint pos, DesignDialogData dialog)
    {
        DesignControlData ctrl = tool.ControlType switch
        {
            DesignControlType.Label           => new DesignLabelData { Text = "~L~abel" },
            DesignControlType.InputLine       => new DesignInputLineData(),
            DesignControlType.InputLongint    => new DesignInputLongData { Min = 0, Max = 100 },
            DesignControlType.Memo            => new DesignMemoData(),
            DesignControlType.StaticText      => new DesignStaticTextData { Text = "Static text" },
            DesignControlType.Button          => new DesignButtonData { Text = "O~K~", Command = "cmOK" },
            DesignControlType.ListBox         => new DesignListBoxData { Items = new List<string> { "Item 1", "Item 2" } },
            DesignControlType.CheckBoxes      => new DesignCheckBoxesData { Items = new List<string> { "Option ~1~", "Option ~2~" } },
            DesignControlType.MultiCheckBoxes => new DesignMultiCheckBoxesData { Items = new List<string> { "Option ~1~", "Option ~2~" }, States = " +-" },
            DesignControlType.RadioButtons    => new DesignRadioButtonsData { Items = new List<string> { "Choice ~1~", "Choice ~2~" } },
            DesignControlType.ScrollBar       => new DesignScrollBarData { MinValue = 0, MaxValue = 100 },
            _ => throw new ArgumentException($"Unsupported control type: {tool.ControlType}"),
        };

        var size = DefaultSize(tool);
        ctrl.Bounds = Geometry.Clamped(new DesignRect(pos.x, pos.y, pos.x + size.x, pos.y + size.y),
                                       dialog.Width, dialog.Height);
        ctrl.Name = DocumentEditor.UniqueControlName(dialog, NamePrefix(tool));
        ctrl.TabOrder = dialog.Controls.Count;
        return ctrl;
    }

    private static string NamePrefix(DesignerTool tool) => tool.ControlType switch
    {
        DesignControlType.ScrollBar => tool.Orientation == DesignScrollBarOrientation.Horizontal ? "HScrollBar" : "VScrollBar",
        _ => tool.ControlType.ToString(),
    };
}
