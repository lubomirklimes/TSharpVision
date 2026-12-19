using TSharpVision;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>Design actions the surface window turns keyboard and mouse input into.</summary>
internal interface IDesignSurfaceInput
{
    /// <summary>What lies under a dialog position (topmost control first).</summary>
    DragHitKind HitTest(TPoint dialogPos, out string hitControlId);

    void SelectOnly(string controlId);
    void ToggleSelection(string controlId);
    void SelectInRect(TPoint a, TPoint b, bool add);
    void ClearSelection();
    bool IsSelected(string controlId);
    void CycleSelection(bool forward);

    /// <summary>Moves the selection by a delta; repeated nudges form one undo step.</summary>
    void MoveSelected(int dx, int dy);

    /// <summary>Resizes the primary selection by a delta; repeated nudges form one undo step.</summary>
    void ResizeSelected(int dw, int dh);

    void DeleteSelected();
    void DuplicateSelected();
    void EditSelected();

    // Mouse drag: begin, update with the current position, then commit or cancel.
    void BeginMove(TPoint anchor);
    void BeginResize(string controlId, TPoint anchor);
    void UpdateDrag(TPoint current);
    void CommitDrag();
    void CancelDrag();

    /// <summary>The user resized the design window; the dialog size follows.</summary>
    void SurfaceResized(int width, int height);

    /// <summary>The pointer moved over the area inside the frame (status / coordinate display).</summary>
    void PointerAt(TPoint dialogPos);
}

/// <summary>Possible mouse hit results on the design surface.</summary>
internal enum DragHitKind
{
    None,
    Body,
    ResizeCorner,
}
