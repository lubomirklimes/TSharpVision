# Platform support

All nine library packages target `net10.0`: core, the Console, SDL and Terminal drivers, and the CodeEditor, Graphics, HexView, TableView and Terminal extensions. The command-line tools (`svrc`, `svhc`, `svres`, `svdlgdsn`, `svtd` and `svfd`) are framework-dependent .NET tools for `net10.0`. `svdlgdsn` is interactive: it carries the Console and Terminal drivers, not the SDL drivers, and needs a Windows console or an interactive Linux/macOS terminal (its `--check` mode needs neither); on Linux and macOS its interactive use is tested in a pseudo-terminal only, not in a real terminal window. The Theme Designer `svtd` and the Font Designer `svfd` open a desktop window and carry the SDL drivers with their native libraries, so the SDL column [below](#supported-platforms) applies to them; the commands of `svfd` need no window. Build your application with the .NET 10 SDK or a newer one. Building this repository also needs the .NET 10 runtime, because some samples run its tools. Framework-dependent applications need the matching runtime and architecture.

## .NET versions

| Your application | Support |
|---|---|
| `net10.0` | Yes. .NET 10 is the long-term support release and the baseline of the packages |
| `net11.0` | Yes on Windows and macOS arm64, where the same tests ran as for `net10.0`; preview on Linux, where it is less tested. The same packages: NuGet takes `lib/net10.0` for a `net11.0` project. There are no separate `net11.0` assets |
| `net9.0` or older | No |

## Supported platforms

| Platform | SDL drivers | Core, Console and Terminal drivers |
|---|---|---|
| Windows x64 | Supported, with Direct3D 12 or Vulkan | Supported |
| macOS arm64 (Apple Silicon) | Supported, with Metal, within the [tested scope](#macos) | Supported within the [tested scope](#macos) |
| Linux x64, glibc 2.38 or newer | Preview, with Vulkan. Tested with software rendering only, not with graphics hardware or on Wayland | Preview |
| Linux x64 with an older glibc | No: the native libraries do not load | Preview |
| Windows arm64, Linux arm64, macOS x64 (Intel) | Untested. The SDL packages supply native libraries | Untested |
| Linux with musl (Alpine) | No native libraries | Untested |

*Preview* means that the platform is meant to work and is tested less than a supported one. 2.0 claims native desktop
support for Windows x64 and macOS arm64 only.

## Intended support

The Console driver requires Windows console handles. The ANSI Terminal driver targets interactive Linux/macOS terminals; its Windows initialization does not supply an interactive backend. SDL targets desktop Windows, Linux and macOS. Core's `NullDriver` supports headless use. Native child sessions in the Terminal extension have their own ConPTY/POSIX availability checks.

## Platform notes

### Linux

Tested in WSL and in a container, not yet on a real Linux desktop. Display servers, GPU drivers, input methods and terminal emulators differ. When the GPU driver cannot start, automatic selection uses `SDLDriver`; see [Drivers](drivers.md#sdl).

### macOS

The support covers Apple Silicon and what was tested, not every macOS version, display or keyboard. 2.0 was tested on one Mac with Apple Silicon and macOS 27, with .NET 10 and .NET 11, both as managed programs and as Native AOT. That was 2.0.0-rc.1; the libraries and tools of 2.0.0 have the same code:

- `SDLGpuDriver` with Metal and `SDLDriver`, on Retina displays (pixel density 2). By hand with `SDLGpuDriver`: the physical keyboard, held and dead keys, the emoji panel, sleep and wake.
- The Terminal driver in Terminal.app and in pseudo-terminals, with resizing, job control and termination signals. For Alt shortcuts Terminal.app needs a setting; see [Option as Alt in Terminal.app](drivers.md#option-as-alt-in-terminalapp).
- The six tools as installed from nuget.org. The Theme Designer and the Font Designer were used in their windows, `svdlgdsn` in a pseudo-terminal.

Untested are older macOS versions, Intel Macs, displays with a pixel density of 1, other terminal programs such as Kitty and Ghostty, keyboard layouts other than U.S. and Czech, input methods and dictation, and how the window icon looks in the Dock. Dragging files out of the window does not work on macOS.

Known limits of the SDL drivers on macOS:

- Colour emoji are drawn as a box. The bundled SDL3_ttf opens Apple Color Emoji but cannot draw it.
- Start and run the application on the main thread, the one that runs `Main`; macOS allows windows only there.
- While a window edge is dragged the content is stretched, and drawn again after the release (see [Drivers](drivers.md#resizing-on-macos)).
- Command+C, X, V, A, Z and Shift+Command+Z work in editors, input lines and terminal views (see [Key bindings](architecture/event-model.md#key-bindings)). Command+Q ends the application. Other Command chords have no command until the application gives them one.
- An application that used SDL itself before it starts a TSharpVision driver must have ended it with `SDL_Quit`. After `SDL_QuitSubSystem` for the video subsystem alone, SDL 3.4.10 keeps a reference to memory it has freed, and the start of the driver can crash in `SDL_MacOptionAsAltChanged`. The drivers end SDL with `SDL_Quit` themselves, so starting one after another is safe.

### Files dropped on the window

Dragging files out of the window works on Windows only. That a held pointer has left the window is reported by both SDL drivers
where SDL captures the mouse: on Windows, where it is tested with a real pointer, and with Cocoa, X11 and Wayland, where it follows
the code of SDL and has not been tried with a real pointer. Receiving them uses what SDL supports on each system: Windows and macOS,
with files from Finder, are tested; X11 and Wayland are not. How the [icon of the window](application-icon.md) looks was checked on Windows only. See [Files dragged to and from other applications](drag-and-drop.md).

### Clipboard on Linux

The Terminal driver reaches the system clipboard through `wl-copy` and `wl-paste`, `xclip` or `xsel`; one of them has to be installed. See [Clipboard](drivers.md#clipboard).

## SDL deployment

SDL dependencies supply assets for `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64` and `linux-arm64`. SDL3-CS's OS, TTF and Shadercross packages supply native binaries; the driver does not vendor them.

Publish for the application's actual OS and architecture, for example:

```shell
dotnet publish -c Release -r win-x64 --self-contained false
```

Distribute the complete publish directory, preserving subdirectories. Test on a matching host with the required system libraries, display, graphics support and monospace fonts. Without GPU support for `SDLGpuDriver`, automatic selection starts `SDLDriver` instead (see [Drivers](drivers.md#sdl)). Do not mix native libraries from different upstream versions or copy them from a developer's global NuGet cache.

On Windows the SDL3, SDL3_ttf and shader libraries need the Microsoft Visual C++ Redistributable (2015 or later, for the architecture of the application). Most computers have it, a fresh installation of Windows need not; the packages do not contain it. Core, Console and Terminal drivers do not need it.

When a native library does not load, the SDL drivers stop with an error that names the requirement and the loader's reason. They never fall back to a text driver by themselves: select one with `TSHARPVISION_DRIVER` if the application includes it.

The bundled SDL3 and SDL3_ttf libraries for `linux-x64` and `linux-arm64` reference symbols of glibc 2.38, so the SDL drivers cannot start on a distribution with an older glibc, such as Ubuntu 22.04, or with musl. There, reference the Terminal driver and select it with `TSHARPVISION_DRIVER=terminal`; Core and the Terminal driver do not use these libraries; they need only what .NET itself needs on that system. Mobile and browser targets are not supported.

## Native AOT

An application can be published with `PublishAot`. A Native AOT executable has no driver assemblies to scan, so it names its driver before it constructs the application:

```csharp
TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());   // or NullDriver, AnsiTerminalDriver, ...
// SDL: TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
return TSharpVisionRuntime.Run(() => new MyApplication(), "My application");
```

The framework constructs and initializes the driver when the application starts (after the configuration and window title are set), disposes it if startup fails, and shuts it down on exit. The fallback starts only when the GPU driver reports that it cannot get a device; any other failure is reported as it is. The factory may construct any `IDriver`, including the application's own; registering it is Native AOT compatible, but whether that driver works under Native AOT depends on its code. Assigning an initialized driver to `TDisplay.driver` still works and takes precedence.

Without a named driver, startup fails with an error that names `UseDriver`. A `PublishAot` project turns dynamic code off under `dotnet run` too, so the requirement shows up before the first publish; the TSharpVision package also turns discovery off for trimmed publishing. Help files, `.tvr` resources and the built-in translations load as usual; register streamable types explicitly with `StreamableRegistration.RegisterAll()` (`TSharpVisionRuntime.Run` does).

A trimmed managed application (`PublishTrimmed` without `PublishAot`) also has to name its driver. That form of publishing is not tested and not supported.

The libraries are built with the trim, AOT and single-file analyzers. All but `TSharpVision.Terminal` declare `IsAotCompatible`; the terminal extension publishes without warnings, but its pseudo-console and process paths are untested under Native AOT.

| Target | Text drivers | SDL drivers | CodeEditor, HexView, TableView, Graphics |
|---|---|---|---|
| `win-x64` | Supported | Supported | Supported; tested without a window, CodeEditor with the analyzers only |
| `linux-x64` | Preview | Preview, tested with software Vulkan on X11 only | Untested |
| `osx-arm64` | Supported within the [tested scope](#macos) | Supported within the [tested scope](#macos) | Untested |
| `win-arm64`, `linux-arm64`, `osx-x64` | Untested | Untested | Untested |

[AotDemo](../samples/TSharpVision.Samples.AotDemo) is the reference application, with publish commands and a self-check. `scripts/aot-smoke.ps1` publishes it as Native AOT and runs the self-check; `scripts/aot-styled-smoke.ps1` presents styled frames and names the GPU backend that was used. Both need PowerShell 7 and the platform's C toolchain, and publish only for the system they run on. TVDemo is not a Native AOT application.

### One executable

What a published application needs besides its executable depends on what it uses:

| Application | Native AOT (`PublishAot`) | Managed single-file (`PublishSingleFile`, `SelfContained`) |
|---|---|---|
| Text drivers (Console, Terminal, Null), configured with `UseConfiguration` and `UseDriver` | The executable alone (a `.pdb` is optional) | The executable alone (a `.pdb` is optional); nothing is extracted at run time |
| Plus help (`.hlp`) or resource (`.tvr`) files | The executable and those files, loaded from `AppContext.BaseDirectory` | The same |
| SDL drivers | The executable and the SDL native libraries (`SDL3.dll` and the font and shader libraries) beside it | The same. With `IncludeNativeLibrariesForSelfExtract=true` one executable, which extracts the libraries to a temporary folder at the first start; tested on Windows x64 only |
| Plus themes for `SDLGpuDriver` | Those of the row above, and the `themes` folder | The same |
| Without `UseConfiguration` | Also reads `<AssemblyName>.cfg` beside the executable and `~/.tsvision.cfg`, when present | The same |

`PublishSingleFile` has no effect on a Native AOT publish, whose output is already one native executable. The managed single-file executable is about 70 MB because it carries the .NET runtime untrimmed; the Native AOT one is about 3.4 MB. Both forms are tested on `win-x64` and `osx-arm64` (`scripts/portable-consumer-smoke.ps1`).
