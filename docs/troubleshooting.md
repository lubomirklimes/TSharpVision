# Troubleshooting

## Application starts but no UI appears

Check that you installed a UI driver package and selected it before calling `TSharpVisionRuntime.Run`, by exact name (`Win32ConsoleDriver`, `AnsiTerminalDriver`, `SDLGpuDriver` or `SDLDriver`) or by a portable alias (`sdl`, `console` or `terminal`). Core alone includes NullDriver, which intentionally produces no UI. An unknown driver name prints a warning and uses the default instead; read stderr.

Run Console/Terminal applications in an interactive terminal, not an IDE output panel, service, pipe or redirected session. Console can remain unattached with redirected handles; Terminal can remain unattached without a usable TTY. Installing the Terminal package on Windows does not make it a working interactive Windows driver. Use Console there.

If the application does display but will not quit, use **Alt+X** in the minimal examples. Closing a child window does not quit the application. A NullDriver application needs a programmed exit path because it receives no real user input.

## SDL initialization fails

Capture the full exception and inner exception chain from runtime startup. Errors can identify `SDL_Init`, window creation, font loading, graphics/shader setup or a missing native library. Reflection-based construction can wrap the useful cause, so the outer exception alone may not be enough.

Check the chosen driver name, an active desktop/display session, graphics support and a usable monospace font. The renderer probes common system fonts; a minimal OS image may have none of them. Install an appropriate system monospace font (for example DejaVu Sans Mono on Linux) or use an available configured font. When no GPU device is available, automatic selection and the alias `sdl` start `SDLDriver` instead; the exact name `SDLGpuDriver` and a forced backend do not (see [SDL](drivers.md#sdl)). Configure `sdl` to have that fallback, or `SDLDriver` to see whether the problem is the GPU path. `TSHARPVISION_SDLGPU_DIAGNOSTICS=1` and `TSHARPVISION_SDL_DIAGNOSTICS=1` report the details of the two drivers.

An error that says `a native library of the SDL drivers could not be loaded` names the requirement of the system and the reason of the loader: an incomplete publish output, a missing Visual C++ Redistributable on Windows, or a glibc older than 2.38 on Linux. On such a Linux use the Terminal driver (`TSHARPVISION_DRIVER=terminal`), if the application includes it.

## Terminal rendering/input issues

Use an interactive UTF-8 Linux/macOS terminal with xterm-style ANSI support. Input/output redirection, limited terminal emulators, SSH/multiplexer settings and terminal shortcuts can change escape sequences, mouse reporting and key delivery. Confirm the emulator sends the requested key rather than intercepting it. Compare behavior outside the multiplexer or remote session before attributing it to the application. When Option+X and other Alt shortcuts do nothing in Terminal.app on macOS, see [Option as Alt in Terminal.app](drivers.md#option-as-alt-in-terminalapp).

Use a font with box-drawing characters and sufficient glyph coverage. Record the OS, architecture, emulator/version, locale, `TERM` value, selected driver and exact key sequence when reporting a problem.

## Copy and paste do nothing in a Linux terminal

The Terminal driver needs `wl-copy` and `wl-paste` (Wayland), `xclip` or `xsel` in the `PATH`. Without one of them there is no system clipboard. See [Clipboard](drivers.md#clipboard).

## Wrong target framework

The packages target **net10.0**. Check `dotnet --info` and your project's `TargetFramework`. Create a new project with `dotnet new console -f net10.0`, or retarget an appropriate existing project. A `net11.0` project can use the same packages. Installing an older runtime does not make a net10.0 package compatible with an older target. A framework-dependent deployment needs the runtime of the application's own framework: .NET 10 for `net10.0`, .NET 11 for `net11.0`.

## NuGet package restores but a runtime native library is missing

1. Check the OS and process architecture against the [supported asset RIDs](platform-support.md). Set the correct `RuntimeIdentifier` or pass `-r` to publish.
2. From your application directory, inspect dependencies with `dotnet list package --include-transitive`. An SDL application should resolve SDL3-CS and the OS, TTF and Shadercross packages. A driver-only reference still restores core.
3. Run `dotnet restore`, then publish for the intended RID, for example `dotnet publish -c Release -r win-x64 --self-contained false`. Do not use a stale output from another architecture.
4. Check the publish output and its `.deps.json`, then deploy the complete directory. Native assets may be under runtime subdirectories in some build layouts; do not flatten or selectively copy the output.
5. If the named library exists, the load error may concern one of its native dependencies or an incompatible system/architecture. Keep the inner exception, OS/RID and library name for diagnosis on the target host.

Use NuGet restore/publish to supply matching files. Avoid absolute paths into a developer's global package cache; a deployment must work without that cache. A native library in the package can still need a system library that is missing on the target machine.

## Package version cannot be found

Confirm the version exists on your configured feed; NuGet.org carries published releases only, and local or prerelease builds may exist only on your own feed. A prerelease is found only when its version is named or `--prerelease` is given. If using local nupkg files, register their directory and keep nuget.org available for SDL3-CS dependencies.
