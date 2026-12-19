# T# Vision

T# Vision is a text-mode UI framework for .NET inspired by Borland Turbo Vision. Build keyboard-driven applications with windows, dialogs, menus and controls, using a Windows console, Linux/macOS terminal, or SDL desktop driver.

## Install

Add the core package:

```shell
dotnet add package TSharpVision
```

For an interactive application, add one driver package as well. Each driver brings in the core package:

- `TSharpVision.Drivers.Console` — Windows console
- `TSharpVision.Drivers.Terminal` — interactive ANSI terminal on Linux or macOS
- `TSharpVision.Drivers.SDL` — SDL desktop window on Windows, Linux or macOS

## Quick start

This minimal Windows Console application opens a window; **Alt+X** exits.

```shell
dotnet new console -n HelloTSharpVision -f net10.0
cd HelloTSharpVision
dotnet add package TSharpVision.Drivers.Console
```

Replace `Program.cs` with:

```csharp
using System;
using TSharpVision;
using TSharpVision.Constants;
Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", "Win32ConsoleDriver");
return TSharpVisionRuntime.Run(() => new HelloApp(), "Hello TSharpVision");
sealed class HelloApp : TApplication
{
    public HelloApp()
    {
        var window = new TWindow(new TRect(2, 2, 52, 10), "Hello", Views.wnNoNumber);
        window.Insert(new TStaticText(new TRect(2, 2, 46, 4), "Hello from T# Vision! Alt+X exits."));
        DeskTop.Insert(window);
    }
}
```

Run `dotnet run` in an attached Windows console.

## Packages

| Package | Purpose |
|---|---|
| `TSharpVision` | Core UI framework; includes a headless driver |
| `TSharpVision.Drivers.Console` | Windows console driver |
| `TSharpVision.Drivers.Terminal` | Linux/macOS ANSI terminal driver |
| `TSharpVision.Drivers.SDL` | SDL desktop window drivers |
| `TSharpVision.CodeEditor` | Syntax-aware code editor components |
| `TSharpVision.HexView` | Read-only hexadecimal viewer |
| `TSharpVision.TableView` | Paged table viewer |
| `TSharpVision.Terminal` | Terminal widget, emulator and sessions |
| `TSharpVision.Graphics` | Optional pixel graphics views and image preview |

## Optional pixel graphics

`TSharpVision.Graphics` is optional and depends only on the core package. `GWindow` hosts a `GView` display list of lines, shapes and images; `GImage` shows a `PixelImage` fitted or stretched, with nearest or linear sampling. It accepts decoded RGBA8888 pixels, not PNG, JPEG or WebP files: the application decodes them.

- `TSharpVision.Graphics` alone, or on the Console, Terminal and Null drivers: the views show a text fallback message instead of pixels.
- `TSharpVision.Graphics` + `TSharpVision.Drivers.SDL`: `SDLGpuDriver` and `SDLDriver` draw the pixels. The application references the SDL package itself; neither package depends on the other.

See [showing an image in a window](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/graphics/image-preview.md).

## Command-line tools

The resource compiler, help compiler, resource inspector and dialog designer are .NET tool packages:

| Package | Command | Purpose |
|---|---|---|
| `TSharpVision.ResourceCompiler` | `svrc` | Compiles `.trc` resource scripts into `.tvr` files |
| `TSharpVision.HelpCompiler` | `svhc` | Compiles help source text into `.hlp` files |
| `TSharpVision.ResourceTools` | `svres` | Lists, shows, dumps and validates `.tvr` resources |
| `TSharpVision.DialogDesigner` | `svdlgdsn` | Designs `.trc` dialogs, menus, status lines and string tables in the terminal |

```shell
dotnet tool install --global TSharpVision.ResourceCompiler
svrc compile app_en.trc app_en.tvr
```

See [command-line tools](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/tools.md).

## Documentation

- [Documentation](https://github.com/lubomirklimes/TSharpVision/tree/main/docs)
- [Getting started](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/getting-started.md)
- [Driver guide](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/drivers.md)
- [Samples](https://github.com/lubomirklimes/TSharpVision/tree/main/samples)
- [Source and issues](https://github.com/lubomirklimes/TSharpVision)
- [Releases](https://github.com/lubomirklimes/TSharpVision/releases)

## New in 1.5.0

The resource design release: the new .NET tool `TSharpVision.DialogDesigner` (command `svdlgdsn`) designs `.trc` resource scripts on a live text-mode surface (dialogs with twelve control kinds, menu bars, status lines, string tables and constants), saves them without disturbing untouched text, and compiles them to `.tvr`. `svrc` compiles the additional controls and attributes the designer writes. Existing scripts compile to the same `.tvr` bytes as in 1.4.0, and the nine libraries have no API change. The tool is framework-dependent on .NET 10 and bundles the Console and Terminal drivers, not SDL.

## New in 1.4.0

Window minimization (opt-in `wfMinimize`) and a keyboard-friendly window list (`TWindowListDialog`), asynchronous UI callbacks (`TView.Post(Action)`, `InvokeAsync`, `RunAsync` and `TProgram.HandleAsyncFailure`), hardened help files, Native AOT applications that name their driver with `TSharpVisionRuntime.UseDriver`, and configuration from code only with `TSharpVisionRuntime.UseConfiguration`, which reads no `.cfg` file. A text-driver application deploys as one executable. Native AOT is verified on `win-x64`; see the [platform support guide](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/platform-support.md#native-aot) and the AotDemo sample. All changes are additive to 1.3.0.

## New in 1.3.0

The Unicode text release: text is laid out by Unicode 16.0 grapheme cluster (wide CJK and emoji, combining marks, ZWJ sequences), drivers report `IDriver.TextCapabilities`, and the editor adds multi-level Undo/Redo (Ctrl+Z, Ctrl+Y), Select All, UTF-16 files and a prompt for mixed line endings. The AppContext switch `TSharpVision.Text.LegacyCellWidth` restores the 1.2 cell widths. Unicode data notices are in `THIRD-PARTY-NOTICES.md` at the package root (repository source: `resources/licences/THIRD-PARTY-NOTICES.md`). Historical Borland C++ provenance records are kept in the repository under `resources/licences/` and are not included in the packages. Native deployment requirements and qualification limits are described in the [platform support guide](https://github.com/lubomirklimes/TSharpVision/blob/main/docs/platform-support.md).

## New in 1.2.0

- `TProgram.SetAppPalette` switches a running program between the Color, BlackWhite and Monochrome palette families.
- `SDLGpuDriver` adds physical palettes (Default, Green, Amber, Grayscale) and one display effect at a time (Scanlines, Glow, Curvature, ShadowMask), set with `[graphics] palette=` / `effect=` or at run time. Palettes recolour text colours only, never pixel graphics; other drivers are unaffected.
- The new optional `TSharpVision.Graphics` package adds pixel graphics views, shapes and RGBA images (above).
- Built-in framework translations (cs, de, es, fr, it, pl, sk beside English) with `[localization] language=` and runtime switching via `TSharpVisionIntl.UseBuiltInLanguage`.
- Help search across several help files (`THelpCollection`), and file dialogs that start in the directory of the last file accepted in an Open dialog, for the rest of the session.
- The command-line tools `svrc`, `svhc` and `svres` are available as .NET tool packages (above).

All TSharpVision packages, the nine libraries and the four tools, share this version. See the [changelog](https://github.com/lubomirklimes/TSharpVision/blob/main/CHANGELOG.md).
