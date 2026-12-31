# T# Vision

**Turbo Vision, reimagined for modern .NET.**

[![CI](https://github.com/lubomirklimes/TSharpVision/actions/workflows/ci.yml/badge.svg)](https://github.com/lubomirklimes/TSharpVision/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/TSharpVision.svg)](https://www.nuget.org/packages/TSharpVision)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

## Write once. Run anywhere.

Run the same application in a text-mode console or terminal, or in a graphical window with modern themes — without changing your UI code.

T# Vision is a UI framework for C# and .NET, with Turbo Vision-style windows, dialogs, menus, editors and keyboard-driven interaction. Views draw into a grid of character cells, and the driver you choose displays it: in a native Windows console, an ANSI terminal on Linux/macOS, or an SDL graphical window.

![TVDemo in an SDL window, switching between the themes Classic, Modern Light and Modern Dark: a code editor, a file dialog, a dialog with checkboxes, radio buttons and a list, and progress bars](docs/images/tvdemo-themes.gif)

*TVDemo with `SDLGpuDriver`: the same windows in the built-in themes Classic, Modern Light and Modern Dark, switched while it runs.*

TSharpVision's own code is [MIT licensed](LICENSE). Historical Borland C++ provenance is documented in the [Borland notice](resources/licences/BORLAND-TURBO-VISION-NOTICE.md); the [third-party notices](resources/licences/THIRD-PARTY-NOTICES.md) cover the embedded Unicode data and the native libraries in the TVDemo archives.

## Why T# Vision?

- **Keyboard-first, classic UI.** Overlapping windows, menus, a status line, dialogs, hotkeys and mnemonics, with mouse support where the host provides it. Familiar concepts such as owner/group routing, commands and palettes are kept; see [Turbo Vision compatibility](docs/compatibility/turbo-vision-compatibility.md) for what is and is not promised.
- **Modern C# and .NET.** Targets `net10.0`, uses Unicode text and managed ownership, and tracks nullable-annotated public APIs against a public API baseline.
- **One application, several drivers.** Console, ANSI terminal and SDL drivers render the same cell grid, and core includes a headless `NullDriver`.
- **Composable controls.** Input lines, list boxes, checkboxes and radio buttons, history lists, file and directory dialogs, message and input boxes, and editors. Among them are [`TComboBox`](docs/views/combo-box.md), [`TProgressBar`](docs/views/progress-bar.md) and [`TGroupBox`](docs/views/group-box.md).
- **Customizable look.** Palette-based colors with Color, black-and-white and monochrome families that a running program can switch, a color dialog for live palette edits, and font and font-fitting settings for the SDL drivers. `SDLGpuDriver` adds [physical palettes and display effects](docs/views/display-presets.md) such as amber phosphor or scanlines, and in 2.0 [themes](docs/styled-themes.md) that draw windows and controls with shapes, shadows and proportional fonts.
- **Optional extensions.** A TextMate-based code editor, paged hex and table views, a terminal widget with ConPTY, POSIX PTY and pipe sessions, and [pixel graphics and image views](docs/graphics/image-preview.md) drawn by the SDL drivers.
- **Unicode text.** Text is laid out by user-perceived character with Unicode 16.0 widths: CJK and emoji take two cells, combining marks and ZWJ sequences stay one character, and the editor has multi-level Undo/Redo. How faithfully emoji and sequences are drawn depends on the driver and terminal; see [Unicode text](docs/architecture/unicode-text.md).
- **For your users.** Framework texts in [eight languages](docs/localization.md), context [help](docs/views/help-search.md), [key bindings](docs/architecture/event-model.md#key-bindings), and dialogs and menus from [resource files](docs/tools.md#a-dialog-from-a-resource-file).
- **Testable.** `NullDriver` runs an application without a screen, and [UI automation](docs/architecture/automation.md) finds its controls, acts on them and waits for the result.
- **Easy to deploy.** [Native AOT and one-file applications](docs/platform-support.md#native-aot), and [configuration from code only](docs/drivers.md#configuration-from-code-only) when no `.cfg` file should count.

## One framework, multiple drivers

| Driver | Package | Where it runs |
|---|---|---|
| `Win32ConsoleDriver` | `TSharpVision.Drivers.Console` | An attached Windows console, including Windows Terminal |
| `AnsiTerminalDriver` | `TSharpVision.Drivers.Terminal` | Interactive UTF-8 Linux/macOS terminals with xterm-style ANSI support |
| `SDLDriver` / `SDLGpuDriver` | `TSharpVision.Drivers.SDL` | A desktop window on Windows, Linux or macOS, using SDL3's renderer or GPU path |
| `NullDriver` | `TSharpVision` | Headless, with no interactive input |

Windows x64 is the supported desktop platform. Linux x64 and macOS on Apple Silicon are a preview; other systems are untested.

Behavior is not identical everywhere: available keys, modifiers and mouse reports depend on the host and terminal emulator, and SDL needs a display, native runtime assets and a usable monospace font. `SDLGpuDriver` is the preferred SDL driver; when it is chosen automatically (or through the `sdl` alias) and no GPU device or swapchain can be created, the application starts with `SDLDriver` instead. Naming `SDLGpuDriver` exactly keeps it strict. [Drivers](docs/drivers.md) explains selection and limits, and [Platform Support](docs/platform-support.md) has the details for each system.

On macOS, the SDL drivers render at the display's native Retina resolution and report Command as the Meta modifier (`kbMetaShift`). In a terminal, which modifier and function-key combinations arrive depends on the emulator: terminals that support the Kitty keyboard protocol, such as iTerm2, can report more than Apple Terminal, which cannot send every combination distinctly.

## See it in action

The repository includes sample applications you can run from a clone with the .NET 10 SDK:

| Sample | What it shows |
|---|---|
| [TVDemo](samples/TSharpVision.Samples.TVDemo) | The main showcase: dialogs and controls, file dialogs, palettes and display presets, a character map, the code editor, hex and table views, terminal windows, help search, pixel graphics (STYX, a graphics gallery and a live chart), diagnostics and small games (all drivers) |
| [TVEdit](samples/TSharpVision.Samples.TVEdit) | A standalone multi-window text editor built on `TEditorApp` (Console and Terminal drivers) |
| [TVTerm](samples/TSharpVision.Samples.TVTerm) | Terminal windows hosted on a T# Vision desktop, using the Terminal extension (all drivers) |
| [TVIntl](samples/TSharpVision.Samples.TVIntl) | Localization with string resources, runtime language switching and explicit file encodings (Console and Terminal drivers) |
| [AotDemo](samples/TSharpVision.Samples.AotDemo) | A Native AOT application: explicit driver registration, Unicode text, dialogs, compiled help and resources, and a headless self-check (`--smoke`) |

```shell
dotnet run --project samples/TSharpVision.Samples.TVDemo
```

TVDemo opens an SDL window: its `TSharpVision.Samples.TVDemo.cfg` says `[driver] name=sdl`. For the console or terminal write `name=console` there, or set `TSHARPVISION_DRIVER=console`. Run it and the other samples from an interactive console or terminal, not an IDE output pane.

## Quick Start

In a Windows console, create a project and install the Console driver:

```shell
dotnet new console -n HelloTSharpVision -f net10.0
cd HelloTSharpVision
dotnet add package TSharpVision.Drivers.Console
```

Replace `Program.cs` with:

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers.Console;

TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
return TSharpVisionRuntime.Run(() => new HelloApp(), "Hello TSharpVision");

sealed class HelloApp : TApplication
{
    public HelloApp()
    {
        var window = new TWindow(new TRect(2, 2, 52, 10), "Hello", Views.wnNoNumber);
        window.Insert(new TStaticText(new TRect(2, 2, 46, 4),
            "Hello from TSharpVision! Alt+X exits."));
        DeskTop!.Insert(window);
    }
}
```

Run `dotnet run`. You should see a window with a greeting; press **Alt+X** to exit. Use an interactive console, not an IDE output pane or redirected input/output. For Linux/macOS or a graphical window, take the package and the driver from the table in [Getting Started](docs/getting-started.md#choose-the-driver), which also shows a menu, a status line and dialogs.

## Requirements

Use the **.NET 10 SDK** or a newer one to build your application and the matching runtime to run it framework-dependent. Building this repository with a newer SDK also needs the .NET 10 runtime. The packages target `net10.0` and work in `net11.0` applications as well. Console needs an attached Windows console and Terminal an interactive Linux/macOS terminal. SDL needs a desktop display and a monospace font, the Microsoft Visual C++ Redistributable on Windows, and glibc 2.38 or newer on Linux. See [Platform Support](docs/platform-support.md).

## Packages

| Package | Purpose |
|---|---|
| `TSharpVision` | Core framework; includes a headless NullDriver |
| `TSharpVision.Drivers.Console` | Runs the application in a Windows console |
| `TSharpVision.Drivers.Terminal` | Runs the application in a Linux/macOS terminal |
| `TSharpVision.Drivers.SDL` | Runs the application in a desktop window (SDL3) |
| `TSharpVision.CodeEditor` | Syntax-aware code editor components using TextMate grammars |
| `TSharpVision.HexView` | Paged read-only hexadecimal view over a byte source |
| `TSharpVision.TableView` | Paged read-only table view over a row source |
| `TSharpVision.Terminal` | A terminal inside a window of the application: widget, emulator and byte-stream sessions, including ConPTY and POSIX PTY |
| `TSharpVision.Graphics` | Pixel graphics views, shapes and decoded RGBA images, drawn by the SDL drivers; and [TVF bitmap fonts](docs/tvf-format.md): read, create, check and save them, without SDL |

The command-line tools are .NET tool packages: `TSharpVision.ResourceCompiler` (`svrc`, `.trc` to `.tvr`), `TSharpVision.HelpCompiler` (`svhc`, help text to `.hlp`), `TSharpVision.ResourceTools` (`svres`, `.tvr` inspection) and `TSharpVision.DialogDesigner` (`svdlgdsn`, a visual designer for `.trc` resources in the terminal). New in 2.0 are two designers with a window: `TSharpVision.ThemeDesigner` (`svtd`, [themes](docs/theme-designer.md)) and `TSharpVision.FontDesigner` (`svfd`, [TVF bitmap fonts](docs/tvf-format.md), also from the command line). Install one with `dotnet tool install --global TSharpVision.ResourceCompiler --version 1.5.0` (the two new ones with `--version 2.0.0-rc.1`), or into a local tool manifest; see [Command-line tools](docs/tools.md).

Install one driver package; it brings in `TSharpVision` transitively, including the public core APIs used in the Quick Start. A separate core reference is only needed for a core-only/headless application or when intentionally managing its version directly.

Stable version: **1.5.0**. Release candidate: **2.0.0-rc.1**. All fifteen packages (nine libraries and six .NET tools) share one version, and an application uses the same one for all of them. NuGet installs the stable version unless a prerelease is named:

```shell
dotnet add package TSharpVision.Drivers.Console --version 2.0.0-rc.1
```

2.0 adds key bindings, exact RGB cell colours, TVF bitmap fonts and the themes Modern Light and Modern Dark beside the classic look. The SDL drivers can also [exchange files with other applications by drag and drop](docs/drag-and-drop.md) and show [an icon of the application](docs/application-icon.md). UI automation and the format of own themes are preview APIs. An application for 1.5 normally compiles without a change; [Migrating from 1.5 to 2.0](docs/migration-1.5-to-2.0.md) says what to look at and [which APIs may still change](docs/migration-1.5-to-2.0.md#preview-apis). See the [changelog](CHANGELOG.md) for all changes.

## Documentation

- [Documentation index](docs/README.md)
- [Getting Started](docs/getting-started.md)
- [Drivers](docs/drivers.md), [configuration files](docs/drivers.md#configuration-files) and [environment variables](docs/environment-variables.md)
- [Dialogs and controls](docs/dialogs-and-controls.md)
- [Editors](docs/editors/editor-architecture.md), [terminal widget](docs/terminal/terminal-widget.md), [hex and table views](docs/views/paged-views.md)
- [Themes](docs/styled-themes.md), [theme deployment](docs/theme-deployment.md) and the [Theme Designer](docs/theme-designer.md)
- [TVF bitmap fonts](docs/tvf-format.md) and the [Font Designer](docs/font-designer-tutorial.md)
- [Asynchronous work](docs/architecture/async-ui.md) and [UI automation](docs/architecture/automation.md)
- [Localization](docs/localization.md) and [help](docs/views/help-search.md)
- [Platform Support](docs/platform-support.md)
- [Command-line tools](docs/tools.md): `svrc`, `svhc`, `svres`, `svdlgdsn`, `svtd` and `svfd`
- [Troubleshooting](docs/troubleshooting.md)
- [Changelog](CHANGELOG.md)

## Contributing

Bug reports, ideas and pull requests are welcome. When reporting a problem in an [issue](https://github.com/lubomirklimes/TSharpVision/issues), include your OS, driver and terminal or display. The [contributing guide](docs/contributing.md) covers public API rules and validation commands. If T# Vision is useful to you, a star helps others find it.

## License

TSharpVision's original project work uses the [MIT License](LICENSE).
