# Asynchronous work and the UI thread

TSharpVision has one UI thread: the thread that constructs the `TProgram` and runs its event loop. Every view is
read and changed on that thread only. Work that waits for I/O or runs on a worker hands its results back through the
post queue, which the loop drains one item per pass, from every loop including a modal dialog's nested one.

The members below were added in 1.4.0. They are part of the stable public API and need no opt-in.

## The rule

* A worker thread never touches a view. It calls one of the queueing members below, which are safe from any thread.
* The UI thread never blocks on asynchronous work: no `Wait()`, `Result` or `GetAwaiter().GetResult()`. The work it
  waits for may need the loop to finish.
* `TEventQueue.IsUiThread` tells code which thread it is on.

## Which member to use

| Need | Member | Thread |
|---|---|---|
| Hand a command to a view (existing) | `view.Post(command, info)` | any |
| Run a few lines on the UI thread, fire and forget | `view.Post(() => ...)` | any |
| Run a few lines on the UI thread and await completion or the exception | `await view.InvokeAsync(() => ...)` | any |
| Write an `async` method that updates views after each `await` | `view.RunAsync(async token => ...)` | UI |

## RunAsync: async code inside a view

`status` is a `TParamText`, a static text that can be changed, and `memo` a `TMemo`:

```csharp
private CancellationTokenSource? _stop;

private void StartLoad()                      // a command handler, on the UI thread
{
    _stop = new CancellationTokenSource();
    _ = RunAsync(async token =>
    {
        status.SetText("Loading...");
        string text = await File.ReadAllTextAsync(path, token);   // no thread is blocked meanwhile
        token.ThrowIfCancellationRequested();                    // the view may have closed
        memo.InsertText(text);                                   // back on the UI thread
        status.SetText("Loaded.");
    }, _stop.Token);
}

private void Stop() => _stop?.Cancel();       // a Cancel button
```

* The code before the first unfinished `await` runs at once; each continuation is posted back to the UI thread, so
  no `InvokeAsync` is needed inside the operation.
* The token is canceled when the caller's token is canceled **or when the view is shut down** (its window closes,
  the program ends). Cancellation happens before the view leaves the tree.
* Continuations keep running after the view closed so `catch` and `finally` blocks execute; the token is already
  canceled then. Check it after every `await` before touching a view.
* When the program shuts down, operations it started are abandoned: their tasks become canceled and any later
  continuation is discarded.
* An `await ... .ConfigureAwait(false)` leaves the UI thread on purpose; use it in helpers that never touch a view.
* Use `Task.Run` only for CPU-heavy work. File and network I/O is already asynchronous.
* `RunAsync` must be called on the UI thread; elsewhere it throws `InvalidOperationException`.

## Failures

* `RunAsync`: a failure other than the operation's own cancellation is passed to `TProgram.HandleAsyncFailure` on a
  later loop pass, and the returned task is faulted. The task can be discarded safely; it never becomes an
  unobserved task exception. Handle expected errors inside the operation (show them, offer a retry) and let the hook
  catch the rest.
* `Post(Action)`: an exception goes to `HandleAsyncFailure` and never leaves the event loop.
* `InvokeAsync`: the exception belongs to the returned task only.
* The default `HandleAsyncFailure` shows the message in an error box while the loop runs and otherwise writes to
  `System.Diagnostics.Trace`. Override it to log or present failures differently.

## Ordering, modal loops and shutdown

* Command posts, callbacks and continuations share one FIFO. One item is delivered per loop pass, between input
  events, so a burst of posts cannot starve the keyboard, the mouse or drawing.
* A program has room for one event put with `PutEvent`. While such an event waits to be read, posted work waits too, as
  input always did, so a command that posted work puts never replaces it. Two consequences: a handler that puts a new
  event on every pass holds back posts as well as input, and UI code must not poll `EventAvail()` until posted work has
  run (`EventAvail` keeps the event it found waiting); return to the loop or `await` instead.
* A view that waits in `KeyEvent` or `MouseEvent` (a held button, a drag) reads past commands. Those that posted work put
  meanwhile are kept, in their order, and are read after the wait by the same modal loop; when that dialog ends first they
  are dropped, and never reach another dialog. Commands from the user's own keys and clicks and from `Idle` stay ignored, and
  so does one that posted work puts before it waits itself.
  When posted work closes the waiting view, the wait ends as if the button had been released elsewhere, or with Esc.
* A queued item never runs inline, even when queued on the UI thread.
* A modal dialog's loop delivers posts for every view, so a view under the dialog keeps receiving its results; an
  operation may itself open a modal dialog and keep awaiting afterwards.
* `Post(Action)` and `InvokeAsync` items for a view that was shut down, or left the tree by their turn, do not run;
  `InvokeAsync` tasks are canceled. Work queued after shutdown is refused at once.
* Work queued before the loop starts runs on its first pass.
* `TEventQueue.ClearPosted()` (a test reset) cancels pending `InvokeAsync` tasks and abandons pending operations.

## Drivers

Nothing here depends on a particular driver. Every queued item signals the framework wake handle that the Win32
console, ANSI terminal and SDL drivers wait on, so a loop idling in the driver wakes at once. The demo below runs
the same with `TSHARPVISION_DRIVER` set to `console`, `terminal` or `sdl`.

## Demo

TVDemo, **Demo > Controls > Async file scan**: Start reads and hashes the files next to the executable with
asynchronous file I/O, updating a progress bar and a status line; Stop cancels; closing the dialog cancels; the
check box simulates a read failure that is shown in place, and Start retries. The source is
`samples/TSharpVision.Samples.TVDemo/AsyncScanDemo.cs`.

## What stays synchronous

`HandleEvent`, `Draw`, `Valid`, `ExecView`, `ExecuteDialog` and every other view member keep their synchronous
contracts. There is no ambient `SynchronizationContext` on the UI thread outside `RunAsync` operations, so existing
code that awaits on the UI thread behaves exactly as before.

## Limits

* There is no `InvokeAsync` overload that returns a value and no synchronous `Send`; return values travel through
  captured variables, and a worker that needs the UI thread awaits `InvokeAsync`.
* Delivery is at most one item per loop pass. Work that posts thousands of small callbacks should batch them.
* The UI thread is the thread that runs the program. A second program on another thread is not supported.
