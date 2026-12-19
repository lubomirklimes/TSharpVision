using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>A toolbox tool: a control kind (and, for scroll bars, an orientation).</summary>
internal readonly record struct DesignerTool
{
    public DesignControlType ControlType { get; init; }

    /// <summary>Name shown in menus and the status line.</summary>
    public string Label { get; init; }

    /// <summary>Scroll bar orientation; <c>null</c> for other controls.</summary>
    public DesignScrollBarOrientation? Orientation { get; init; }
}

/// <summary>All tools, in toolbox order (two columns, left then right in each row).</summary>
internal static class DesignerTools
{
    public static readonly IReadOnlyList<DesignerTool> All = new[]
    {
        new DesignerTool { ControlType = DesignControlType.InputLine,       Label = "Input line" },
        new DesignerTool { ControlType = DesignControlType.StaticText,      Label = "Static text" },
        new DesignerTool { ControlType = DesignControlType.InputLongint,    Label = "Input longint" },
        new DesignerTool { ControlType = DesignControlType.Button,          Label = "Button" },
        new DesignerTool { ControlType = DesignControlType.CheckBoxes,      Label = "Check boxes" },
        new DesignerTool { ControlType = DesignControlType.ListBox,         Label = "List box" },
        new DesignerTool { ControlType = DesignControlType.RadioButtons,    Label = "Radio buttons" },
        new DesignerTool { ControlType = DesignControlType.ScrollBar,       Label = "V. Scrollbar", Orientation = DesignScrollBarOrientation.Vertical },
        new DesignerTool { ControlType = DesignControlType.Memo,            Label = "Memo" },
        new DesignerTool { ControlType = DesignControlType.ScrollBar,       Label = "H. Scrollbar", Orientation = DesignScrollBarOrientation.Horizontal },
        new DesignerTool { ControlType = DesignControlType.Label,           Label = "Label" },
        new DesignerTool { ControlType = DesignControlType.MultiCheckBoxes, Label = "Multi-state check boxes" },
    };

    public static DesignerTool Find(DesignControlType type, DesignScrollBarOrientation? orientation = null)
        => All.First(t => t.ControlType == type && t.Orientation == (type == DesignControlType.ScrollBar
                                                                         ? orientation ?? DesignScrollBarOrientation.Vertical
                                                                         : null));
}
