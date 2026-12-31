# Changelog

## 2.0.0

The stable release of 2.0. It adds an optional styled presentation, bitmap fonts, key bindings, files dragged to and from other applications and two designers to 1.5; the classic look stays the default. The packages stay `net10.0`, and the public API of 1.5 is complete, so an application for 1.5 normally compiles without a change. Read [Migrating from 1.5 to 2.0](docs/migration-1.5-to-2.0.md) first, and update all TSharpVision packages together.

This section sums up all changes since 1.5.0, and at its end those since 2.0.0-rc.1; the sections of the prereleases below have the details.

### Added since 1.5.0

- **Themes.** `SDLGpuDriver` can draw windows, dialogs, menus and controls with shapes, shadows and proportional fonts, while the text stays on the cell grid. `classic`, `modern-light` and `modern-dark` are built in, `TDisplay.PresentationThemes` switches at run time, and an application can deploy themes of its own. A view that draws itself takes part through `TView.DescribeSurface`. See [Styled GPU themes](docs/styled-themes.md) and [Custom views in styled themes](docs/views/custom-surfaces.md).
- **TVF bitmap fonts**, as the base font of both SDL drivers and in themes, with a .NET API in `TSharpVision.Graphics`. See [TVF format](docs/tvf-format.md).
- **Files and icons.** Both SDL drivers receive files dropped on the window, and on Windows drag files out of it. `SdlDriverConfiguration.WindowIcon` sets the icon of the window. See [Files dragged to and from other applications](docs/drag-and-drop.md) and [The icon of an application](docs/application-icon.md).
- **Input and cells.** `TProgram.KeyBindings`, also with Command, Windows or Super; exact RGB cell colours; selecting with Shift in an input line.
- **Applications.** The `[sdl]` settings in code (`SdlDriverConfiguration`), `TSharpVisionRuntime.Run` more than once in a process, and `DriverStartupFallbackException` for own drivers.
- **Two designers** as .NET tools with a window: `TSharpVision.ThemeDesigner` (`svtd`) and `TSharpVision.FontDesigner` (`svfd`), the latter also with a command line. A release has fifteen packages: nine libraries and six tools. See [Command-line tools](docs/tools.md).
- **UI automation** for tests, a preview API: snapshots of the view tree, selectors, and actions that are checked. See [UI automation](docs/architecture/automation.md).

### Changed since 1.5.0

- The drivers, CodeEditor, HexView, TableView and Terminal require exactly the version of `TSharpVision` they were built with. NuGet does not report a driver or extension of 1.5 that is left in the project. `TSharpVision.Drivers.SDL` now brings in `TSharpVision.Graphics`.
- `TScreenChar` has 16 bytes instead of 8. Recompile libraries that were built against 1.5.
- The caret is a line in insert mode and a block in overwrite mode, on both SDL drivers and the Windows console.
- Editors use the system clipboard also without a clipboard editor. A clipboard service that the application sets before `Run` stays. `Dispose` of the SDL drivers shuts them down.
- AltGr, dead keys, keyboard layouts and key repeat are handled more exactly, and the Terminal driver restores the terminal when a signal ends or stops the process.
- **Security:** the input trace does not tell what is typed, and the text of a masked input line does not reach streams, history lists or UI automation.

### Preview APIs

UI automation (`TSVAUTO001`), theme documents and their preview (`TSVTHEME001`) and help page colours (`TSVHELP001`) keep their compiler diagnostic and may change in any later version. The format of `theme.json` is stable: a theme that is valid for `schemaVersion` 1 stays valid in every later 2.x version. See [Preview APIs](docs/migration-1.5-to-2.0.md#preview-apis).

### Platforms

- Windows x64 is supported, with Direct3D 12 or Vulkan.
- macOS on Apple Silicon is supported within the scope that was tested: one Mac with Retina displays, with Metal, in Terminal.app and as Native AOT. Intel Macs are untested.
- Linux x64 is a preview. It was tested in WSL, in a container and in CI, its windows with software rendering only: not on a real desktop, with graphics hardware or on Wayland.
- Themes need `SDLGpuDriver`. Dragging files out of the window works on Windows only. Drawing into the window of another program is not public API.

See [Platform support](docs/platform-support.md) for what was tested and the known limits.

### Since 2.0.0-rc.1

- Added: `Events.meOutside`, a flag in `eventFlags` of the move, auto and up events of a held mouse button while the pointer is outside the client area of the window, and `IPointerBoundaryDriver`, which tells whether the driver reports it. Both SDL drivers do. So an application can start a file drag when the pointer leaves the window; before, a position outside looked like the cell at the edge. `where` and all other flags are unchanged. See [Starting only outside the window](docs/drag-and-drop.md#starting-only-outside-the-window).
- The API that was new in 2.0 is now part of the released API baseline.
- Documentation: what was tested on macOS and its limits, and Option as Alt in Terminal.app.
- For contributors: the tests with real windows also run on macOS, and `portable-consumer-smoke.ps1` accepts and verifies the signed packages of nuget.org.

## 2.0.0-rc.1

The release candidate of 2.0. Applications written for 2.0.0-preview.2 need no change; update all TSharpVision packages together. The public API is complete: until 2.0.0 only defects are corrected. UI automation (`TSVAUTO001`), theme documents (`TSVTHEME001`) and help page colours (`TSVHELP001`) stay preview APIs in 2.0.0 as well; see [Preview APIs](docs/migration-1.5-to-2.0.md#preview-apis).

Windows x64 is the supported desktop platform. macOS and Linux desktops stay a preview: dropping files and the window icon have not been tried on a real one; see [Platform support](docs/platform-support.md).

### Added

- Files dragged to and from other applications in both SDL drivers, through two optional driver interfaces: `IFileDragDriver` drags local files out of the window, and `IFileDropDriver` reports files dropped on it, all of one drop together and with the cell where the system tells it. Dragging out works on Windows, needs `[STAThread]` on `Main` and starts while the left button is held; it offers to copy and optionally to link, never to move. A driver inside the window of another program has neither. See [Files dragged to and from other applications](docs/drag-and-drop.md).
- `SdlDriverConfiguration.WindowIcon` and `SdlWindowIcon`: an icon for the SDL window, from PNG files or embedded resources in several sizes. The icon of the Windows executable is set with `<ApplicationIcon>` in the project of the application, as before. See [The icon of an application](docs/application-icon.md).
- TVDemo: **Demo > Views and tools > File drag and drop**, and an icon for its window and its Windows executable.

### Changed

- A clipboard service that the application sets before `Run` stays: a driver no longer replaces it when it starts, nor removes one that the application set meanwhile. `ClipboardService.Reset()` gives the choice back to the driver. See [Clipboard](docs/drivers.md#clipboard).

### Fixed

- `Dispose` of `SDLDriver` and `SDLGpuDriver` shuts the driver down, as that of the console and terminal drivers does. Before, it left the window and SDL open.

## 2.0.0-preview.2

The second preview of 2.0. It lets views that draw themselves take part in the Light and Dark themes. Applications and controls written for 2.0.0-preview.1 need no change; update all TSharpVision packages together.

### Added

- Custom views in styled themes: a view with its own `Draw` can override `TView.DescribeSurface` to say what it shows (`SurfaceDescription`: a role for the view, and regions such as items with cursor and mark, headings, selections and shortcuts), and the Light and Dark themes color it. A subclass of a framework control that draws itself, such as a menu bar or status line, keeps the look of that control with `UseBuiltInRole`. Views without the override, the classic look and the other drivers are unchanged. See [Custom views in styled themes](docs/views/custom-surfaces.md).
- TVDemo: **Demo > Views and tools > Custom surfaces**.

## 2.0.0-preview.1

The first preview of 2.0. A preview is installed only when its version is named; see [Migrating from 1.5 to 2.0](docs/migration-1.5-to-2.0.md).

2.0 adds an optional styled presentation for the SDL GPU driver on top of 1.5.0. Classic
rendering stays the default and is unchanged; what is called a preview API below may still change before the final 2.0.

### Added

- Explicit RGB cell colours: `TColorRGB`, `TScreenChar.ForegroundRgb` and `BackgroundRgb`, and `TDrawBuffer` overloads that write them. A null channel keeps the palette colour of the cell's attribute; text drivers draw the attribute. See [Drivers](docs/drivers.md#explicit-rgb-cell-colours).
- Styled presentation on `SDLGpuDriver`: besides `classic`, the built-in `modern-light` and `modern-dark` themes draw windows, dialogs, menus and the stock controls with shapes, shadows and fonts from a semantic description of the view tree, while the text stays on the cell grid. Other themes are external data that an application deploys in folders beside it; the packages and the TVDemo archives have only the three built-in ones. See [Theme deployment](docs/theme-deployment.md). Views with their own drawing keep their cells. See [Styled GPU themes](docs/styled-themes.md).
- `IPresentationThemeService` and `TDisplay.PresentationThemes` list, select and reload themes without naming a driver type.
- TVF bitmap fonts ([format](docs/tvf-format.md)), as the [base font](docs/drivers.md#bitmap-tvf-base-fonts) of both SDL drivers and as cell and UI fonts of themes. Theme cell fonts can also be TrueType.
- `TSharpVision.Graphics` has a .NET API that reads, inspects, creates, checks and saves TVF fonts. It needs neither SDL nor a window. `TvfFont.Save(path)` replaces a file as a whole, so an interrupted save leaves the old one. See [TVF format](docs/tvf-format.md).
- `SdlDriverConfiguration` in `TSharpVisionConfiguration.DriverSections` gives the `[sdl]` settings in code, `Style`, `ThemesDirectory`, `FontScale` and `GraphicGlyphs` among them. See [SDL settings in code](docs/drivers.md#sdl-settings-in-code).
- `DriverStartupFallbackException`: an own driver can ask for the fallback of `TSharpVisionRuntime.UseDriver(factory, fallback)`, as `SDLGpuDriver` does. See [Drivers](docs/drivers.md#sdl).
- The format of a theme (`theme.json`) may still change before the final 2.0. Choosing a theme is stable.
- Preview APIs `StyledThemeDocument` and `StyledThemePreviewView` (diagnostic `TSVTHEME001`) for editing and previewing themes, and `THelpColors` (`TSVHELP001`) for help pages with their own colours.
- UI automation (`TSharpVision.Automation`, a preview API with the diagnostic `TSVAUTO001`): snapshots of the view tree and validated actions, with providers for the built-in controls, `TTableView` and `THexView`. `PerformVerified` acts on the captured item or not at all; `ItemIdentity` and `DataKey` say how well an item is known, and `GetDataKey` or a row-key function of the table provider gives items stable keys. `SetAutomationName` names a view independently of its label and language, `AutomationSnapshot.Resolve` finds the one node an `AutomationSelector` means or says that there is none, that several match or that the snapshot is incomplete, and `WaitForSettledAsync` waits until the event loop has handled everything it had been given. `RegisterSharedAutomationProvider` on the program offers a provider to every `TAutomation` of that program; `Register` stays private to one. A verified action answers `Stale` when a proven identity is no longer valid and `Unsupported` for an item that was captured without one. See [UI automation](docs/architecture/automation.md).
- Styled drawing for `TEditor`, `TFileEditor`, `TTableView`, `THexView` and `TCodeEditor`, and a styled window around `TTerminal`. See [Styled themes](docs/styled-themes.md#cell-palette).
- Key bindings: `TProgram.KeyBindings` gives keys, also with Command, Windows or Super, to commands. On macOS Command+C, X, V, A, Z and Shift+Command+Z work in editors, input lines and terminal views from the start. See [Key bindings](docs/architecture/event-model.md#key-bindings).
- Shift with Left, Right, Home and End selects in an input line.
- Two new .NET tool packages, desktop programs that contain the SDL3 libraries of every platform: `TSharpVision.ThemeDesigner` (`svtd`) edits themes with a live preview, and `TSharpVision.FontDesigner` (`svfd`) edits TVF bitmap fonts and has a command line that needs no window. Install them with `dotnet tool install --global TSharpVision.ThemeDesigner --version 2.0.0-preview.1`, and the other likewise. A release now has fifteen packages: nine libraries and six tools. See [Command-line tools](docs/tools.md). TVDemo: **Options > Theme**.

### Changed

- `TSharpVisionRuntime.Run` works again after it has returned: the next run starts a driver of its own, with the factory registered at that time, and gets none of the events and commands of the run before. Before, it used the driver that was already shut down. A driver that the application assigned to `TDisplay.driver` itself stays there. See [Lifecycle](docs/architecture/lifecycle-and-ownership.md#one-run-after-another).
- Stream types can be registered and looked up on several threads at once. Before, two threads that created the first view of different types could damage the registry.
- `TSharpVisionConfiguration.RawSections` finds a section and a key in any case, whatever dictionary it was given, as a `.cfg` file does.
- A `TFileDialog` whose wildcard names a directory gives the chosen file in that directory, and its pane shows it. Before, the dialog listed the directory but put the file name behind the working directory, and the pane showed both paths in one.
- In an application with a clipboard editor (`TEditor.clipboard`), text with a NUL character is kept whole there and pasted from there. Before, the system clipboard got the part before the NUL, and paste took that.
- Repeated resizes of the screen no longer distort layouts: views that a smaller desktop squeezed return to their places when it grows again, and a window is not left out of reach beyond the right or bottom edge. A single resize is calculated as before, except that a window is now moved back when the smaller desktop would leave it out of reach.
- Restoring a zoomed window after the desktop changed keeps the window inside the desktop.
- A `GView` runs its 60 Hz timer only while an object in it overrides `GObject.GraphProd`; a static view no longer wakes the application. An object whose drawing depends on time must override `GraphProd`.
- The caret of insert mode is a line at the bottom of the cell and the caret of overwrite mode is a block, on `SDLDriver`, `SDLGpuDriver` and the Windows console. All three used to draw a block in both modes. In styled fields and editors the insert caret is a thin bar at the left of the cell. For `IDriver.SetCursorType`, 100 to 255 is the block and every other value except 0 a line. Behind the end of a text longer than its input line the caret is styled, too. A mode change no longer turns the caret shown at that moment into the insert caret.
- A forced GPU backend that cannot start and a missing monospace font are reported with what was asked for and what to do.
- The tools `svrc`, `svhc`, `svres` and `svdlgdsn` also start on a computer that has only a newer .NET than 10 (`RollForward=Major`).
- SDL drivers say what is missing when one of their native libraries does not load (glibc 2.38 on Linux, the Visual C++ Redistributable on Windows) and that a text driver can be chosen. Before, only the loader's text was shown.
- SDL drivers on Windows: Ctrl + left Alt, and right Ctrl + AltGr, are treated as AltGr, as Windows does. Where the layout has a character for it, only the character arrives and no Alt shortcut. Where it has none, the shortcut of a letter or digit arrives when the key is released or repeats, and Ctrl + left Alt with punctuation types nothing. An AltGr dead accent on a letter or digit key is no Alt shortcut either.
- SDL drivers tell the system where the caret is, so an input method can show its composition and candidates there.
- SDL drivers on Windows no longer run the event loop at full speed while the renderer has work that is asked for every millisecond, such as a frame capture. SDL does not wait when it is asked for a single millisecond.
- SDL drivers on Linux find fonts in subfolders, in `/usr/local/share/fonts`, in the XDG data folders and in `~/.fonts`, whatever the case of the file name, and prefer a regular face when a font is chosen by name (also on macOS).
- SDL drivers no longer leave emoji empty, in cells and in styled text, when the emoji font is one that SDL_ttf opens but cannot draw, such as Noto Color Emoji with the bundled Linux library. The next font or the missing-glyph box is used.
- SDL drivers no longer end the application while it is idle because SDL left an unrelated error text.
- The Terminal driver restores the terminal when SIGTERM or SIGHUP ends the process, also when both arrive together or a handler of the application works for a long time, and when the terminal does not control the process (`setsid`). .NET 10 no longer raises `ProcessExit` for them.
- The Terminal driver also restores the terminal when such a signal arrives while the application starts or ends, and restores at least its settings when nobody reads the terminal. If the driver is held up while it takes the terminal, it no longer sets raw mode right after the signal has given the settings back. After a stop (`kill -STOP` or `kill -TSTP`) and `fg` it takes the terminal again and redraws the screen. One `kill` now also ends a stopped job; before, .NET's own handling of SIGCONT mostly stopped it again.
- SDL drivers on macOS: the window no longer stays black after its edge was dragged slowly. One more frame follows shortly after the last size change.
- SDL drivers on macOS: the first window is centred at its final size and no longer reaches out of a laptop's display.
- SDL drivers on macOS: the left Option key is Alt. Its shortcuts no longer type the character of the keyboard layout as well, for example `ą` with Option+A. The right Option key keeps typing. An application or the environment can choose otherwise; see [Option keys on macOS](docs/drivers.md#option-keys-on-macos).
- SDL drivers on macOS: a held letter repeats. SDL's default opened the accents menu of macOS instead. An application or the environment can choose the menu; see [Held keys on macOS](docs/drivers.md#held-keys-on-macos).
- SDL drivers on macOS say so when they fail to start because the application is not on the main thread. Before, only SDL's "No available video device" was reported.
- `SDLDriver` refuses to pump messages, wait, resize the grid or shut down on another thread than the one that initialized it, as `SDLGpuDriver` does, instead of failing inside SDL.

- Editors copy, cut and paste through the host clipboard also in an application that has no clipboard editor (`TEditor.clipboard`). Before, copy and cut did nothing there and the menu entry for paste stayed disabled. An application with a clipboard editor works as before. A clipboard service that throws no longer ends the application when an editor pastes.
- Backspace in an input line deletes the selected text, as Delete does. Before, it deleted one character and dropped the selection. A line that has just got the focus has its whole text selected, so Backspace empties it. Without a selection nothing changes. Selected text with a NUL character is not copied or cut from an input line, as in an editor that uses the host clipboard, because a system clipboard would lose the rest of it.
- Ctrl with a digit, a punctuation key or Space, and a letter with Command, Windows or Super, no longer type their character, and do not choose an item, label or button of a dialog by its letter either; Ctrl+Space still presses the focused one. AltGr, dead keys and input methods type as before, and a terminal view still receives Ctrl+2, Ctrl+] and Ctrl+`\`. `KeyText.PrintableText` returns empty text for such a chord.
- The Terminal driver no longer puts an invisible byte order mark (U+FEFF) before text that it copies with `wl-copy`, `xclip`, `xsel` or `pbcopy`.
- SDL drivers on macOS report a letter, digit or punctuation key with Command as that key with the Meta modifier and without text. Before, such a chord was not reported at all.
- Trees with many entries at one level are searched, updated and described without restarting at the first entry for each row, so the time no longer grows with the square of their number.
- ANSI driver with the Kitty protocol: Ctrl, Alt and Super with a letter use the letter of the active Latin layout. Before, Ctrl+Z on a German or Czech keyboard arrived as Ctrl+Y.
- ANSI driver on Linux: copying no longer waits for the process that `xclip` or `wl-copy` leaves to serve the clipboard.
- **Security:** the input trace (`TSHARPVISION_TRACE_INPUT=1`) no longer tells what is typed. A key that can type is written with its modifiers only, also by `InputTrace.FormatEvent`. `TSHARPVISION_TRACE_INPUT_TEXT=1` brings the old trace back for diagnosing a keyboard; it contains passwords and says so. See [environment variables](docs/environment-variables.md#tsharpvision_trace_input_text).
- **Security:** an input line that is or once was masked (`TInputLine.PasswordChar`) is written to a stream without its text and positions. The format is the same and old streams are read as before, with the text they hold. An application that kept such a text by writing its dialog to a stream has to store it itself.
- **Security:** a `THistory` beside an input line that hides its text (`TInputLine.PasswordChar`) no longer records that text, and its button is drawn disabled and does not open the list. Before, the text was stored in the shared history list as it was typed and could be shown by every history with the same ID. A line that was masked once stays a secret when a "show password" toggle takes the mask off. Entries that are already in a list are not removed; `THistoryList` lives in memory only, so an application that saved its entries itself should discard those of such a field. A disabled editable `TComboBox` whose field was masked now draws the mask instead of the text.
- Posted work (`TView.Post`, `InvokeAsync`, `RunAsync`) waits while an event put with `PutEvent` has not been read yet. Before, a command put by posted work could replace a command that a handler had forwarded, and one of them was lost. Commands that posted work puts while a view waits in `KeyEvent` or `MouseEvent`, for example during a drag, are handled after the wait instead of being dropped. A wait ends when posted work closes the waiting view; it used to hang. See [asynchronous work](docs/architecture/async-ui.md#ordering-modal-loops-and-shutdown).
- UI automation refuses `Invoke` while an earlier command waits, instead of replacing it, and asks the target again after a button has recorded the history. An open dropdown that was committed or canceled refuses further actions. A tree that changed without `Update` refuses an action on a row it does not know yet, instead of taking its last one. When a tree shows one node object twice, an action takes the row it was asked for and not the first of them.
- A UI automation action that is performed while a command waits no longer lets the application replace that command: what a handler puts during the action is handled right after it.
- UI automation describes group boxes (title as name), input history buttons and their open list (`Expand`, `Collapse`), help pages (heading and links), the file pane and the editor's indicator. Menus are listed at every level, the current item of a list, combo box or table is always among those listed, an empty group at the depth limit is not `Truncated`, and a table row without data says whether it is loading, failed or was not supplied.
- Closing a dialog while the history list of one of its input lines is open no longer fails when the list closes.
- Memory used by many simultaneous `WaitForSettledAsync` callers is given back also when they were canceled.
- A `TTableView` without columns, or whose source has just lost its current row, can be captured by UI automation. Before, the capture failed or listed a row that no longer exists.
- UI automation tells the item under the cursor by the new state `Current`. `Selected` no longer stands for it in check box and radio groups, menus and tables, and `Focused` is set for the current row and column of a focused table.
- A UI automation provider that captures while it is asked to describe a view gets an exception instead of endless recursion.
- **Security:** UI automation does not tell the entries of a masked input line's open history list when an application nests the list in groups of its own window, runs the window itself or captures a part of it alone, nor the choices of a masked combo box nested in its dropdown. Results of actions do not quote the title of such a window.
- `Invoke` on an entry of an open history list takes the entry also when the application's own window nests the list. Before, it reported success and did nothing.
- UI automation tells nothing about a masked input line but its role, label, states and actions, whatever a registered provider reports, and `TMonoSelector` is a radio group with `Select` instead of a check box group with `Toggle`.
- UI automation actions check their target again after the focus has moved, so a list, tree, table, combo box or check box that changes meanwhile is never acted on in the wrong place. `Invoke` on a button activates the button's window first and refuses a disabled command. `SetText` refuses control characters, line breaks and halves of surrogate pairs. Names keep a `~` where the control draws it, for example in file names.

### Removed

- The environment variable `TSHARPVISION_SDLGPU_CONTINUOUS`, which had no effect: the driver always renders on demand. The configuration key `continuous` is still accepted and ignored.

### Compatibility

- The packages stay `net10.0` and work in `net11.0` applications too, including Native AOT and single-file deployment on Windows. .NET 11 on Linux and macOS is a preview. See [Platform support](docs/platform-support.md#net-versions).
- The drivers, CodeEditor, HexView, TableView and Terminal require exactly the version of `TSharpVision` they were built with. Update all packages together. `TSharpVision.Graphics` keeps a minimum version of the core.
- `TSharpVision.Drivers.SDL` now depends on `TSharpVision.Graphics`, also in exactly its own version, and brings it in.
- Public API changes are additive and listed in `PublicAPI.Unshipped.txt`. Package validation compares the nine library packages with released 1.5.0.
- `TScreenChar` grows from 8 to 16 bytes to carry the RGB channels.
- TVF version 1 is frozen for 2.x. See its [version policy](docs/tvf-format.md#version-policy).
- See [Migrating from 1.5 to 2.0](docs/migration-1.5-to-2.0.md).

## 1.5.0

Resource design release: TSharpVision DialogDesigner, a visual text-mode designer for `.trc` resource scripts, ships as the .NET tool `svdlgdsn`, and the resource compiler learns the remaining standard controls. The framework libraries, their public API and the 1.4.0 file formats are unchanged.

### Added

- New .NET tool package `TSharpVision.DialogDesigner`, command `svdlgdsn`: `dotnet tool install --global TSharpVision.DialogDesigner --version 1.5.0`, then `svdlgdsn` or `svdlgdsn app.trc`. It edits dialogs (all twelve control kinds), menu bars, status lines, string tables and constants on a live design surface, with property sheets, tab order, label and scroll-bar links, undo/redo, Try with the real runtime objects and Compile to `.tvr`.
- The `.trc` script is the designer's document. Saving is lossless: text that was not edited (comments, layout, line endings, byte-order mark) is written back unchanged, an edit that would fall inside a commented-out statement is refused with an explanation, and the previous file is kept as `.bak`. Saving, Compile to `.tvr` and Generate C# identifiers replace a file in one rename, keep its permissions, and refuse a read-only or locked file the same way on Windows, Linux and macOS. Dialogs in the `.svd` format of the earlier, unreleased designer can be imported.
- `svdlgdsn --check <script.trc> [<output.tvr>]` opens, validates, compiles and reads back a script without a screen, for scripts and CI; `--help` and `--version` as in the other tools.
- The tool bundles the Console and Terminal drivers, so it starts in a Windows console or a Linux/macOS terminal without configuration; `TSHARPVISION_DRIVER` selects a driver explicitly.
- `svrc` compiles `listbox`, `memo`, `scrollbar`, `inputlong` and `multicheck` controls, validators, control ids, label and scroll-bar links (`link`, `hscroll`, `vscroll`), help contexts, options, event masks, grow and drag modes, and the disabled state, with new diagnostics TRC0210 (unknown control id), TRC0211 (duplicate control id), TRC0212 (invalid attribute) and TRC0213 (undefined help context). Diagnostics carry line and column.

### Compatibility

- Existing `.trc` scripts compile as before; the eight framework translations recompile byte for byte to the committed 1.4.0 `.tvr` files.
- The `svrc` additions are additive. `svhc`, `svres` and the nine library packages are unchanged.
- A release now has thirteen `.nupkg` (nine libraries, four .NET tools) and nine `.snupkg`. `TSharpVision.DialogDesigner` is a new package ID.
- The library public API is unchanged; package validation compares the nine library packages with released 1.4.0.
- `svdlgdsn` is a framework-dependent .NET 10 tool. It bundles the Console and Terminal drivers but not SDL. Its interactive use has been verified in a Windows console; interactive use in real Linux and macOS terminals still needs verification.
- Some lossless-save edits are refused on purpose, for example an edit inside a commented-out statement, instead of rewriting text the designer would otherwise lose.

## 1.4.0

Foundations release: Native AOT applications with an explicitly named driver, window minimization and a window list, asynchronous UI callbacks, and hardened help files. Classic rendering and the 1.3.0 file formats are unchanged.

### Added

- Window minimization, opt-in per window with `wfMinimize`: `TWindow.Minimize`, `Restore`, `IsMinimized` and the overridable `CanMinimize`, the `cmMinimize` command and a minimize gadget on the frame (`TFrame.MinimizeIcon`). A minimized window stays in its desktop with its contents, bounds and zoom state. See [Dialogs and controls](docs/dialogs-and-controls.md#minimized-windows-and-the-window-list).
- Window list: `TWindowListDialog` (with `Run`, `Enumerate`, `ApplyAction` and `StateOf`), `TWindowListEntry`, `TWindowListState` and `cmWindowListMinimize`. It switches to, restores or minimizes a window with the keyboard alone, and its text is translated into all eight built-in languages. The framework binds no key to it.
- Asynchronous UI callbacks: `TView.Post(Action)` and `TView.InvokeAsync` queue work to the UI thread from any thread; `TView.RunAsync` runs an `async` operation whose continuations return to the UI thread and whose token is canceled when the view closes; `TProgram.HandleAsyncFailure` receives failures. Work is delivered one item per loop pass, from modal loops too, and wakes every shipped driver. These members are stable API and need no opt-in. See [Asynchronous work and the UI thread](docs/architecture/async-ui.md).
- `TSharpVisionRuntime.UseDriver(factory, fallback)` names the driver an application starts with. The framework constructs and initializes it when the application starts, disposes it if startup fails, and starts the optional fallback when a GPU driver cannot get a device; discovery does not run. An initialized driver assigned to `TDisplay.driver` still takes precedence.
- `TSharpVisionRuntime.UseConfiguration(configuration)` configures the application from code only: `Configure` and `Run` then apply that configuration and never read a TSharpVision `.cfg` file, so a file beside the executable or in the working directory has no effect. See [Drivers](docs/drivers.md#configuration-from-code-only).
- Native AOT: an application that names its driver with `UseDriver` publishes and runs as a Native AOT executable. Eight of the nine libraries declare `IsAotCompatible` (all but `TSharpVision.Terminal`), and all nine are built with the trim, AOT and single-file analyzers. See [Platform support](docs/platform-support.md#native-aot).
- New sample `samples/TSharpVision.Samples.AotDemo`: menus, Unicode text, dialogs, F1 help from a compiled `.hlp` file and a dialog and strings from a compiled `.tvr` file, with a headless self-check (`--smoke`). The help and resource sources are compiled by `svhc` and `svrc` when the sample is built. It is not packaged.
- TVDemo: **Window > Minimize**, **Window > Window list** (Alt+0) and **Demo > Controls > Async file scan**.

### Changed

- Driver discovery runs only when a driver has to be chosen, and at most once; reading the configuration or setting the window title no longer scans assemblies. The discovery members of `ScreenDriverFactory` are marked `[RequiresUnreferencedCode]`. Without dynamic code (Native AOT, or a `PublishAot` project under `dotnet run`), or in a trimmed application, startup without a named driver reports an error that names `UseDriver` instead of scanning. The package turns discovery off for trimmed and Native AOT publishing (feature switch `TSharpVision.Drivers.ScreenDriverFactory.IsDiscoverySupported`, set by `buildTransitive/TSharpVision.targets`).
- Help: topics with damaged paragraph or cross-reference counts are shown as "no help" or rejected instead of failing or looping; Backspace restores the selected link and scroll position; a link may start a line; the index topic supports keyboard navigation and is listed last in search results; Escape closes help shown modally.
- The TextMate classifier declares the one TextMateSharp property it reads by reflection (`[DynamicDependency]`), so trimming keeps it; when a TextMateSharp version lacks it, lines are treated as complete.

### Compatibility

- All public API changes are additive. Package validation compares all nine library packages with released 1.3.0. The 1.3.0 declarations and the 1.4.0 additions are in `PublicAPI.Shipped.txt`.
- The new `TView.Post(Action)` overload makes `<see cref="TView.Post"/>` ambiguous in XML documentation (CS0419); name the overload, for example `TView.Post(ushort, IInfo?)`.
- Trimmed applications that call `ScreenDriverFactory.CreateScreenDriver` see IL2026; use `TSharpVisionRuntime.UseDriver` instead.
- A `PublishAot` or trimmed project that relied on driver discovery must now call `UseDriver`; the published executable could not discover drivers before either.
- Native AOT is verified on `win-x64`: the Console, Terminal, Null and SDL drivers, TextMate highlighting, HexView, TableView and Graphics were run as Native AOT executables. `win-arm64` was published but not run, and Linux and macOS are not verified. CI publishes and runs the AotDemo self-check as Native AOT on Windows x64.
- A text-driver application configured with `UseConfiguration` and `UseDriver` deploys as one executable on `win-x64`, both as Native AOT and as a self-contained managed single-file executable; help, resource files and the SDL native libraries remain separate files. CI builds such an application from the packed NuGet packages and checks both. See [Platform support](docs/platform-support.md#one-executable).
- Without `UseConfiguration` the `.cfg` files are read as in 1.3.0: `~/.tsvision.cfg`, then `<AssemblyName>.cfg` beside the executable.

## 1.3.0

Unicode text release: text is laid out by user-perceived character (Unicode 16.0 extended grapheme clusters) with East Asian wide, emoji and combining-mark widths, and the editor gains multi-level Undo/Redo, Select All, UTF-16 files and an explicit choice for mixed line endings. TVDemo's Character Map becomes an offline Unicode character browser.

### Added

- `TSharpVision.Text.TextLayout`: allocation-free cluster segmentation and width measurement with Unicode 16.0.0 data (`Measure`, `Fit`, `ColumnAtOffset`, `OffsetAtColumn` with `ColumnBias`, `EnumerateClusters`, `GetCluster`, `UnicodeVersion`), configured by `TextLayoutOptions` (`TabSize`, `AmbiguousIsWide`, `ZeroWidthAsOne`, `TextWidthProfile`). Segmentation uses the .NET runtime's UAX #29 implementation, which does not apply rule GB9c, so Indic conjuncts are two clusters. See [Unicode text and screen cells](docs/architecture/unicode-text.md).
- Cluster screen cells: `TScreenChar.CreateCluster`, `CreateTrail`, `Kind` (`TScreenCellKind` Single, Lead, Trail), `CellWidth` and `GetText`. `TDrawBuffer` writers place clusters and never show half of a wide character at a clip or overlap edge.
- `IDriver.TextCapabilities` (`WideCells`, `ClusterText`, `ColorGlyphs`) reports how faithfully a driver draws clusters. It is a default interface member returning `None`, so existing third-party drivers keep compiling and running; the shipped Console, Terminal and SDL drivers report their capabilities.
- Editor: multi-level Undo/Redo with grouping of contiguous typing and deletion, a saved position (`modified` follows Undo/Redo back to the saved text), `Redo`, `HasUndo`, `HasRedo`, `ClearUndoHistory`, `MarkUnmodified`, `UndoGroupLimit` (default 1000) and `UndoTextLimit` (default 4 MiB). Ctrl+Z undoes; Ctrl+Y and Ctrl+Shift+Z redo (`cmRedo`); Ctrl+A selects all (`cmSelectAll`, `SelectAll`). `NextGraphemeBoundary` and `PrevGraphemeBoundary` expose cluster-aware caret movement, and `FormatLine` with `EditorTextRun` draws attributed runs.
- `TFileEditor` save encoding: `SaveEncoding`, `SaveLegacyEncoding` and `SetSaveEncoding` (by `EditorEncodingKind`, `ILegacyTextEncoding` or `EditorTextEncoding`) select the encoding of the next save. Files that start with a UTF-16 LE or BE byte-order mark are read as UTF-16 and saved back with it (`EditorEncodingKind.Utf16LeBom`, `Utf16BeBom`).
- Mixed line endings: a document loaded with more than one line-ending style asks once, on its first save, which style to write (`edMixedLineEndings`, `EditorLineEndingPromptInfo` with the CRLF/LF/CR counts). Cancelling writes nothing. Assigning `SaveLineEnding` counts as the choice; `IsMixedLineEndingChoicePending` and `ResetMixedLineEndingChoice` expose the state. `TEditorDialogHelper` provides the prompt.
- TVDemo: **Diagnostics > Character Map** is an offline Unicode character browser: a grid or a filtered list with code, glyph and name columns, search by name, CLDR keyword or code point (**F**), Show all (**A**), Go to (**G**) and reference samples (**U**). Names come from an embedded, hash-pinned Unicode 16.0.0 and CLDR 46 database, with no file or network access at run time.
- `resources/licences/THIRD-PARTY-NOTICES.md` (Unicode License v3 for Unicode and CLDR data) is included as `THIRD-PARTY-NOTICES.md` at the root of every package.

### Changed

- Controls, menus, dialogs, list and table views, input lines and the editor measure, align, clip and hit-test by cluster: CJK, emoji, ZWJ sequences and combining marks keep their width, and the caret, selection and deletion move by whole clusters. `TInputLine` password masking shows one mask character per cluster. Text models, public offsets and stream formats stay UTF-16. Setting the AppContext switch `TSharpVision.Text.LegacyCellWidth` (`TextLayout.LegacyCellWidthSwitch`) restores the 1.2 one-cell-per-UTF-16-unit widths; editing still moves by cluster.
- Drivers draw clusters. On the SDL drivers each cluster is shaped with one font, with font fallback and colour emoji; Windows fonts have no flag glyphs, so flags show their letters. On the Console driver, Windows Terminal shows emoji sequences, while conhost shows single emoji in monochrome and the base character of other sequences. The ANSI terminal driver repositions the cursor after every wide or multi-character cluster, so a terminal that measures differently cannot shift the rest of the row.
- `SDLGpuDriver` startup: when the SDL driver is chosen automatically or through the `sdl` alias, and no GPU device can be created or the window cannot be claimed for it, the program starts once with `SDLDriver` and logs the reason to stderr. Naming `SDLGpuDriver` exactly, forcing a GPU backend or using a driver decorator keeps startup strict. Window, font and SDL initialization errors never cause the fallback. If both drivers fail, one `AggregateException` reports both errors.
- The encoding write error explains that nothing was written and suggests Save As with another encoding, such as UTF-8. Save As offers "Keep current" as its first encoding choice.

### Fixed

- The Windows Console driver combines a character outside the Basic Multilingual Plane, which the console delivers as two key records, into one key event with the whole character.

### Compatibility

- All public API changes are additive and are listed in `PublicAPI.Unshipped.txt`. Every 1.2.0 declaration is kept, including `TFileEditor.SaveFile(EditorTextEncoding)`, `SaveAsEncoding` and `TEditorDialogHelper.Install(deskTop, saveAsOptions, saveAsHelpContext)`. Package validation now compares all nine library packages, including `TSharpVision.Graphics`, with released 1.2.0.
- Wider clusters change layout: text that 1.2 drew as one cell per UTF-16 unit (emoji, CJK, combining marks) now takes its Unicode width. Use the `TSharpVision.Text.LegacyCellWidth` switch to keep the 1.2 layout.
- Unicode data notices are shipped with all twelve packages. Borland C++ provenance notices are kept in the repository only and are not packaged. Canonical sources are in `resources/licences/`.

## 1.2.0

Display and graphics release: runtime switching between the Color, BlackWhite and Monochrome palette families, physical palettes and display effects on the SDL GPU driver, and the new optional `TSharpVision.Graphics` package for pixel graphics and images, shown in TVDemo by STYX, a graphics gallery and a live chart. Supporting changes add built-in framework translations with runtime language switching, help search across several help files and a session-only file-dialog directory.

### Added

- `TProgram.SetAppPalette(TProgram.AP)` switches a running program between the Color, BlackWhite and Monochrome logical palette families and repaints the whole program, including buffered and overlapping views and an open modal dialog or dropdown. The family is a logical palette: it changes neither the driver's colours nor the screen mode.
- `TColorDialog.BindLivePalette(livePalette, repaint)` opts in to live preview: Try applies the edits to the running program and can be repeated, OK keeps them, and Cancel, Escape or the close box restore the exact snapshot. Without the call the dialog behaves as before.
- Physical palettes and display effects on `SDLGpuDriver`: palettes `Default`, `Green`, `Amber` and `Grayscale`, effects `Default`, `Scanlines`, `Glow`, `Curvature` and `ShadowMask`. Select them with `[graphics] palette=` and `effect=` (typed `GraphicsDriverConfiguration.Palette` and `Effect`), or at run time through the optional `IPhysicalPaletteDriver` and `IDisplayEffectDriver` interfaces on `TDisplay.driver`; `DisplayPresetNames` holds the common ids.
  - Only the SDL GPU driver implements them. `SDLDriver` always draws `Default`, and the Console, Terminal and Null drivers are unaffected. A driver decorator hides both capabilities unless it forwards them.
  - A physical palette recolours only the 16 text attribute colours; RGBA pixel graphics are never recoloured. It composes with the logical palette family, so a Monochrome program can be shown in Amber.
  - One display effect is active at a time; effects cannot be stacked. Glow, Curvature and ShadowMask need the GPU shader path: on the CPU-composite fallback, or when their GPU resources cannot be created, the frame is shown as `Default` with one warning. Under Curvature, mouse positions follow the warp.
  - An unknown configured id writes a warning naming the supported ids and uses `Default`; `Default` adds no render pass or per-frame allocation.
- Optional pixel graphics capability in core, `TSharpVision.Drivers`: `IPixelGraphicsDriver` (per-owner graphics layers clipped to pixel rectangles), `PixelRect`, `GraphicsPrimitive` (line, filled rectangle, image), `GraphicsImageFilter` (Nearest, Linear), `PixelImage` (an immutable copy of decoded RGBA8888 pixels with straight alpha) and `PixelGraphicsSynchronization`. `SDLGpuDriver` and `SDLDriver` implement it; the Console, Terminal and Null drivers do not.
- New optional package `TSharpVision.Graphics`, which depends only on `TSharpVision`:
  - `GView` keeps a display list of `GObject`s (`GLine`, `GBox`, `GImage`) and `GWindow` hosts one; `GraphicsCanvas` draws lines, rectangles, open or closed polylines, filled and outlined ellipses, filled rectangles and images. `TestPatterns` generates checkerboard, gradient and colour-bar images.
  - `GImage` shows a `PixelImage` fitted (aspect-preserving) or stretched, with nearest or linear filtering and opacity. There are no image codecs: the application decodes PNG, JPEG or other formats to RGBA8888 itself.
  - Clipping is recomputed immediately before every present, so a window, dialog or menu opened over a graphics view is never painted over, not even for one frame. A graphics view submits only to the driver of the program that is presenting, and a fully covered animated view pauses until it is uncovered. Animation timers only post to the UI thread.
  - On a driver without `IPixelGraphicsDriver` the views show fallback text and submit no pixels. The default text ("Pixel graphics need an SDL display driver.") is the framework string `Graphics_Unavailable`, translated in every built-in language and following runtime language switching; a `GView.UnavailableText` set by the application takes precedence.
  - Pixels appear only when the application also references `TSharpVision.Drivers.SDL`. `SDLGpuDriver` draws the primitives in an instanced GPU pass; both SDL drivers upload each `PixelImage` once and cache its texture. Lines use an exact integer formula, so CPU, GPU and SDL renderer output match for opaque pixels; there is no antialiasing.
- TVDemo: **≡ > STYX graphics** (a port of the TVGraph STYX demo), **Graphics gallery** (shapes, transparency, clipping, nearest vs linear images) and **Live chart** (animated polylines and translucent bars). On text drivers each shows an information box. **Options > Framework palette** switches the palette family; with `SDLGpuDriver`, **Options > Physical palette** and **Options > Display effect** apply a preset immediately.
- Built-in framework translations: `TSharpVision` embeds Czech, German, Spanish, French, Italian, Polish and Slovak beside the built-in English. `[localization] language=` selects one when `TSharpVisionRuntime.Run` or `Configure` loads the configuration, before the application is constructed; an optional `tsharpvision_<lang>.tvr` beside the application overrides it, and missing keys fall back to English. `TSharpVisionIntl.UseBuiltInLanguage`, `CreateBuiltInProvider` and `BuiltInLanguages` switch languages at run time. The language is never taken from the operating system.
- Help v2: `THelpCollection` combines several `.hlp` files (the first registration wins for a context), and `TProgram.GetHelpCollection()` supplies it to F1. `THelpCollection.Search` performs case-insensitive, multi-word full-text search over topic bodies with deterministic ranking and results labelled by source; single-file help is searchable too. In the help window, **Alt+S** (`cmHelpSearch`) prompts for words, lists the matching topics and opens one; Backspace returns. Its prompts are translated in every built-in language, and TVDemo adds **Help > Search...**. The `.hlp` formats and `svhc` are unchanged.
- The command-line tools are published as .NET tool packages: `TSharpVision.ResourceCompiler` (`svrc`), `TSharpVision.HelpCompiler` (`svhc`) and `TSharpVision.ResourceTools` (`svres`). Install them with `dotnet tool install --global TSharpVision.ResourceCompiler --version 1.2.0` (and likewise for the other two) or into a local tool manifest. Their command-line syntax is unchanged; each prints its usage with `--help` or `-h` and its version with `--version`.
- File dialogs remember the directory of the last file accepted in an Open dialog for the rest of the session: later file dialogs of the same program start there unless the caller chose a start directory. It is kept in memory only, the working directory is never changed, and Cancel, browsing, rejected names and Save-style dialogs leave it unchanged; a deleted directory falls back to the original start.

### Changed

- `TProgram.SetScreenMode(mode)` applies a nonzero legacy mode: CO80 selects Color, BW80 BlackWhite and Mono Monochrome, together with the matching shadows and markers; `Font8x8` is kept as a logical flag. `SetScreenMode(0)` keeps its 1.1 meaning, refreshing from `TScreen.ScreenMode`. `TDisplay.SetCrtMode` forwards to the driver, and the shipped drivers keep their display mode.
- The `[localization] language` setting, read but not applied in 1.1, now selects the framework translation. An application's own `TSharpVisionIntl.Current` provider still takes precedence.
- TVDemo's desktop state records the active palette family and all three family tables; files saved by earlier versions load as Color. Its accessories and games (ASCII table, Calculator, Calendar, Clock, Puzzle, Tetris) follow the BlackWhite and Monochrome families.

### Fixed

- `TScreen.Suspend` and `Resume` no longer throw `NotImplementedException` while a logical Mono or BW mode is active, for example after `TScreen.ScreenMode = SM.Mono` followed by suspend or disposal; `TScreen.FixCrtMode` and `SetVideoMode` follow the Turbo Vision rules.
- `TProgram.SetScreenMode` repaints the program when the screen size is unchanged.
- `TEditorApp.FileOpen` opens the file when the Open or OK button accepts it, not only after a double-click; the TVIntl and TVTerm samples are fixed the same way.
- The color dialogs of TVDemo and TVTerm preview colours with Try; previously Try had no visible effect.
- `svres` (`validate`, `list`, `show`, `dump`) fails with exit code 1 and a `TRV0001` error for a file that is not a `.tvr`, or whose header, index or a resource entry is truncated or out of range; previously `validate` reported such a file as valid with no resources.
- `svhc` writes the `.hlp` and symbol files only after a successful compilation; a failed compilation leaves existing output files unchanged instead of a partial `.hlp`.

### Compatibility

- All nine library packages and their internal package dependencies use 1.2.0, as do the three tool packages. The public API changes are additive: 1.0 and 1.1 declarations are retained, and package validation uses 1.1.0 as its baseline.
- `TSharpVision.Graphics` is a new package ID in its first release, without a validation baseline. Its only package dependency is `TSharpVision`; `TSharpVision.Drivers.SDL` does not depend on it.
- The three tool packages are new package IDs. Each contains the `TSharpVision` assembly it was built with and declares no package dependencies; they need the .NET 10 runtime.
- `IDriver`, `TScreenChar`, `TColorAttr` and the Borland palette bytes are unchanged. Drivers and decorators do not need to implement the new optional interfaces.

## 1.1.0

Feature release with three new dialog controls, optional driver extension points, consistent keyboard window resizing, and focus, mnemonic and dialog fixes.

### Added

- `TComboBox`: editable and list-only modes, keyboard/mouse dropdown selection, cancellation, selection/text events and parent palette inheritance.
- `TProgressBar`: exact `long` range arithmetic, optional percentage, explicit indeterminate activity steps and disabled rendering. Use `TView.Post` for UI-thread progress updates.
- `TGroupBox` and `TGroupBoxTitleAlignment`: optional frame, aligned titles, content clipping, nested containers and Tab/Shift+Tab navigation. Child coordinates remain group-local.
- Optional driver extension points: `IEventLoopObserver` observes empty-input passes on the UI thread; `IDriverDecorator` wraps and owns the selected uninitialized backend; `IGridSizeDriver` requests a character grid on both SDL drivers. `TEventQueue.WakeEventLoop` wakes the event loop without posting input. The assembly-qualified `TSHARPVISION_DRIVER_DECORATOR` setting opts into decoration and disables backend fallback.
- TVDemo examples for the new controls, a palette gallery, character map, Open/Save filename selection (Save does not write), Change Directory, input/message boxes, validated inputs and multiline memos, plus control documentation, composition examples and refreshed help and keyboard guidance.

### Changed

- TVDemo's Demo menu is organized into Dialogs, Controls, and Views and tools.
- Keyboard window resizing uses Shift+arrow in move/resize mode consistently across SDL, Win32 Console and ANSI/Kitty input.
- History and directory-tree views use Unicode glyphs. Directory selection keeps its text caret hidden and updates horizontal scrolling with the viewport.

### Fixed

- SDL keypad digits and decimal input are paired with text from the same event drain, preventing navigation followed by an extra character on macOS. Without text, NumLock-off navigation is preserved; operators and keypad Enter are unchanged.
- Group-box mnemonics reach eligible sibling and nested controls, focus their owner chain, and retain the focused group's priority. Re-entering a group restores its current child; visibility changes preserve an eligible current child.
- Focus navigation and label/cluster mnemonics respect `ofValidate`, including nested group boxes. A refused cluster mnemonic does not toggle its item. `TGroup.SelectNext` and `TView.Select` retain their nonvalidating semantics.
- Hidden or disabled default buttons, including those in hidden or disabled groups, no longer respond to Enter. Hidden button, label and cluster mnemonics are ignored; labels no longer focus hidden linked controls.
- Live palette edits invalidate nested buffered views; the status line uses its sixth palette role. Cancel/Close mnemonics are corrected in dialogs and TVDemo.
- File dialogs filter wildcard filenames and handle drive roots correctly; TVDemo's file-viewer Open workflow works again.
- History dropdowns use the linked input's focus and disabled state when rendering, and disabled history/input controls do not open the dropdown.
- `TProgram` discards its unread pending event on shutdown/disposal and ignores later `PutEvent` calls on that instance. Events belonging to another running program and nested modal delivery are preserved.

### Compatibility

- All eight packages and their internal package dependencies use 1.1.0. Existing 1.0 public declarations are retained, and packages are validated for binary compatibility with 1.0.0.
- The three new controls are constructed programmatically and do not support object streaming. Existing applications do not need to implement the optional driver interfaces.

## 1.0.0

First stable release of TSharpVision. It contains everything in the 1.0.0 release candidates below, and the public
API baseline of all eight packages is now shipped, with no pending Unshipped entries. Changes since 1.0.0-rc.4:

### Keyboard and input

- Added a cross-platform Meta modifier: `Keys.kbMetaShift` (0x0100) in `controlKeyState` represents Command on macOS,
  the Windows key and Linux Super. It combines with Shift, Ctrl, Alt and the lock states; there is no separate Meta
  key-code family, so Meta+F5 is `kbF5` and Ctrl+Meta+F5 is `kbCtrlF5`, each with the full modifier state. Existing
  key codes, masks and the Alt > Ctrl > Shift key-code precedence are unchanged.
- Added `KeyboardCapabilities.StandaloneMetaTransitions`: a driver that advertises it reports Meta presses and
  releases on their own as `evModifierChanged`.
- SDL: left and right GUI keys (Command / Windows / Super) set `kbMetaShift`, including standalone transitions, on
  both `SDLDriver` and `SDLGpuDriver`.
- ANSI terminal: an xterm/CSI modifier parameter with the Meta bit (8), including SS3 function keys, and Kitty's
  Super modifier set `kbMetaShift`; with the full Kitty protocol, standalone Super transitions are reported too.
  ESC-prefixed text is still Alt, and Kitty's separate Hyper and Meta modifiers are not mapped. The Win32 console
  reports no Meta state.
- The opt-in input trace is enabled by `TSHARPVISION_TRACE_INPUT=1`, as documented (the mixed-case name it read
  before is still accepted), and always writes `tsharpvision-input-trace.log`, in lowercase, in the working directory.

### SDL

- Both SDL drivers render at the display's native pixel density (Retina / HiDPI). Glyphs are rasterised at the
  configured font size times the density, and box drawing, shading, cursor and underline are drawn at drawable
  resolution, so text and frames are sharp instead of being magnified from a 1× surface. The column/row grid, window
  size in points and the meaning of `fontSize` are unchanged.
- When the window's pixel density changes, for example on a display with a different scale, the drivers
  re-rasterise glyphs without a restart; mouse positions are converted from window coordinates to cells at the
  current density.
- Mouse-wheel and trackpad scrolling follow the operating system's scrolling preference, such as macOS natural
  scrolling, vertically and horizontally. Previously, the SDL drivers reversed the direction whenever SDL reported a
  flipped device. Both drivers share the same wheel translation; scrolling speed is unchanged.
- Environment variables are documented in `docs/environment-variables.md`. `TSHARPVISION_SDL_VSYNC` now accepts its
  values in any case, `TSHARPVISION_DRIVER` ignores surrounding whitespace, and the SDL headless switch is spelled
  `TSHARPVISION_NO_SDL` (the mixed-case name is still accepted).

### Driver selection

- Driver selection is the same for `TSHARPVISION_DRIVER` and `[driver] name`: `sdl` selects `SDLGpuDriver`, and
  `console` and `terminal` select the platform's native text driver (`Win32ConsoleDriver` on Windows,
  `AnsiTerminalDriver` on Linux and macOS), so one configuration file works on every OS. Exact driver names select
  exactly that driver. Automatic selection now prefers `SDLGpuDriver` over `SDLDriver`; `SDLDriver` stays available
  by name.

### Samples

- TVDemo: Diagnostics > Function keys shows which of F1–F10 arrive with no modifier, Shift, Ctrl, Alt/Option and
  Cmd/Meta on the active driver, with live event details, so a terminal's keyboard limits are easy to see.

## 1.0.0-rc.4

- TFrame: fix title rendering at very small widths, including bounds safety and Unicode surrogate-safe truncation.
- TMenuView: fix menu command enable/disable synchronization, including broadcasts and initial state refresh when opening menus.
- SDL: share cell-sized glyph masks between the 2D renderer and GPU shader/CPU-composite paths, preserving Czech accents and descenders with consistent baselines, colors and cell geometry.
- SDL: add `[graphics] fontFit=Condense|Uniform`, defaulting to Condense. Uniform measures one common ordinary-text size using the complete Czech uppercase/lowercase repertoire; rare compatibility letters and exceptional Unicode outliers retain individual fitting.
- Configuration: add public `TSharpVision.Config.FontFitMode` and `GraphicsDriverConfiguration.FontFit` get/init, with programmatic configuration, case-insensitive cfg values and user/application precedence. Invalid cfg values report a clear error.
- SDL GPU: declare the glyph fragment shader atlas sampler in shadercross metadata, correcting Vulkan initialization while preserving the D3D12 path and existing shader resources.
- SDL: disable the synthetic quit following the last native window close, retaining genuine OS quit events, application veto/confirmation and graceful cleanup.
- Modified TVDemo editors now display the standard Save/Discard/Cancel confirmation, including during application shutdown.
- Canceling application shutdown after an earlier Don't Save choice no longer leaves unsaved documents incorrectly marked clean.

## 1.0.0-rc.3

- `TButton` draws its shadow cells on the owner's surface background (owner palette entry 1), keeping the shadow
  role's foreground. Buttons on a blue, cyan or custom-palette parent no longer show gray cells beside and below the
  face; standard gray dialogs render identically.
- Dialog controls (buttons, clusters, input lines, history, lists) now resolve their colors inside a plain `TWindow`:
  the blue, cyan and gray window palettes gained entries 9–32 that reuse existing application roles, instead of
  rendering the error attribute. Entries 1–8 and `TDialog` are unchanged; `TWindow.GetPalette()` now has 32 entries.

## 1.0.0-rc.2

- Added optional `IIdleWaitDriver` support and the protected `TProgram.GetIdleWaitTimeout()` extension point:
  idle loops wait for input, posted work or application deadlines, including in modal dialogs and menus.
  Applications with periodic `Idle()` work should override the deadline hook; continuous invocation is no longer promised.
- Fixed quit and shutdown wakeups during modal execution and kept SDL GPU resources alive until the render worker stops.
- Fixed blank screens after unchanged-size resize notifications, redundant console resize handling, and flicker when reordering views.
- Reduced driver discovery overhead by inspecting assembly metadata before loading unrelated libraries.
- Made editor saves replace the destination only after writing succeeds, preserving existing files on encoding/write failures,
  and fixed saving Unicode surrogate pairs split by the editor's gap buffer.
- Fixed standalone Escape timing, bounded malformed terminal mouse input, and prevented control characters in cells from injecting terminal commands.
- Released HexView and TableView read cancellation resources after completion while keeping active request tokens valid during shutdown.

## 1.0.0-rc.1

- First release candidate for TSharpVision 1.0; feature-frozen for 1.0.
- Public API baseline frozen for 1.0, with no pending Unshipped API entries.
- Scoped the POSIX controlling-terminal assertion to Linux and clarified the macOS behavior.

## 0.1.0-preview.4

### Keyboard and input

- Normalize keypad events to their text, Enter or navigation actions while preserving the physical identity in
  `KeyDownEvent.keypadKey`; applications can customize this through `TProgram.NormalizeKeyEvent` and `KeypadKeys`.
- Fixed duplicate keypad `+` and `-` text on SDL and unwanted characters from Ctrl+Shift+Insert / Delete.
- `TInputLine` copies, cuts and pastes through `ClipboardService.Current`: Ctrl+C / Ctrl+Insert, Ctrl+X / Shift+Delete
  and Ctrl+V / Shift+Insert. Pasted text becomes one line and is cut to the line's capacity; a masked line
  (`PasswordChar`) copies nothing.
- Fixed `TInputLine` deleting the selection twice when a typed character of two UTF-16 units replaced it.

### Editor

- Added Shift selection, Ctrl+Home / End navigation and Ctrl+Backspace / Delete word deletion, including selections
  and undo; restored Ctrl+Insert, Shift+Insert and Shift+Delete clipboard shortcuts.
- Fixed word navigation past the end of a full document buffer.

### Code editor and syntax (`TSharpVision.CodeEditor`)

- Added TOML highlighting and expanded filename detection for XML, environment and TOML files.
- Detect JSON, XML and YAML content when the filename does not identify a language.
- Added `ISyntaxService.GetLanguages()` and `SyntaxLanguageInfo` for language selection, including aliases and file names.
- Added registration and discovery of custom syntax languages, using application classifiers or TextMate grammars.

### Views

- Fixed a group that was hidden and shown again being drawn from the image it had before it was hidden. A group
  resized while hidden could throw `ArgumentOutOfRangeException` from `TView.WriteBuf` or show a garbled image; one
  whose content changed while hidden showed the old content.
- `MsgBox.MessageBox` sizes its dialog to the message and buttons instead of always using 40×9 cells, so longer or
  multi-line messages are no longer cut off. A message that fits 40×9 looks as before; a larger one grows up to the
  host's size. CRLF and CR line breaks in message-box text are treated as line breaks. `MessageBoxRect` keeps the
  caller's bounds.

### Diagnostics

- Keep raw keypad identities visible in TVDemo Keyboard Diagnostics and the cross-driver keyboard diagnostics tool.

### Documentation

- Updated input routing and editor documentation for keypad normalization, editing shortcuts and custom languages.

## 0.1.0-preview.3

### Keyboard and input

- The numeric keypad has its own key identities: `kbKeypad0`–`kbKeypad9`, `kbKeypadDecimal`, `kbKeypadDivide`,
  `kbKeypadMultiply` and `kbKeypadEnter`, alongside the existing `kbGrayMinus` and `kbGrayPlus`. `kbNumLock` identifies
  the NumLock key; `kbNumState` still reports the lock state.
- `KeyboardCapabilities.DistinctNumericKeypad` tells whether the active driver can report those identities. The console
  and SDL drivers do; the ANSI terminal driver does once the Kitty protocol reports all keys, and otherwise keeps
  reporting keypad keys as their main-keyboard aliases.
- Unicode text stays separate from the legacy key identity. A key that only types a non-ASCII character arrives with
  its `text` and `keyCode` 0, instead of a code derived from the character. This fixes Czech QWERTY and similar
  layouts, where keys such as `ě` or `č` were reported as Esc, Enter or other unrelated keys.
- SDL: a key release carries the identity of its press, and a text-only key no longer gets an invented one.
- AltGr / Right Alt: a text-producing combination yields its text, not an Alt or Ctrl shortcut.
- Kitty keyboard protocol: text comes only from the associated text the terminal reports; keys without a legacy
  identity, keypad keys and their repeats and releases are decoded consistently.
- Console: releasing a dead key no longer reports its accent character as a key identity.
- ANSI terminal: the Linux console sequences for F1–F5 are decoded.

### Diagnostics

- New developer tool `TSharpVision.Diagnostics.Keyboard` checks key identity, text, modifiers and event order on the
  console, SDL renderer, SDL GPU and terminal drivers. It has US English and Czech QWERTY profiles and four input
  sources: a person at the keyboard, native event injection, Windows scan-code injection through the real layout, and
  a PTY for the terminal driver.
- TVDemo: a Keyboard Diagnostics dialog shows live key events and a numeric keypad that follows the driver's
  capabilities; the Mouse Diagnostics dialog draws the buttons and wheel.

### Documentation

- [Input and event routing](docs/architecture/event-model.md) describes the keyboard semantics: event kinds, identity
  versus text, releases, AltGr, keypad identities, capabilities and terminal limits.
- [Diagnostics](docs/diagnostics.md) covers the keyboard and SDL glyph tools.

## 0.1.0-preview.2

### Breaking API corrections

- Terminal widget, emulator and session APIs now belong to `TSharpVision.Terminal`. The old core terminal API, including its streamable widget and raw key map, is removed without compatibility shims.
- Terminal sessions now send `ReadOnlyMemory<byte>` and deliver output through `TerminalOutputEventArgs.Data` rather than strings. The redesigned API uses the extension package's terminal types; `SendTextAsync` encodes UTF-8 text.

- `Keys.kbF11` changed from `0x5700` to `0x8500`, and `Keys.kbF12` from `0x5800` to `0x8600`. The old values were also
  the codes of Shift+F4 (`kbShiftF4`) and Shift+F5 (`kbShiftF5`), so those keys could not be told apart.
- `Keys.kbSpace` changed from `0x0034` to `0x0020`. The old value was the key code of a typed `4`; every driver reports
  Space as `0x0020`.
- These are `const` fields, which C# copies into the assemblies that use them. Rebuild anything compiled against an
  earlier preview or local package; otherwise its F11, F12 and Space bindings keep the old values.

### Changed behavior

- Keyboard: a function key pressed with several modifiers reports the code of the highest-precedence one — Alt, then
  Ctrl, then Shift — on every driver; `controlKeyState` carries the full combination.
- `TEditor`: the buffer is LF-only. `LineStart`, `LineEnd`, `NextLine` and drawing no longer treat a CR as a line
  break, matching `CountLines` and the LF normalization of `TFileEditor` and clipboard paste. A CR inserted through the
  API is an ordinary character, drawn blank.

### Fixes

- ANSI terminal: modified F1–F4, Shift+Tab, Shift+Insert / Shift+Delete and Alt+Backspace are decoded; 
- SDL: Ctrl+Enter, Ctrl/Alt+Backspace and keypad Enter are reported.
- `KeyText.PrintableText` no longer treats DEL (0x7F, the low byte of `kbCtrlBack`) as text, so Ctrl+Backspace no
  longer inserts a DEL character in `TEditor` or `TInputLine`.
- Resource compiler: `Shift+`, `Ctrl+` and `Alt+` `F11` / `F12` key names.

## 0.1.0-preview.1

First public preview candidate. The core framework provides Turbo Vision-style windows, dialogs, menus, editors, resources, help, and keyboard interaction, with restored compatibility behavior for classic Turbo Vision applications.

The package family includes Windows console, ANSI terminal, and SDL3 graphical drivers; TextMate-based code editing; paged hexadecimal and table views; and ConPTY/POSIX child-process terminal sessions. The packages target .NET 10. APIs and behavior may change during the preview series.
