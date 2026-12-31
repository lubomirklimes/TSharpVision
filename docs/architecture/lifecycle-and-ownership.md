# Lifecycle and ownership

Managed lifetime and Turbo Vision ownership are separate concerns.

## Remove

`TGroup.Remove` detaches a view, updates group ordering/current state, and clears the ownership relationship. The view remains a live managed object and may be inserted again. Remove is a non-destructive hierarchy operation.

## TWindow.Close

For a non-modal window, `Close` first validates the focus move. On success it sends the `cmClosingWindow` notification through the ownership chain, invokes ownership-tree `ShutDown`, detaches the window, and clears its frame convenience reference. A veto leaves the hierarchy unchanged. Repeated or reentrant completion does not emit another closing notification.

A modal `cmClose` follows modal semantics by ending with cancellation; it does not perform the non-modal detach path at that point. `Close` does not automatically call `Dispose`, and a C# reference to the closed window can remain valid as an object reference.

## ShutDown

`ShutDown` performs framework lifecycle cleanup and detachment through the owned view tree. It is the managed adaptation of Turbo Vision teardown responsibilities, not a claim that C++ deletion occurs.

`TProgram.ExecuteDialog` takes lifecycle ownership of a dialog for one modal use. It calls `ShutDown` when execution ends, including cancellation and exceptions, without calling `Dispose`. When passed a compatible `TDataRecord`, it initializes the dialog from that record and copies values back only after an accepted result; cancellation leaves the caller's record unchanged.

## Dispose

`Dispose` releases managed/unmanaged resources for types that implement `IDisposable`. It is not synonymous with Close or Remove. A caller that owns disposable external resources remains responsible for the appropriate disposal policy after framework detachment.

Program/runtime shutdown also restores the selected host driver, console/terminal state, and registered services where supported.

`Dispose` of a screen driver is the same as its `Shutdown`: it closes the window or restores the terminal. It may be called in any state and any number of times, a driver that never started included, and a driver may be initialized again afterwards. The SDL drivers have to be shut down on the thread that started them, and not from within a file drag; both throw `InvalidOperationException`. A driver in the window of a host never releases what belongs to the host. The framework calls `Shutdown` itself; only an application that initializes a driver on its own has to.

## One run after another

`TSharpVisionRuntime.Run` may be called again after it has returned or thrown. There is still one active user interface in a process: a second `Run` while the first is running is not supported.

At the end of a run the framework shuts down the driver that it started and lets go of it, also when the application or the start failed. The next run reads the configuration again and starts a driver of its own: it calls the factory that is registered with `UseDriver` at that time, or looks for a driver as the first run did. Events that were still queued, posted work and the enabled state of commands do not pass from one run to the next.

A driver that the application initialized and assigned to `TDisplay.driver` belongs to the application. A run shuts it down at its end, as it always did, and leaves it assigned. To run again, the application initializes it again, or assigns another one or null.

What the application itself keeps in static members stays: `UseConfiguration` and `UseDriver` registrations, registered stream types, `TEditor.clipboard`, history lists and palettes.
