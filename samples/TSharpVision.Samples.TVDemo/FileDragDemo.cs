using TSharpVision.Constants;
using TSharpVision.Drivers;

namespace TSharpVision.Samples.TVDemo;

/// <summary>The files that can be dragged: one for each row, and all of them from the last row.</summary>
internal sealed class DragFileList : TView
{
    private static readonly TPalette Colors = new("\x06\x07", 2); // of the window: text and selected text
    private readonly string[] _files;

    public DragFileList(TRect bounds, string[] files) : base(bounds)
    {
        _files = files;
        options |= Views.ofSelectable | Views.ofFirstClick;
    }

    public int Current { get; private set; }

    /// <summary>The files of the current row.</summary>
    public IReadOnlyList<string> Selected => Current < _files.Length ? [_files[Current]] : _files;

    /// <summary>The pointer moved to another cell with the left button held.</summary>
    public Action? DragStarted { get; set; }

    public override TPalette GetPalette() => Colors;

    public override void Draw()
    {
        Span<TScreenChar> cells = stackalloc TScreenChar[Math.Max(1, size.x)];
        var line = new TDrawBuffer(cells);
        for (int row = 0; row < size.y; row++)
        {
            byte color = (byte)GetColor((ushort)(row == Current ? 2 : 1));
            line.moveChar(0, ' ', color, size.x);
            if (row <= _files.Length)
                line.moveStr(1, row < _files.Length ? Path.GetFileName(_files[row]) : $"All {_files.Length} files", color, size.x - 1, 0);
            WriteLine(0, row, size.x, 1, line);
        }
    }

    protected override void DescribeSurface(SurfaceDescription surface)
    {
        surface.SetRole(SurfaceRole.List);
        bool focused = (state & Views.sfFocused) != 0;
        for (int row = 0; row < Math.Min(size.y, _files.Length + 1); row++)
            surface.AddRegion(SurfaceRegion.Item, new TRect(0, row, size.x, row + 1),
                row != Current ? SurfaceItemState.None : SurfaceItemState.Current | (focused ? SurfaceItemState.Active : 0));
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Views.sfFocused) != 0) DrawView();
    }

    private void MoveTo(int row)
    {
        Current = Math.Clamp(row, 0, _files.Length);
        DrawView();
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evMouseDown && (ev.mouse.buttons & Events.mbLeftButton) != 0)
        {
            TPoint pressed = ev.mouse.where;
            MoveTo(MakeLocal(pressed).y);
            // A click stays a click: only a move to another cell, with the button still down, starts the drag.
            while (MouseEvent(ref ev, Events.evMouseMove))
                if (ev.mouse.where != pressed)
                {
                    DragStarted?.Invoke(); // returns when the drag is over; its evMouseUp is then in the queue
                    break;
                }
            ClearEvent(ref ev);
        }
        else if (ev.What == Events.evKeyDown && ev.keyDown.keyCode is Keys.kbUp or Keys.kbDown)
        {
            MoveTo(Current + (ev.keyDown.keyCode == Keys.kbUp ? -1 : 1));
            ClearEvent(ref ev);
        }
    }
}

/// <summary>
/// Files dragged to and from other applications, through the optional driver interfaces <see cref="IFileDragDriver"/> and
/// <see cref="IFileDropDriver"/>. The dragged files are small ones made for this window, in a temporary folder that is
/// deleted with it. Of dropped files it shows the names, and does nothing else with them.
/// </summary>
internal sealed class FileDragWindow : TWindow
{
    public const int ShownDrops = 4;

    private readonly string _folder;
    private readonly IFileDragDriver? _drag = TDisplay.driver as IFileDragDriver;
    private readonly IFileDropDriver? _drop = TDisplay.driver as IFileDropDriver;
    private readonly TParamText[] _dropped = new TParamText[ShownDrops];
    private readonly TCheckBoxes _link;

    public FileDragWindow(TRect bounds) : base(bounds, "File Drag and Drop", Views.wnNoNumber)
    {
        flags &= unchecked((byte)~(Views.wfGrow | Views.wfZoom));
        _folder = Directory.CreateTempSubdirectory("TVDemo-drag-").FullName;
        Files = ["Hello.txt", "Two words.txt", "Žluťoučký kůň 日本.txt"];
        for (int i = 0; i < Files.Length; i++)
        {
            Files[i] = Path.Combine(_folder, Files[i]);
            File.WriteAllText(Files[i], $"File {i + 1} of the TVDemo drag and drop demonstration.\r\n");
        }

        int right = size.x - 2;
        Insert(new TStaticText(new TRect(2, 1, right, 2), "Drag a row to another application:"));
        List = new DragFileList(new TRect(2, 2, right, 6), Files) { DragStarted = StartDrag };
        Insert(List);
        _link = new TCheckBoxes(new TRect(2, 7, right, 8), new TSItem("Offer a ~l~ink, too", null));
        Insert(_link);
        Status = new TParamText(new TRect(2, 9, right, 10), _drag == null ? "This driver cannot drag files." : "Ready.", 0);
        Insert(Status);
        Insert(new TStaticText(new TRect(2, 11, right, 12), _drop == null ? "This driver cannot receive files." : "Or drop files here:"));
        for (int i = 0; i < ShownDrops; i++)
            Insert(_dropped[i] = new TParamText(new TRect(2, 12 + i, right, 13 + i), "", 0));
        List.Select();
        if (_drop != null) _drop.FilesDropped += FilesDropped;
    }

    public string[] Files { get; }

    public DragFileList List { get; }

    public TParamText Status { get; }

    /// <summary>The lines about the last drop.</summary>
    public IEnumerable<string> Dropped => _dropped.Select(line => { line.GetText(out string text); return text; });

    private void StartDrag()
    {
        if (_drag == null) return;
        FileDragEffects allowed = FileDragEffects.Copy | (_link.value != 0 ? FileDragEffects.Link : FileDragEffects.None);
        FileDragResult result = _drag.StartFileDrag(List.Selected, allowed);
        Status.SetText("Drag: {0}", result.ToString());
    }

    private void FilesDropped(object? sender, FilesDroppedEventArgs e)
    {
        string where = e.Position is not { } cell ? "somewhere"
            : List.MouseInView(cell) ? $"on row {List.MakeLocal(cell).y + 1} of the list"
            : MouseInView(cell) ? "on this window"
            : $"at column {cell.x + 1}, line {cell.y + 1}";
        _dropped[0].SetText("{0} dropped {1}:", e.Paths.Count, where);
        for (int i = 1; i < ShownDrops; i++)
            _dropped[i].SetText("{0}", i > e.Paths.Count ? ""
                : i == ShownDrops - 1 && e.Paths.Count > i ? $"  and {e.Paths.Count - i + 1} more"
                : "  " + Path.GetFileName(Path.TrimEndingDirectorySeparator(e.Paths[i - 1])));
    }

    public override void ShutDown()
    {
        if (_drop != null) _drop.FilesDropped -= FilesDropped;
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { } // still being copied; it stays in the temporary folder
        catch (UnauthorizedAccessException) { }
        base.ShutDown();
    }
}

public partial class TVDemoApp
{
    private void OpenFileDragDemo()
    {
        var bounds = new TRect(0, 0, 52, 18);
        bounds.Move(4, 2);
        if (ValidView(new FileDragWindow(bounds)) is { } window) DeskTop!.Insert(DemoWindows.AllowMinimize(window));
    }
}
