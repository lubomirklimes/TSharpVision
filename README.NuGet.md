# T# Vision

T# Vision is a text-mode UI framework for .NET inspired by Borland Turbo Vision. Build keyboard-driven applications with windows, dialogs, menus and controls, using a Windows console, Linux/macOS terminal, or SDL desktop driver.

## Install

Add one driver package. It brings in the core of its own version:

- `TSharpVision.Drivers.Console` — Windows console
- `TSharpVision.Drivers.Terminal` — interactive ANSI terminal on Linux or macOS
- `TSharpVision.Drivers.SDL` — SDL desktop window on Windows, Linux or macOS

```shell
dotnet add package TSharpVision.Drivers.Console
```

This installs the latest stable version. A prerelease is installed only when it is named:

```shell
dotnet add package TSharpVision.Drivers.Console --version 2.0.0-rc.1
```

Use the same version for all TSharpVision packages of a project. The core package `TSharpVision` alone is enough for an application without a screen, such as a test.

The packages need .NET 10 or newer. The SDL driver also needs the Microsoft Visual C++ Redistributable on Windows and glibc 2.38 or newer on Linux; the core and the other drivers do not. Windows x64 is the supported desktop platform. Linux x64 and macOS on Apple Silicon are a preview; other systems are untested. See [platform support](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/platform-support.md).

## Quick start

This minimal Windows Console application opens a window; **Alt+X** exits.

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
        window.Insert(new TStaticText(new TRect(2, 2, 46, 4), "Hello from T# Vision! Alt+X exits."));
        DeskTop!.Insert(window);
    }
}
```

Run `dotnet run` in an attached Windows console. [Getting started](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/getting-started.md) goes on with a menu, a status line and dialogs, and shows the other drivers.

## Packages

| Package | Purpose |
|---|---|
| `TSharpVision` | Core UI framework; includes a headless driver and [UI automation](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/architecture/automation.md) for tests |
| `TSharpVision.Drivers.Console` | Runs the application in a Windows console |
| `TSharpVision.Drivers.Terminal` | Runs the application in a Linux/macOS terminal |
| `TSharpVision.Drivers.SDL` | Runs the application in a desktop window |
| `TSharpVision.CodeEditor` | Syntax-aware code editor, `TCodeEditor` and `TCodeWindow`: [editors](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/editors/editor-architecture.md) |
| `TSharpVision.HexView` | Read-only hexadecimal viewer, `THexView`: [paged views](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/views/paged-views.md) |
| `TSharpVision.TableView` | Paged table viewer, `TTableView`: [paged views](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/views/paged-views.md) |
| `TSharpVision.Terminal` | A terminal inside a window of the application, `TTerminal`: [terminal widget](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/terminal/terminal-widget.md) |
| `TSharpVision.Graphics` | Pixel graphics views and images, and TVF bitmap fonts (below) |

## Pixel graphics and bitmap fonts

`TSharpVision.Graphics` depends only on the core package. `GWindow` hosts a `GView` display list of lines, shapes and images; `GImage` shows a `PixelImage` fitted or stretched, with nearest or linear sampling. It accepts decoded RGBA8888 pixels, not PNG, JPEG or WebP files: the application decodes them.

- `TSharpVision.Graphics` alone, or on the Console, Terminal and Null drivers: the views show a text fallback message instead of pixels.
- `TSharpVision.Graphics` + `TSharpVision.Drivers.SDL`: `SDLGpuDriver` and `SDLDriver` draw the pixels.

See [showing an image in a window](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/graphics/image-preview.md).

From 2.0 the package also reads, creates, checks and saves [TVF bitmap fonts](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/tvf-format.md), without SDL and without a window. The SDL drivers can use such a font, and so can a theme.

## Command-line tools

The resource compiler, help compiler, resource inspector and the designers are .NET tool packages:

| Package | Command | Purpose |
|---|---|---|
| `TSharpVision.ResourceCompiler` | `svrc` | Compiles `.trc` resource scripts into `.tvr` files |
| `TSharpVision.HelpCompiler` | `svhc` | Compiles help source text into `.hlp` files |
| `TSharpVision.ResourceTools` | `svres` | Lists, shows, dumps and validates `.tvr` resources |
| `TSharpVision.DialogDesigner` | `svdlgdsn` | Designs `.trc` dialogs, menus, status lines and string tables in the terminal |
| `TSharpVision.ThemeDesigner` | `svtd` | Edits themes (`theme.json`) with a live preview, in a desktop window. New in 2.0 |
| `TSharpVision.FontDesigner` | `svfd` | Edits, imports and exports TVF bitmap fonts, in a desktop window or from the command line. New in 2.0 |

```shell
dotnet tool install --global TSharpVision.ResourceCompiler
svrc compile app_en.trc app_en.tvr

dotnet tool install --global TSharpVision.ThemeDesigner --version 2.0.0-rc.1
dotnet tool install --global TSharpVision.FontDesigner --version 2.0.0-rc.1
```

`svtd` and `svfd` contain the SDL3 libraries. Their windows need a desktop, on Windows the Microsoft Visual C++ Redistributable and on Linux glibc 2.38 or newer.

See [command-line tools](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/tools.md).

## Documentation

- [Documentation](https://github.com/lubomirklimes/TSharpVision/tree/main/docs)
- [Getting started](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/getting-started.md)
- [Driver guide](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/drivers.md) with the [configuration files](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/drivers.md#configuration-files)
- [Themes](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/styled-themes.md), [localization](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/localization.md), [help](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/views/help-search.md) and [key bindings](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/architecture/event-model.md#key-bindings)
- [Samples](https://github.com/lubomirklimes/TSharpVision/tree/main/samples)
- [Source and issues](https://github.com/lubomirklimes/TSharpVision)
- [Releases](https://github.com/lubomirklimes/TSharpVision/releases)

## New in 2.0 (release candidate)

- Key bindings, exact RGB cell colours, and TVF bitmap fonts with an API to read, create and save them.
- Themes: `SDLGpuDriver` can draw windows, menus and controls with shapes, shadows and proportional fonts. Besides the classic look there are Modern Light and Modern Dark.
- The settings of the SDL drivers in code (`SdlDriverConfiguration`), and one `Run` after another in the same process.
- Files dragged to and from other applications, and an icon for the window, with the SDL drivers. Dragging out works on Windows.
- Preview APIs, which may still change: the format of own themes, and, also after 2.0.0, UI automation, theme documents and colours of a help page (`THelpColors`).

See the [migration guide from 1.5](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/migration-1.5-to-2.0.md), which lists the preview APIs.

## New in 1.5.0

The resource design release: the new .NET tool `TSharpVision.DialogDesigner` (command `svdlgdsn`) designs `.trc` resource scripts on a live text-mode surface (dialogs with twelve control kinds, menu bars, status lines, string tables and constants), saves them without disturbing untouched text, and compiles them to `.tvr`. `svrc` compiles the additional controls and attributes the designer writes. Existing scripts compile to the same `.tvr` bytes as in 1.4.0, and the nine libraries have no API change. The tool is framework-dependent on .NET 10 and bundles the Console and Terminal drivers, not SDL.

## New in 1.4.0

Window minimization (opt-in `wfMinimize`) and a keyboard-friendly window list (`TWindowListDialog`), asynchronous UI callbacks (`TView.Post(Action)`, `InvokeAsync`, `RunAsync` and `TProgram.HandleAsyncFailure`), hardened help files, Native AOT applications that name their driver with `TSharpVisionRuntime.UseDriver`, and configuration from code only with `TSharpVisionRuntime.UseConfiguration`, which reads no `.cfg` file. A text-driver application deploys as one executable. Native AOT is supported on `win-x64`, a preview on `linux-x64` and `osx-arm64`, and untested elsewhere; see the [platform support guide](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/platform-support.md#native-aot) and the AotDemo sample. All changes are additive to 1.3.0.

## New in 1.3.0

The Unicode text release: text is laid out by Unicode 16.0 grapheme cluster (wide CJK and emoji, combining marks, ZWJ sequences), drivers report `IDriver.TextCapabilities`, and the editor adds multi-level Undo/Redo (Ctrl+Z, Ctrl+Y), Select All, UTF-16 files and a prompt for mixed line endings. The AppContext switch `TSharpVision.Text.LegacyCellWidth` restores the 1.2 cell widths. Unicode data notices are in `THIRD-PARTY-NOTICES.md` at the package root (repository source: `resources/licences/THIRD-PARTY-NOTICES.md`). Historical Borland C++ provenance records are kept in the repository under `resources/licences/` and are not included in the packages. Native deployment requirements and platform limits are described in the [platform support guide](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/platform-support.md).

## New in 1.2.0

- `TProgram.SetAppPalette` switches a running program between the Color, BlackWhite and Monochrome palette families.
- `SDLGpuDriver` adds physical palettes (Default, Green, Amber, Grayscale) and one display effect at a time (Scanlines, Glow, Curvature, ShadowMask), set with `[graphics] palette=` / `effect=` or at run time. Other drivers are unaffected.
- The new optional `TSharpVision.Graphics` package adds pixel graphics views, shapes and RGBA images (above).
- Built-in framework translations (cs, de, es, fr, it, pl, sk beside English) with `[localization] language=` and runtime switching via `TSharpVisionIntl.UseBuiltInLanguage`.
- Help search across several help files (`THelpCollection`), and file dialogs that start in the directory of the last file accepted in an Open dialog, for the rest of the session.
- The command-line tools `svrc`, `svhc` and `svres` are available as .NET tool packages (above).

All TSharpVision packages, the nine libraries and the six tools, share this version. See the [changelog](https://github.com/lubomirklimes/TSharpVision/blob/main/CHANGELOG.md).
