# Platform support

All nine library packages target `net10.0`: core, the Console/SDL/Terminal drivers, and CodeEditor, Graphics, HexView, TableView and Terminal extensions. `TSharpVision.Graphics` is new in 1.2.0; the other eight were also released as 1.1.0. The command-line tool packages (`svrc`, `svhc`, `svres`, new in 1.2.0, and `svdlgdsn`, new in 1.5.0) are framework-dependent .NET tools for `net10.0` and run wherever the .NET 10 runtime does. `svdlgdsn` is interactive: it carries the Console and Terminal drivers and needs a Windows console or an interactive Linux/macOS terminal (its `--check` mode needs neither). It does not bundle the SDL drivers, and its interactive use has been verified in a Windows console only. Build with the .NET 10 SDK. Framework-dependent applications need the matching runtime and architecture.

## Intended support

The Console driver requires Windows console handles. The ANSI Terminal driver targets interactive Linux/macOS terminals; its Windows initialization does not supply an interactive backend. SDL targets desktop Windows, Linux and macOS. Core's `NullDriver` supports headless use. Native child sessions in the Terminal extension have their own ConPTY/POSIX availability checks.

## Native qualification

CI build/unit-test coverage and manual native visual/input acceptance are separate checks. The locally recorded Unicode rendering and SDL GPU fallback qualification is on Windows; macOS/Linux native visual/input and device-failure acceptance is not established by that evidence. Run those scenarios on matching hosts before claiming qualification. A passing portable classifier test does not certify a terminal emulator or GPU. This is a qualification limit, not a different package version or release channel.

## SDL deployment

SDL dependencies supply assets for `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64` and `linux-arm64`. SDL3-CS's OS, TTF and Shadercross packages supply native binaries; the driver does not vendor them.

Publish for the application's actual OS and architecture, for example:

```shell
dotnet publish -c Release -r win-x64 --self-contained false
```

Distribute the complete publish directory, preserving subdirectories. A successful build on one OS does not validate another target. Run on a matching host with the required system libraries, display, graphics support and monospace fonts. Without GPU support for `SDLGpuDriver`, automatic selection starts `SDLDriver` instead (see [Drivers](drivers.md#sdl)). Do not mix native libraries from different upstream versions or copy them from a developer's global NuGet cache.

Linux system-library baselines, display servers, graphics backends and terminal emulators have not been certified. Mobile/browser targets, and trimming or single-file publishing of applications other than the Native AOT setup below, are not claimed.

## Native AOT

An application can be published with `PublishAot`. A Native AOT executable has no driver assemblies to scan, so it names its driver before it constructs the application:

```csharp
TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());   // or NullDriver, AnsiTerminalDriver, ...
// SDL: TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
return TSharpVisionRuntime.Run(() => new MyApplication(), "My application");
```

The framework constructs and initializes the driver when the application starts (after the configuration and window title are set), disposes it if startup fails, and shuts it down on exit. The fallback starts only when the GPU driver reports that it cannot get a device; any other failure is reported as it is. The factory may construct any `IDriver`, including the application's own; registering it is Native AOT compatible, but whether that driver works under Native AOT depends on its code. Assigning an initialized driver to `TDisplay.driver` still works and takes precedence.

Without a named driver, startup fails with an error that names `UseDriver`. A `PublishAot` project turns dynamic code off under `dotnet run` too, so the requirement shows up before the first publish; the TSharpVision package also turns discovery off for trimmed publishing. Help files, `.tvr` resources and the built-in translations load as usual; register streamable types explicitly with `StreamableRegistration.RegisterAll()` (`TSharpVisionRuntime.Run` does).

The libraries are built with the trim, AOT and single-file analyzers. All but `TSharpVision.Terminal` declare `IsAotCompatible`; the terminal extension reports no warnings but its pseudo-console and process paths have not been run as Native AOT.

| Target | Status |
|---|---|
| `win-x64`, text drivers (Console, Terminal, Null) | Published with no IL warnings and run, including help and resource files |
| `win-x64`, SDL drivers (SDL GPU on Direct3D 12 and Vulkan, SDL renderer) | Published with no IL warnings and run, including help and resource files |
| `win-x64`, CodeEditor (TextMate highlighting), HexView, TableView, Graphics | Published with no IL warnings and run headless |
| `win-x64`, `TSharpVision.Terminal` | Published with no IL warnings, not run |
| `win-arm64` | Published, not run |
| Linux, macOS | Not verified |

[AotDemo](../samples/TSharpVision.Samples.AotDemo) is the reference application, with publish commands and its self-check; CI publishes it as Native AOT on Windows x64 and runs the self-check (`scripts/aot-smoke.ps1`). TVDemo is not a Native AOT application.

### One executable

What a published application needs besides its executable depends on what it uses:

| Application | Native AOT (`PublishAot`) | Managed single-file (`PublishSingleFile`, `SelfContained`) |
|---|---|---|
| Text drivers (Console, Terminal, Null), configured with `UseConfiguration` and `UseDriver` | The executable alone (a `.pdb` is optional) | The executable alone (a `.pdb` is optional); nothing is extracted at run time |
| Plus help (`.hlp`) or resource (`.tvr`) files | The executable and those files, loaded from `AppContext.BaseDirectory` | The same |
| SDL drivers | The executable and the SDL native libraries (`SDL3.dll` and the image, font and shader libraries) beside it | Not verified |
| Without `UseConfiguration` | Also reads `<AssemblyName>.cfg` beside the executable and `~/.tsvision.cfg`, when present | The same |

`PublishSingleFile` has no effect on a Native AOT publish, whose output is already one native executable. Verified on `win-x64` with an application built from the NuGet packages, run from a working directory holding a malformed `.cfg` file (`scripts/portable-consumer-smoke.ps1`, also run in CI). The managed single-file executable is about 70 MB because it carries the .NET runtime untrimmed; the Native AOT one is about 3.4 MB.
