# Files dragged to and from other applications

Both SDL drivers can drag local files out of the window, on Windows, and can receive files that another application drops on
it, on every system where SDL does. Optional interfaces in `TSharpVision.Drivers` describe that. A driver without them,
as the console, terminal and null drivers, cannot do it, and an application that does not use them behaves as before.

| | `SDLDriver`, `SDLGpuDriver` on Windows | on Linux and macOS | Console, Terminal, `NullDriver` |
|---|---|---|---|
| Drag files out: `IFileDragDriver` | yes | `StartFileDrag` answers `Unavailable (NotSupported)` | no interface |
| Tell that the held pointer has left the window: `IPointerBoundaryDriver` | yes | where SDL captures the mouse; see [Platform support](platform-support.md#files-dropped-on-the-window) | no interface |
| Receive files: `IFileDropDriver` | yes | as SDL does there; see [Platform support](platform-support.md#files-dropped-on-the-window) | no interface |

The framework never opens, copies, moves or deletes a file for this. Dragging out offers to copy and, if you allow it, to
link; moving is not offered. What happens to files that are dropped on the application is up to the application.

An example is in TVDemo: **Demo > Views and tools > File drag and drop**.

## Before you start: `[STAThread]`

Windows allows drag and drop only on a thread that is a single-threaded apartment. Mark `Main` with it; top-level statements
cannot, so the program needs a `Main`. The attribute does nothing on other systems and does not disturb the other drivers.

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Gpu;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
        return TSharpVisionRuntime.Run(() => new FilesApp(args), "Files");
    }
}

internal sealed class FilesApp : TApplication
{
    private readonly IFileDropDriver? _drops;

    public FilesApp(string[] files)
    {
        DeskTop!.Insert(new FileRow(new TRect(2, 2, 40, 3), files));
        _drops = TDisplay.driver as IFileDropDriver;
        if (_drops != null) _drops.FilesDropped += FilesDropped;
    }

    // One call for each drop, on the UI thread.
    private void FilesDropped(object? sender, FilesDroppedEventArgs e) =>
        MsgBox.MessageBox(null, $"{e.Paths.Count} files, the first one is {Path.GetFileName(e.Paths[0])}",
            MsgBox.mfInformation | MsgBox.mfOKButton);

    public override void ShutDown()
    {
        if (_drops != null) _drops.FilesDropped -= FilesDropped;
        base.ShutDown();
    }
}

internal sealed class FileRow(TRect bounds, string[] files) : TView(bounds)
{
    public override void Draw() => WriteStr(0, 0, $"Drag me: {files.Length} files", 1);

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evMouseDown || (ev.mouse.buttons & Events.mbLeftButton) == 0) return;
        TPoint pressed = ev.mouse.where;
        while (MouseEvent(ref ev, Events.evMouseMove))   // false when the button is released: it was a click
        {
            if (ev.mouse.where == pressed) continue;
            if (TDisplay.driver is IFileDragDriver driver)
            {
                FileDragResult result = driver.StartFileDrag(files.Select(Path.GetFullPath).ToArray());
                if (result.Status is FileDragStatus.InvalidFiles or FileDragStatus.Unavailable)
                    MsgBox.MessageBox(null, result.ToString(), MsgBox.mfError | MsgBox.mfOKButton);
            }
            break;
        }
        ClearEvent(ref ev);
    }
}
```

Without `[STAThread]` dropping still works, but the drop has no position, and `StartFileDrag` answers
`Unavailable (RequiresSta)`. The framework does not change the apartment of a thread by itself.

## Dragging files out

`IFileDragDriver.StartFileDrag(paths, allowedEffects)` starts the drag that Windows Explorer uses, and returns when the user
has dropped the files or cancelled.

- Call it on the UI thread while the left button is held, when the pointer has left the cell where it was pressed. SDL then
  has not yet reported a release. `FileDragAvailability` says beforehand whether it would start, and if not, why.
- The paths are full paths of existing regular files on local drives, at most 10,000. Order is kept, and a file that is named
  twice is offered once. One folder, network path, device, alternate data stream or missing file refuses the whole drag with
  `InvalidFiles`, and nothing is dragged.
- `FileDragEffects.Copy` is the default; add `FileDragEffects.Link` to let the receiver make shortcuts.
- The event loop stands still during the drag: the window is not redrawn, and timers and posted work wait. Other threads go on.
- However it ends, the press is over for the application. It gets exactly one `evMouseUp`, at the cell under the pointer or
  the nearest one, and another drag needs another press. If Escape or the right button cancelled, neither the button that is
  still held nor the right button reaches the application.

| `Status` | Meaning |
|---|---|
| `Dropped` | The receiver took the files; `Effect` is `Copy` or `Link`. It may still be copying them, so keep temporary files for a while. Some receivers report a copy before they decide, so this is no proof that the files were used |
| `NotAccepted` | Released where nothing took them |
| `Cancelled` | Escape, or the right or middle button |
| `InvalidFiles` | See above; nothing was started |
| `Unavailable` | `Availability` is the reason: `RequiresSta`, `NoPressedButton`, `NotSupported`, `NotInitialized`, `WrongThread` or `Busy` |
| `Failed` | Windows refused the drag |

### Starting only outside the window

An application that also drags inside its own window, as a file manager between two panels, starts the file drag when the
pointer leaves the window. `ev.mouse.where` does not tell that: a position outside becomes the cell at the edge or one beyond
the grid, depending on the side. Test the flag `Events.meOutside` instead. While a button is held, both SDL drivers set it in
each `evMouseMove`, `evMouseAuto` and `evMouseUp` outside the client area of the window.

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;

internal sealed class FilePanel(TRect bounds, string[] files) : TView(bounds)
{
    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evMouseDown || (ev.mouse.buttons & Events.mbLeftButton) == 0) return;

        // Without this capability the flag never comes, and its absence means nothing.
        bool reportsOutside = TDisplay.driver is IPointerBoundaryDriver { ReportsPointerOutside: true };
        bool moved = false;
        TPoint pressed = ev.mouse.where;
        while (MouseEvent(ref ev, Events.evMouseMove | Events.evMouseAuto))
        {
            bool outside = reportsOutside && (ev.mouse.eventFlags & Events.meOutside) != 0;   // a bit among others
            if (outside && TDisplay.driver is IFileDragDriver { FileDragAvailability: FileDragAvailability.Available } driver)
            {
                driver.StartFileDrag(files);
                ClearEvent(ref ev);
                return;
            }
            moved |= ev.mouse.where != pressed;   // the drag inside the window: show the target under the pointer
        }

        bool releasedOutside = reportsOutside && (ev.mouse.eventFlags & Events.meOutside) != 0;
        if (moved && !releasedOutside) { /* drop inside the window, at ev.mouse.where */ }
        ClearEvent(ref ev);
    }
}
```

- The flag only informs. The framework starts no file drag by itself, on any system, and outside Windows `StartFileDrag` still
  answers `Unavailable`.
- Leaving and returning are always reported, also when the cell stays the same. While the pointer rests outside, no event comes.
- The window's client area is the boundary, not the character grid: the unused strip beside the last cells is inside, the
  title bar and the border are outside.
- `ReportsPointerOutside` is false before the driver has started, after it has shut down, and inside the window of another program.
- Where the window ends at the edge of the desktop, as a maximized one does, the pointer cannot leave it on that side, and no
  flag comes. Offer another way as well, such as a command.

An application that runs as administrator cannot exchange files with programs that do not; that is a rule of Windows.

## Receiving files

`IFileDropDriver.FilesDropped` is raised once for each drop with all its paths, in the order in which the system gave them.

- It comes from the event loop, like work posted with `TView.Post`, and also while a modal dialog runs. A handler that must
  not act behind a dialog compares `TView.TopView` with the program.
- `Position` is the cell under the pointer, in screen coordinates as `ev.mouse.where`. `view.MouseInView(cell)` finds the view.
  It is null when the drop was outside the cells, or when the system does not say where it was.
- The event reports a drop that has already happened. SDL tells the other application `Copy` before the event is raised, whatever
  your handler decides, and also when nobody subscribes. You can ignore the files, but you cannot refuse the drop towards its
  source. The source is never told that files were moved.
- Return quickly: the other application may wait until the handler has returned. Post longer work.
- The paths come from another program. Folders can be among them, and files that no longer exist.
- Dropped text raises nothing. A drop of more than 100,000 files is ignored as a whole.
- Handlers stay with the driver until they are removed. An exception in one goes to `TProgram.HandleAsyncFailure`.
- Files that the application drags can be dropped on its own window. The event then follows after `StartFileDrag` has returned.

A driver inside the window of another program ([hosting](drivers.md#hosting-in-another-sdl-program)) does neither: the host has
the window and its events.
