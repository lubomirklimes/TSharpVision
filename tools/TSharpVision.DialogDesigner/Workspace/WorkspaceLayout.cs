using TSharpVision;
using TSharpVision.DialogDesigner.Designer;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// The designer's initial window arrangement, computed from the desktop extent only (the
/// desktop already excludes the menu bar and the status line):
/// <code>
///   ┌ Tools ┐     ┌──── Dialog design ────┐
///   │       │     │                       │      top area
///   └───────┘     └───────────────────────┘
///   ┌─────────────────── Resources ─────────────────────┐
///   │ resource rows ...                                  │   bottom area,
///   │                                                    │   full width
///   │ [New] [Open] [Rename] [Duplicate] [Delete]         │
///   │                                                    │
///   └────────────────────────────────────────────────────┘
/// </code>
/// The arrangement is only where the windows start: every window stays movable and
/// resizable. The design window keeps the dialog's own size; it is never resized to fit.
/// </summary>
/// <remarks>
/// Fallback when the desktop is too small: the explorer keeps <see cref="MinExplorerHeight"/>
/// rows at the bottom, the toolbox stays at the top-left even if that overlaps the explorer,
/// and a dialog that does not fit the top area starts at the top of the desktop, above the
/// explorer in the window order (and as far right as it fits when it is wider than the
/// area right of the toolbox, so it covers as little of the toolbox as it can). Every window
/// stays on the desktop with its title row visible, and F6/Shift+F6, Alt+0 and Ctrl+F6
/// reach each of them.
/// </remarks>
internal readonly record struct WorkspaceLayout(TRect Desktop, TPoint ToolboxOrigin, TRect Explorer, TRect DesignArea)
{
    /// <summary>Frame, one list row, one blank row, button row (face and shadow), one blank row, frame.</summary>
    public const int MinExplorerHeight = ResourceExplorerWindow.MinHeight;

    /// <summary>Columns between the toolbox and the design area.</summary>
    public const int Gap = 1;

    /// <summary>The arrangement for a desktop extent (local coordinates, origin 0,0).</summary>
    public static WorkspaceLayout For(TRect desktop)
    {
        int deskW = Math.Max(0, desktop.b.x - desktop.a.x);
        int deskH = Math.Max(0, desktop.b.y - desktop.a.y);
        var toolbox = ToolboxLayout.WindowSize;

        // The explorer takes about two fifths of the height, at least MinExplorerHeight
        // rows, and leaves the toolbox's height above it when the desktop allows.
        int explorerH = deskH * 2 / 5;
        explorerH = Math.Min(explorerH, deskH - toolbox.y);
        explorerH = Math.Max(explorerH, MinExplorerHeight);
        explorerH = Math.Min(explorerH, deskH);
        int topH = deskH - explorerH;

        var explorer = new TRect(desktop.a.x, desktop.b.y - explorerH, desktop.b.x, desktop.b.y);

        // Toolbox: one column in from the left edge and one row down when there is room.
        int tx = deskW >= toolbox.x + 1 ? 1 : 0;
        int ty = Math.Clamp(topH - toolbox.y, 0, 1);
        var toolboxOrigin = new TPoint(desktop.a.x + tx, desktop.a.y + ty);

        int areaLeft = Math.Min(desktop.b.x, desktop.a.x + tx + toolbox.x + Gap);
        var designArea = new TRect(areaLeft, desktop.a.y, desktop.b.x, desktop.a.y + topH);
        return new WorkspaceLayout(desktop, toolboxOrigin, explorer, designArea);
    }

    /// <summary>
    /// Where a design window of <paramref name="width"/> × <paramref name="height"/> starts:
    /// centered in the area right of the toolbox and above the explorer when it fits there,
    /// otherwise as close to that as the desktop allows. The size is not changed.
    /// </summary>
    public TPoint DesignOrigin(int width, int height)
    {
        int areaW = DesignArea.b.x - DesignArea.a.x, areaH = DesignArea.b.y - DesignArea.a.y;
        int deskW = Desktop.b.x - Desktop.a.x, deskH = Desktop.b.y - Desktop.a.y;

        int x = width <= areaW
            ? DesignArea.a.x + (areaW - width) / 2
            : Desktop.a.x + Math.Max(0, Math.Min(DesignArea.a.x - Desktop.a.x, deskW - width));
        int y = height <= areaH
            ? DesignArea.a.y + (areaH - height) / 2
            : Desktop.a.y;
        // Never further down or right than the desktop allows (the title row stays visible).
        x = Math.Max(Desktop.a.x, Math.Min(x, Desktop.b.x - Math.Min(width, deskW)));
        y = Math.Max(Desktop.a.y, Math.Min(y, Desktop.b.y - Math.Min(height, deskH)));
        return new TPoint(x, y);
    }
}
