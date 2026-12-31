using TSharpVision.Drivers;

namespace TSharpVision.Drivers.SDL;

public partial class SDLDriver : IFileDragDriver, IFileDropDriver, IPointerBoundaryDriver
{
    private readonly SdlPointerBoundary _pointerBoundary = new();

    internal SdlPointerBoundary PointerBoundaryForTesting => _pointerBoundary;

    /// <inheritdoc />
    public bool ReportsPointerOutside => _pointerBoundary.Reports;

    private readonly SdlFileDrag _fileDrag = new();
    private readonly SdlFileDrops _fileDrops = new();
    private uint _windowId;

    internal SdlFileDrag FileDragForTesting => _fileDrag;

    /// <inheritdoc />
    public FileDragAvailability FileDragAvailability => _fileDrag.Availability(_attached, _ownerThread, window, _heldButtons);

    /// <inheritdoc />
    public FileDragResult StartFileDrag(IReadOnlyList<string> paths, FileDragEffects allowedEffects = FileDragEffects.Copy)
    {
        SdlFileDrag.CheckArguments(paths, allowedEffects);
        FileDragAvailability availability = FileDragAvailability;
        return availability == FileDragAvailability.Available
            ? _fileDrag.Start(window, paths, allowedEffects, _heldButtons, EndFileDrag)
            : new FileDragResult(FileDragStatus.Unavailable, availability: availability);
    }

    private void EndFileDrag(SdlDragPointer pointer, byte over, byte still)
    {
        FlushPendingMotion(); // from before the drag
        bool outside = _pointerBoundary.IsOutside(over, _scale, pointer.X, pointer.Y);
        _heldButtons = still;
        TPoint cell = WindowToCell(pointer.X, pointer.Y);
        cell = new TPoint(Math.Min(cell.x, _cols - 1), Math.Min(cell.y, _rows - 1));
        for (; over != 0; over &= (byte)(over - 1)) // one release for each button
            TEventQueue.Enqueue(SdlMouseTranslator.MakeEvent(SdlMouseEventKind.Up, 0, cell.x, cell.y,
                controlKeyState: _modifierTranslator.LogicalState, outside: outside));
        MarkDirty(SdlDirtyReason.MouseButton);
    }

    /// <inheritdoc />
    public event EventHandler<FilesDroppedEventArgs>? FilesDropped;

    private bool ProcessDropEvent(in SDL3.SDL.Event e)
    {
        if (!_fileDrops.Process(e, _windowId, out var dropped)) return false;
        if (dropped is not var (files, position)) return true;
        TPoint? cell = null;
        if (position is var (x, y))
        {
            var (px, py) = _scale.WindowToPixel(x, y);
            TPoint under = SdlMouseTranslator.PixelToCell(px, py, _metrics.PixelWidth, _metrics.PixelHeight);
            if (px >= 0 && py >= 0 && under.x < _cols && under.y < _rows) cell = under;
        }
        SdlFileDrops.Post(this, () => _attached ? FilesDropped : null, files, cell);
        return true;
    }
}
