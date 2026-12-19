using TSharpVision;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>One toolbox cell: the tool and its window-local bounds (frame at 0).</summary>
internal readonly record struct ToolboxCell(DesignerTool Tool, TRect Bounds);

/// <summary>
/// The toolbox grid: a 15×11 window with two five-column columns at x = 2 and x = 8
/// and controls on every second row.
/// <code>
///   ┌─── Tools ───┐
///   │ [ABC] Text  │  y=1   input line      static text
///   │             │
///   │ [123] [OK]  │  y=3   input longint   button (shadow on y=4)
///   │        ▀▀▀▀ │
///   │ [X]   One▲  │  y=5   check boxes     list box (x 8..11) + vertical scroll bar (x 12)
///   │       Two■  │
///   │ (•)   Six▼  │  y=7   radio buttons   (list box and scroll bar continue)
///   │             │
///   │ Memo  ◄■░░► │  y=9   memo            horizontal scroll bar
///   │             │
///   │ Label [+]   │  y=11  label           multi-state check boxes (extra row)
///   └─────────────┘
/// </code>
/// Label and multi-state check boxes get one extra row below that grid, which is
/// otherwise unchanged.
/// </summary>
internal static class ToolboxLayout
{
    /// <summary>Width of one column of cells.</summary>
    public const int ColumnWidth = 5;

    /// <summary>Left edge of the left and right column.</summary>
    public const int LeftColumn = 2, RightColumn = 8;

    /// <summary>The toolbox window size: the 15×11 grid plus the extra row.</summary>
    public static readonly TPoint WindowSize = new(15, 13);

    /// <summary>Every cell, in toolbox order (row by row, left then right).</summary>
    public static readonly IReadOnlyList<ToolboxCell> Cells = new[]
    {
        Cell(DesignControlType.InputLine,       LeftColumn,  1, ColumnWidth, 1),
        Cell(DesignControlType.StaticText,      RightColumn, 1, ColumnWidth, 1),
        Cell(DesignControlType.InputLongint,    LeftColumn,  3, ColumnWidth, 1),
        Cell(DesignControlType.Button,          RightColumn, 3, ColumnWidth, 2),
        Cell(DesignControlType.CheckBoxes,      LeftColumn,  5, ColumnWidth, 1),
        Cell(DesignControlType.ListBox,         RightColumn, 5, ColumnWidth - 1, 3),
        Cell(DesignControlType.RadioButtons,    LeftColumn,  7, ColumnWidth, 1),
        Cell(DesignControlType.ScrollBar,       RightColumn + ColumnWidth - 1, 5, 1, 3, DesignScrollBarOrientation.Vertical),
        Cell(DesignControlType.Memo,            LeftColumn,  9, ColumnWidth, 1),
        Cell(DesignControlType.ScrollBar,       RightColumn, 9, ColumnWidth, 1, DesignScrollBarOrientation.Horizontal),
        Cell(DesignControlType.Label,           LeftColumn,  11, ColumnWidth, 1),
        Cell(DesignControlType.MultiCheckBoxes, RightColumn, 11, ColumnWidth, 1),
    };

    private static ToolboxCell Cell(DesignControlType type, int x, int y, int w, int h, DesignScrollBarOrientation? orientation = null)
        => new(DesignerTools.Find(type, orientation), new TRect(x, y, x + w, y + h));

    /// <summary>The cell at a window-local position, or <c>null</c> (gaps and frame).</summary>
    public static ToolboxCell? CellAt(TPoint local)
    {
        foreach (var c in Cells)
            if (c.Bounds.Contains(local)) return c;
        return null;
    }
}
