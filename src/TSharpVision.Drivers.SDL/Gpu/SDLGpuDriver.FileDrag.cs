using TSharpVision.Drivers;

namespace TSharpVision.Drivers.SDL.Gpu;

public partial class SDLGpuDriver : IFileDragDriver, IFileDropDriver, IPointerBoundaryDriver
{
    // Never in a host's window: there the driver knows only its own area of it (InitializeHosted does not open a window).
    private readonly SdlPointerBoundary _pointerBoundary = new();

    internal SdlPointerBoundary PointerBoundaryForTesting => _pointerBoundary;

    /// <inheritdoc />
    public bool ReportsPointerOutside => _pointerBoundary.Reports;

    private readonly SdlFileDrag _fileDrag = new();
    private readonly SdlFileDrops _fileDrops = new();
    private uint _windowId;
    private int _ownerThread; // 0: no window

    internal SdlFileDrag FileDragForTesting => _fileDrag;

    /// <inheritdoc />
    public FileDragAvailability FileDragAvailability => Host != null ? FileDragAvailability.NotSupported
        : _fileDrag.Availability(_attached, _ownerThread, _window, _heldButtons);

    /// <inheritdoc />
    public FileDragResult StartFileDrag(IReadOnlyList<string> paths, FileDragEffects allowedEffects = FileDragEffects.Copy)
    {
        SdlFileDrag.CheckArguments(paths, allowedEffects);
        FileDragAvailability availability = FileDragAvailability;
        return availability == FileDragAvailability.Available
            ? _fileDrag.Start(_window, paths, allowedEffects, _heldButtons, EndFileDrag)
            : new FileDragResult(FileDragStatus.Unavailable, availability: availability);
    }

    private void EndFileDrag(SdlDragPointer pointer, byte over, byte still)
    {
        FlushPendingMotion(); // from before the drag
        bool outside = _pointerBoundary.IsOutside(over, _scale, pointer.X, pointer.Y);
        var (px, py) = _scale.WindowToPixel(pointer.X, pointer.Y);
        TPoint cell = RoutePointerButton(px, py, down: false);
        cell = new TPoint(Math.Min(cell.x, _cols - 1), Math.Min(cell.y, _rows - 1));
        _heldButtons = still;
        if (still == 0) EndPointerCapture(px, py);
        // SDL has reported the pointer leaving while the button was held, or never will: the system had it.
        if (StyledInputActive && (px < 0 || py < 0 || px >= _scale.PixelWidth || py >= _scale.PixelHeight))
        {
            UpdateStyledHover(-1, -1);
            PointerLeft();
        }
        for (; over != 0; over &= (byte)(over - 1)) // one release for each button
            TEventQueue.Enqueue(SdlMouseTranslator.MakeEvent(SdlMouseEventKind.Up, 0, cell.x, cell.y,
                controlKeyState: _modifierTranslator.LogicalState, outside: outside));
        _dirty = true;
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
            bool inside = px >= 0 && py >= 0;
            TPoint under = DrawablePixelToCell(px, py);
            if (inside && under.x < _cols && under.y < _rows) cell = under;
        }
        SdlFileDrops.Post(this, () => _attached ? FilesDropped : null, files, cell);
        return true;
    }
}
