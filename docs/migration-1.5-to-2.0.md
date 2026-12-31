# Migrating from 1.5 to 2.0

An application built for 1.5 normally compiles against 2.0 without a change. The packages stay `net10.0`, the public API of
1.5 is complete (package validation compares every library with 1.5.0), and the classic look is still the default. What
can need attention is behaviour. The full list is in the [changelog](../CHANGELOG.md).

## Preview APIs

Everything public that is not in this table is supported, stable API of 2.0, the parts that are new in 2.0 included. The three
parts with a compiler diagnostic are marked as experimental in the code (`[Experimental]`). They keep that mark in the final
2.0.0, and any later version may change or remove them.

| Part | What may change | Compiler diagnostic |
|---|---|---|
| The contents of a [theme](styled-themes.md): the format of `theme.json` and the look of the modern themes. Choosing a theme is stable | before the final 2.0.0: the keys of the file; at any time: details of the look | none |
| `StyledThemeDocument`, `StyledThemePreviewView` | the API | `TSVTHEME001` |
| [UI automation](architecture/automation.md) | the API | `TSVAUTO001` |
| [`THelpColors`](views/help-search.md#page-colors) | the API | `TSVHELP001` |

A diagnostic is an error until the project suppresses it, for example with `<NoWarn>$(NoWarn);TSVAUTO001</NoWarn>`.

## Packages

- Update all TSharpVision packages together. The drivers, CodeEditor, HexView, TableView and Terminal now require exactly
  the TSharpVision version they were built with (`[2.0.0-rc.1]`), because they use internals of the core. An older core
  with them is an error (NU1605, NU1107); a newer one is only the warning NU1608 and can fail at run time. **NuGet does not
  report a 1.5 driver or extension that is left in the project**, as those packages accept any newer core: look for them.
  `TSharpVision.Graphics` uses only public API of the core and keeps a minimum version.
- `TSharpVision.Drivers.SDL` now brings in `TSharpVision.Graphics`, in exactly its own version, because the reader of
  [TVF fonts](tvf-format.md) is there. An application that references both packages updates both.
- 2.0.0-rc.1 is a prerelease: name the version, or use `--prerelease`. In the project directory, for each TSharpVision
  package the project references:

  ```shell
  dotnet add package TSharpVision.Drivers.Console --version 2.0.0-rc.1
  ```

- Recompile code that was built against 1.5, such as an own control library: `TScreenChar` grew from 8 to 16 bytes. Code
  that assumed its size, for example with `MemoryMarshal` or `stackalloc`, has to use `Unsafe.SizeOf<TScreenChar>()`.

## Fonts

- `[graphics] fontName`, `fontSize` and `fontFit` work as before. `fontName` may also name a `.tvf` bitmap font, which then
  sets the cell. The key `[sdl] fontScale` sets its whole scale, `[sdl] graphicGlyphs` who draws lines and blocks.
- The settings of `[sdl]` can be given in code: [`SdlDriverConfiguration`](drivers.md#sdl-settings-in-code).
- On Linux and macOS a font chosen by name is now looked for in more folders and the regular face is preferred, so another
  file can be found than before. Name the file with its path when it matters.
- `TSharpVision.Graphics` can read, create, check and save `.tvf` files, without SDL. See [TVF format](tvf-format.md).
- The packages contain no font. See [Drivers](drivers.md#fonts-and-font-fitting).

## Starting an application

- `TSharpVisionRuntime.Run` can be called again after it has returned. Each run starts a driver of its own; before, the second
  run got the driver that was already shut down. See [Lifecycle](architecture/lifecycle-and-ownership.md#one-run-after-another).
- The fallback of `UseDriver(factory, fallback)` is open to own drivers: throw `DriverStartupFallbackException` from
  `Initialize`. See [Drivers](drivers.md#sdl).
- A section or key in `TSharpVisionConfiguration.RawSections` is found in any case, as in a `.cfg` file.

## Themes and styled rendering

- Nothing changes unless a style is chosen. `classic` is the default and draws the cells of 1.5.
- `SDLGpuDriver` offers `modern-light` and `modern-dark` as well. Choose with `[sdl] style=`, `TSHARPVISION_SDLGPU_STYLE` or
  `TDisplay.PresentationThemes`. Other themes are external data: [Theme deployment](theme-deployment.md).
- The packages and the TVDemo archives have only these three themes. Any other theme is part of the application that uses it.
- In a styled theme, a view that draws itself keeps its cells, in the cell palette of the theme. Look at custom views in both
  modern themes once; the contrast of their colours can differ. See [Cell palette](styled-themes.md#cell-palette).
- Such a view can override `TView.DescribeSurface` to take the colors of the theme. See [Custom views in styled themes](views/custom-surfaces.md).
- The caret of insert mode is now a line at the bottom of the cell on both SDL drivers and the Windows console, and
  overwrite mode has the block. An own `IDriver.SetCursorType` gets the same values as before.

## Files and icons in SDL windows

New and optional; an application that uses neither need not do anything.

- [Files dragged to and from other applications](drag-and-drop.md). Dragging out works on Windows only and needs `[STAThread]` on `Main`.
- [An icon for the window](application-icon.md). It is not the icon of the `.exe`, which `<ApplicationIcon>` sets as before.

## Automation

`TSharpVision.Automation` is new, and a [preview API](#preview-apis). Using it needs an opt-in to the diagnostic `TSVAUTO001`. An application
that does not use it need not do anything. A custom control is described by its view only; a provider adds more, see
[UI automation](architecture/automation.md). Masked input lines never tell their text.

## External hosting

Drawing `SDLGpuDriver` into a window or on a device of another program is not public API in 2.0. The sample
`TSharpVision.Samples.SDLHostedUI` uses it through internal access, and the interface can change with every version. A
host that needs it has to match the exact package version. Hosting through an own `IDriver` works as in 1.5; the
optional theme capability is an additional interface that such a driver need not have. What such a program has to do
itself on macOS is in [Drivers](drivers.md#hosting-in-another-sdl-program).

## Clipboard

- Editors copy, cut and paste through the clipboard of the system also when the application has no clipboard editor
  (`TEditor.clipboard`). Before, copy and cut did nothing there. An application that relied on that has to disable the
  commands `cmCut`, `cmCopy` and `cmPaste`.
- A clipboard service that throws no longer ends the application on paste.
- Selected text with a NUL character is not copied from an input line.
- A clipboard service that the application sets before `Run` is no longer replaced by the driver, and one that it sets while a
  driver runs is no longer removed at the end. An application that sets a service and wants that of the system back calls
  `ClipboardService.Reset()`.

## Keys and key bindings

- `TProgram.KeyBindings` gives keys to commands. On macOS it starts with Command+C, X, V, A, Z and Shift+Command+Z, elsewhere
  it is empty.
- Ctrl with a digit, a punctuation key or Space, and a letter with Command, Windows or Super, no longer type a character
  and no longer choose a dialog item by its letter. A view that read the character of such a chord has to look at the key
  code and the modifiers.
- On Windows, Ctrl with the left Alt key counts as AltGr where the layout has a character for it. On macOS the left Option
  key is Alt and types nothing; the right one types.
- In the Terminal driver with the Kitty protocol, Ctrl with a letter follows the layout: Ctrl+Z on a German keyboard is no
  longer reported as Ctrl+Y.

## Selection in input lines

- Shift with Left, Right, Home and End selects text.
- Backspace deletes the selected text. A line that just got the focus is selected as a whole, so Backspace empties it.

## Masked input lines in streams and histories

- A line that is or was masked (`TInputLine.PasswordChar`) is written to a stream without its text. The format is the
  same, and old streams are read with the text they hold. An application that saved a password with its dialog has to
  store it itself, in a safe place.
- A `THistory` beside such a line records nothing and does not open. An application that saved history entries itself should
  discard those of password fields from older versions.

## Diagnostic traces

- `TSHARPVISION_TRACE_INPUT=1` and `InputTrace.FormatEvent` no longer write what is typed: a key that can type appears with
  its modifiers only. Tools that read the trace have to accept that.
- `TSHARPVISION_TRACE_INPUT_TEXT=1` restores the full trace. It contains passwords; use it only to diagnose a keyboard and
  delete the file afterwards.
- `TSHARPVISION_SDLGPU_CONTINUOUS` is gone. It had no effect.

## Other behaviour

- `Dispose` of an SDL driver closes its window and SDL, as that of the other drivers restores the terminal. Before, it did nothing.
- Several resizes in a row no longer distort layouts, and a window is not left out of reach. Code that repaired positions
  after a resize may be unnecessary.
- An object of a `GView` that moves with time has to override `GraphProd`; without one, the view no longer runs a timer.
- Work posted with `TView.Post` waits while an event put with `PutEvent` has not been read.
- `SDLDriver` refuses calls from another thread than the one that started it, as `SDLGpuDriver` does. macOS also needs that to be the
  main thread.
- When a native library of the SDL drivers does not load, the error now names what is missing. There is still no fallback to
  a text driver.

## Tools and requirements

- `svrc`, `svhc`, `svres`, `svdlgdsn` and the new designers `svtd` and `svfd` need the .NET 10 runtime or a newer one; see [Command-line tools](tools.md).
- On Linux the SDL drivers need glibc 2.38 or newer, on Windows the Visual C++ Redistributable:
  [Platform support](platform-support.md#sdl-deployment).
