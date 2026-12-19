# Drivers

Drivers render the core cell grid and translate host input. Select `TSHARPVISION_DRIVER` before runtime startup, or configure `[driver] name`; both accept the same names. The portable aliases `sdl` (`SDLGpuDriver`) and `console` or `terminal` (the native text driver: `Win32ConsoleDriver` on Windows, `AnsiTerminalDriver` on Linux and macOS) work on every OS, and an exact driver name selects exactly that driver. The environment takes precedence; otherwise the highest-priority installed driver for the OS is selected, preferring `SDLGpuDriver`, then `SDLDriver`, then the native text driver. An unavailable name prints a warning and falls back to the default, possibly `NullDriver`. At startup, an automatically selected `SDLGpuDriver` (or the `sdl` alias) that cannot create a GPU device or claim its window is replaced by `SDLDriver` once; see [SDL](#sdl). See [Environment variables](environment-variables.md#tsharpvision_driver) for the full table.

The runtime reads the user's `.tsvision.cfg`, then overlays `<AssemblyName>.cfg` beside the executable; the working directory is never searched. An application that calls `TSharpVisionRuntime.UseConfiguration` reads neither file (see [Configuration from code only](#configuration-from-code-only)). Driver discovery expects ordinary assembly files in the application output.

An application can instead name its driver in code with `TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver())`, optionally with a fallback (`UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver())`). The framework then starts that driver when the application starts, without discovery, `TSHARPVISION_DRIVER` or `[driver] name`; Native AOT and trimmed applications must do this. See [Platform support](platform-support.md#native-aot).

| Driver | Host/output | Input limits |
|---|---|---|
| `Win32ConsoleDriver` | Windows console cells | Release and modifier reports; repeat counts are not expanded |
| `SDLDriver` / `SDLGpuDriver` | Desktop window, renderer / GPU | Native repeat and releases; separate Unicode/IME text input |
| `AnsiTerminalDriver` | Linux/macOS ANSI terminal | Release/modifier capabilities depend on negotiated flags |
| `NullDriver` | Headless | No interactive input |

The [event model](architecture/event-model.md) explains payloads, routing and terminal capability negotiation.

## Console

Install `TSharpVision.Drivers.Console` and run in an attached Windows console, including Windows Terminal. Redirected handles and IDE output panes can leave the driver unattached with no UI. Native key records are preserved, but `wRepeatCount` is not expanded into multiple framework events.

Wide East Asian characters are written as leading and trailing cell pairs. When the console belongs to Windows Terminal (recognised by its pseudo-console window and owner, not by `WT_SESSION`), rows that hold emoji or other multi-character clusters are written as VT text so Windows Terminal draws them in colour; other hosts, including conhost, get a monochrome emoji or the base character of a sequence. `TSHARPVISION_WIN32_OUTPUT` overrides the choice. See [Unicode text and screen cells](architecture/unicode-text.md).

```csharp
using System;
using TSharpVision;

Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", "Win32ConsoleDriver");
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

## ANSI terminal

Install `TSharpVision.Drivers.Terminal` for an interactive UTF-8 Linux/macOS TTY with xterm-style ANSI support. Rendering, mouse reports and key delivery depend on the emulator. The driver enters raw mode and the alternate screen, and restores terminal modes and screen state on shutdown. While it runs, automatic wrap at the right margin is off; every grapheme cluster is written whole and the cursor is placed after each wide or multi-character cluster, so a terminal that measures a character differently cannot shift the rest of the row. Its Windows initialization is a no-op; use Console there.

```csharp
using System;
using TSharpVision;

Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", "AnsiTerminalDriver");
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

## SDL

Install `TSharpVision.Drivers.SDL`. Restore/publish must supply SDL3-CS native dependencies for the target OS and architecture. Both driver choices require a desktop display and a usable monospace font; [platform support](platform-support.md) covers assets and deployment limits.

```csharp
using System;
using TSharpVision;

Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", "SDLDriver");
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

`SDLDriver` uses SDL's renderer and is the compatibility path. `SDLGpuDriver` uses the GPU/shadercross path, needs suitable graphics support and is the preferred SDL driver: automatic selection and the `sdl` alias choose it; select it by changing the name above.

**Startup fallback.** When `SDLGpuDriver` was chosen automatically (no driver configured, an unknown name, or the `sdl` alias) and SDL cannot create a GPU device or claim the window for it (no Direct3D 12/Vulkan/Metal support, a remote or virtual display), the driver releases its window, SDL and SDL_ttf, prints `[driver] SDLGpuDriver could not start: ...` and `[driver] SDLDriver started (fallback from SDLGpuDriver).` to standard error, and the application starts with `SDLDriver`. This happens once, at startup only. It does not happen when:

- the exact name `SDLGpuDriver` is configured, or a GPU backend is forced with `TSHARPVISION_SDLGPU_BACKEND` / `[sdl] backend` (the startup error is reported instead);
- SDL itself, the window or the font cannot start (both SDL drivers need them; the error is reported);
- a driver decorator (`TSHARPVISION_DRIVER_DECORATOR`) is active.

If `SDLDriver` fails too, one error names both failures. There is never a fallback to the Console or Terminal driver, and nothing changes after startup. To require the GPU, configure `SDLGpuDriver`; to avoid it, configure `SDLDriver`. The driver that started is `TDisplay.driver`. Native qualification and its platform-specific limits are recorded in [Platform Support](platform-support.md#native-qualification). SDL key events carry identity and repeat/release information, while TextInput supplies Unicode and IME text separately.

Both SDL drivers create high-pixel-density windows and render at the window's native pixel density, for example 2× on a Retina display. The grid, window size in points and `fontSize` keep their meaning: glyphs are rasterised at `fontSize` times the density, and a density change re-rasterises them without a restart. Command, the Windows key and Super are reported as `kbMetaShift`. Wheel and trackpad scrolling follow the operating system's scrolling preference, such as macOS natural scrolling.

`SDLGpuDriver` can also recolour its output with a physical palette (`Default`, the classic VGA mapping, or a green, amber or grayscale monitor) and apply one display effect (`Scanlines`, `Glow`, `Curvature` or `ShadowMask`), selected with `[graphics] palette=` and `effect=` or at run time; see [physical palettes and display effects](views/display-presets.md).

Only `SDLGpuDriver` implements these display presets (the optional `IPhysicalPaletteDriver` and `IDisplayEffectDriver` interfaces). `SDLDriver` ignores `palette=` and `effect=` and always draws `Default`; the text drivers and `NullDriver` are unaffected. `SDLGpuDriver` applies a physical palette once to the whole presented frame: text, pixel graphics and, under an experimental styled theme, the theme's surfaces and logos (see [scope](views/display-presets.md#scope-the-whole-frame)).

Both SDL drivers implement the optional `IPixelGraphicsDriver` capability (new in 1.2.0): per-owner layers of lines, filled rectangles and decoded RGBA images, drawn over the cell grid and clipped to pixel rectangles. `SDLGpuDriver` draws them in an instanced GPU pass and `SDLDriver` with SDL's renderer. The Console, Terminal and Null drivers do not implement it, and a driver decorator hides it unless it forwards the interface. Applications normally use it through the optional `TSharpVision.Graphics` package, whose views show a text fallback on drivers without the capability; see [showing an image in a window](graphics/image-preview.md).

### Fonts and font fitting

The `[graphics]` section selects the font for both SDL drivers. The font and size determine the cell size, and therefore the window size for a given grid:

```ini
[graphics]
fontName=JetBrainsMono-Regular.ttf
fontSize=18
fontFit=Condense
```

Some fonts draw glyphs that are larger than their cell. For example, Consolas draws the accents of Czech capitals above its ascent. `fontFit` chooses how such text is fitted into the cell:

| Value | Behaviour |
|---|---|
| `Condense` (default) | Text keeps the configured size. Only a glyph that overflows the cell is redrawn by FreeType, first condensing just the overflowing axis (at most 15 %), then reducing the point size if needed. |
| `Uniform` | All ordinary text is drawn at one common, proportionally smaller size: the largest whole point size at which the font's printable ASCII, Latin-1 letters and Latin Extended-A letters fit the cell. Plain and accented letters share the size and one baseline. A font whose text already fits keeps its configured size. |

Both modes keep the cell size, grid, window size, borders, box drawing, block elements and generated CP437 graphics. They also behave the same on `SDLDriver` and `SDLGpuDriver`, including the GPU CPU-composite fallback.

- The `Uniform` repertoire covers the whole Czech alphabet in both cases, so carons, acutes and the ring set the common size. It is not a guarantee for every Unicode code point.
- In `Uniform`, a symbol or a character outside that repertoire that still does not fit is fitted as in `Condense`, starting from the common size. This also applies to the rare compatibility letters Ĳ ĳ Ŀ ŀ ŉ ſ, which still render but never shrink the common size.
- If common-size measurement cannot fit a font down to half its configured size, or an auxiliary font cannot be opened, even repertoire characters can take the individual fitting path and ultimately clip. Supported fonts require common-size validation.
- Values are matched case-insensitively and surrounding whitespace is ignored. A missing or empty value means "not set", which is `Condense`.
- Any other value makes loading the .cfg file fail with an `InvalidOperationException` naming `[graphics] fontFit`, the value, the file and the supported values. It never falls back silently.
- `<AssemblyName>.cfg` overrides `~/.tsvision.cfg` per key: an application file that does not set `fontFit` keeps the user's value.
- The setting is read when the driver initializes; changing it requires a restart.
- Only the SDL drivers render differently per mode. The Console and Terminal drivers ignore it.

#### Emoji, East Asian text and other fonts

Characters the configured font does not cover come from fallback fonts, chosen once per grapheme cluster so that an emoji sequence, a flag or a character with combining marks is shaped as a whole by one font. On Windows the chain is Segoe UI Emoji (`seguiemj.ttf`), then Yu Gothic (`YuGothM.ttc`) or Microsoft YaHei (`msyh.ttc`), then Segoe UI Symbol (`seguisym.ttf`). An emoji variation selector (VS16) or an emoji modifier prefers the emoji font, a text variation selector (VS15) prefers the others. Emoji are sized to fit two cells and keep their own colours; other text is tinted with the cell's foreground. A cluster no font covers draws a missing-glyph box in its cells. Segoe UI Emoji has no flag glyphs, so flags draw their two letters. Fonts are not bundled. `TSHARPVISION_SDL_FALLBACK_FONTS` replaces the chain. The macOS and Linux font candidates are not verified yet. See [Unicode text and screen cells](architecture/unicode-text.md).

#### Typed configuration

`fontFit` is the typed `GraphicsDriverConfiguration.FontFit` property (enum `TSharpVision.Config.FontFitMode`), next to `FontName` and `FontSize`. Both SDL drivers read that property; the .cfg file and code produce the same value.

```csharp
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Drivers;

// Read the configured mode (after TSharpVisionRuntime.Configure or Run has loaded the .cfg files).
GraphicsDriverConfiguration graphics = ScreenDriverFactory.Configuration!.Graphics;
FontFitMode mode = graphics.FontFit;   // Condense unless configured

// Select a mode in code, without a .cfg file, before the driver is created.
ScreenDriverFactory.Configuration = new TSharpVisionConfiguration
{
    Graphics = new GraphicsDriverConfiguration
    {
        FontName = "consola.ttf",
        FontSize = 20,
        FontFit  = FontFitMode.Uniform,   // or FontFitMode.Condense
    },
};
```

The configuration objects are immutable (`init`). To keep the loaded .cfg values and override only the mode, call `TSharpVisionRuntime.Configure()` and assign a new configuration built from the result before creating the application:

```csharp
TSharpVisionConfiguration loaded = TSharpVisionRuntime.Configure();
ScreenDriverFactory.Configuration = new TSharpVisionConfiguration
{
    Driver       = loaded.Driver,
    Localization = loaded.Localization,
    RawSections  = loaded.RawSections,
    Graphics     = new GraphicsDriverConfiguration
    {
        FontName = loaded.Graphics.FontName,
        FontSize = loaded.Graphics.FontSize,
        FontFit  = FontFitMode.Uniform,
    },
};
```

A configuration assigned in code is used as-is; it replaces the loaded one and is not merged with the .cfg files.

### Configuration from code only

`TSharpVisionRuntime.UseConfiguration(configuration)` makes `Configure` and `Run` apply that configuration and never look for, open or parse a TSharpVision `.cfg` file. A `.cfg` file beside the executable or in the working directory then has no effect. Together with `UseDriver` the application's configuration and driver are fixed in code:

```csharp
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Drivers.Console;

TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
{
    Localization = new LocalizationConfiguration { Language = "cs" },   // omit for English
});
TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
return TSharpVisionRuntime.Run(() => new TApplication(), "My application");
```

`new TSharpVisionConfiguration()` gives the defaults: English, the title passed to `Run` or `Configure` (else the entry assembly name), automatic driver selection unless `UseDriver` names one, and default fonts. Driver sections such as `[sdl]` go in `RawSections`. Call `UseConfiguration` once at startup; it holds for the rest of the process, and a later call replaces the configuration applied by the next `Configure` or `Run`.

This removes TSharpVision's own configuration files as an input; it does not isolate the process from its environment. A driver named with `UseDriver` ignores `TSHARPVISION_DRIVER`, `[driver] name` and the driver decorator. Under discovery `TSHARPVISION_DRIVER` still selects the driver, and drivers still read their documented diagnostic variables (see [Environment variables](environment-variables.md)).

## Explicit RGB cell colours

TSharpVision 2.0 gives every `TScreenChar` two optional exact colours next to its classic `Attr`:
`ForegroundRgb` and `BackgroundRgb` (`TColorRGB?`). `null` — the default — means "the palette colour of `Attr`"; any
24-bit value, black included, is an explicit colour. The cell is 16 bytes (two packed 4-byte channels, no flag bits).

```csharp
var b = new TDrawBuffer(cells);
b.moveChar(0, ' ', GetColor(1), size.x);                          // palette colours (themed in Styled presentation)
b.moveStr(1, "Fixed", 0x1F, new TColorRGB(0xF0F0E8), new TColorRGB(0x8B1E3F)); // fixed RGB, identical in every theme
b.moveChar(10, '█', 0x1E, 4, new TColorRGB(0xFF8000), null);     // explicit FG over the palette BG
b.moveChar(16, ' ', 0x1E, 4, null, new TColorRGB(0x204020));     // palette FG over an explicit BG
b.putRgbColors(10, null, null, 10);                               // back to the palette for both channels
```

The `TColorAttr` you pass is the palette fallback that drivers without RGB output draw. Rules per writer:

| Write | Explicit RGB of the written cells |
|---|---|
| `moveChar` / `moveStr` / `moveCStr` / `moveBuf` with a non-zero attribute, `putAttribute`, `moveChar(…, '\0', attr, …)` | reset (a new palette colour) |
| the same with attribute 0, `putChar` (glyph-only) | kept |
| the RGB overloads of `moveChar` / `moveStr`, `putRgbColors` | set to the given values (`null` = palette) |
| copies of whole cells (`WriteLine`/`WriteBuf`, group buffers, scrolling, driver snapshots) | kept |
| a classic shadow (`0x08`) | reset |
| assigning the public `Attr` field directly | unchanged — assign a new cell or call `ResetRgbColors()` |

A wide cluster written by an RGB overload gets the colours on its lead and trail cells alike; its glyph ink is the
lead's foreground, each cell paints its own background.

Driver support: the SDL GPU driver (Classic and Styled) and the SDL renderer draw explicit channels exactly. In Styled
presentation they are not remapped by the theme (see [cell palette](styled-themes.md#cell-palette)); the
physical palette (Amber, Green, Grayscale) still transforms the whole frame, explicit colours included. The ANSI
terminal, the Windows console and `NullDriver` draw the cell's `Attr` (the documented fallback); `SupportsTrueColor`
is unchanged.

## Headless

`NullDriver` is included in core. Without a programmed exit, its event loop would wait for input indefinitely. This example exits on its first idle pass:

```csharp
using System;
using TSharpVision;
using TSharpVision.Constants;

Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", "NullDriver");
return TSharpVisionRuntime.Run(() => new HeadlessApp(), "Headless check");

sealed class HeadlessApp : TApplication
{
    public override void Idle()
    {
        base.Idle();
        EndModal(Views.cmQuit);
    }
}
```

The interactive examples show an empty desktop; Alt+X exits.

## Idle wait and application deadlines

`TProgram.GetEvent` remains a nonblocking probe when called outside a framework event loop.
Inside `TGroup.Execute` and menu loops it performs one `Idle()` pass after empty input,
then waits when no queued event, targeted post, pending event, modal termination or rendering
work remains. `PumpMessages` is nonblocking for every built-in driver. Posts and input are
delivered on the UI thread after waking, including during nested modal execution.

`IDriver` is unchanged. Drivers may additionally implement `IIdleWaitDriver.WaitForEvent(int,
WaitHandle)`. The timeout is a maximum in milliseconds (`-1` means no application deadline).
The supplied framework signal is borrowed: never reset, dispose or retain it after returning.
Wait on native input and that signal together, shorten the wait for driver deadlines, and return
immediately for native or rendering work already pending. Throw on native wait failure; interrupt
an active wait before releasing driver resources during shutdown. Framework queue details remain
internal. Legacy drivers use a wakeable framework wait capped at 100 ms before probing native input.

An application that needs periodic Idle work overrides `protected virtual int GetIdleWaitTimeout()`.
Return the remaining time until the earliest required work, computed from a monotonic clock;
perform expired work in `Idle`, then advance its deadline. Return `-1` when no deadline exists.
If a background producer adds an earlier deadline, queue an ordinary framework event or use
`TView.Post` so the UI can recompute it promptly. Existing Idle overrides still run on each empty
pass, but continuous Idle invocation is no longer promised. `DoNotReleaseCPU != 0` deliberately
bypasses waiting and retains continuous execution.

Win32 Console waits on the borrowed console input handle and framework signal together. ANSI
Terminal polls stdin plus a managed-wake pipe, using the earlier of the application deadline,
the decoder's remaining 50 ms standalone Esc deadline, and a 100 ms resize-probe deadline.
SDL renderer and GPU bridge managed wakes into registered SDL user events. Their native wait
has a 1000 ms safety deadline to detect a failed/filtered user-event wake; normal posts and
native input interrupt it immediately. The safety deadline is a failure-detection bound, not
an input-latency bound. Dirty rendering bypasses waiting.

Use queued `cmQuit` for cross-thread termination (the lifecycle Ctrl+C handler already does this).
While a modal is active, queued quit is routed to the application's virtual handler on the UI thread;
once accepted, nested groups and menus unwind through `cmCancel` before root quit validation.
Driver disposal interrupts native waiting and propagates through normal lifecycle cleanup.
View-tree mutation and application teardown otherwise retain the framework's UI-thread ownership rules.

The nonshipping `diagnostics/TSharpVision.Diagnostics.IdleWait` project measures 15 seconds of
idle process CPU and loop passes. Run its executable with `console` or `sdl` and an output JSON
path. Add `validate` as the third argument for native key/mouse/resize, queue/Post and quit latency.
The console diagnostic allocates and hides its own console. SDL measurement uses an actual window.

## Optional driver extensions (1.1.0)

Set `TSHARPVISION_DRIVER_DECORATOR` before startup to the assembly-qualified type name of an `IDriverDecorator` implementation, and deploy its assembly beside the application. The factory resolves the type and constructs it with `Activator.CreateInstance`; provide a parameterless constructor. Empty or whitespace-only values leave decoration disabled. The provider receives the selected, uninitialized backend and the requested backend name in `Decorate(IDriver backend, string? requestedBackend)`. With decoration enabled, a startup failure does not fall back to another backend. Provider activation errors, exceptions and null results fail startup.

Ownership transfers only after `Decorate` returns a non-null driver. Until then the factory owns the backend and disposes it on failure if it implements `IDisposable`, without calling `Shutdown`; a failing provider must not dispose it. Returning the backend itself is allowed. After successful decoration, the returned driver owns backend initialization and shutdown. A wrapper must undo its own partial initialization before throwing and shut down the backend exactly once, without also disposing an already shut-down backend. The provider is a stateless, single-use factory and is never disposed by the framework. It must not select, initialize or shut down the backend during decoration.

An active driver may implement `IEventLoopObserver.OnIdleBoundary(TProgram application)`. The base `GetEvent` calls it on the UI thread after `Idle`, before waiting, when pending input and posted queues are empty. Owning and nested modal loops are observed; direct probes outside a loop and terminated or shut-down programs are excluded. Callbacks are not reentered, including through a nested modal loop. This boundary does not guarantee asynchronous quiescence or completed rendering/presentation. Keep work short and synchronous, never wait for GPU fences, tasks, transport I/O or timers, and do not retain borrowed screen buffers. Exceptions propagate to the running loop. Queueing work or waking the loop during the callback prevents sleeping in that pass.

`IGridSizeDriver.SetGridSize(ushort columns, ushort rows)` is an optional owner-thread request implemented by both `SDLDriver` and `SDLGpuDriver`. Before initialization it sets the initial grid; after initialization it resizes the native window through normal resize handling. Requests require at least two columns and one row and may throw if the host rejects the geometry. Check the actual geometry; the call does not guarantee drawing or presentation completion.

`TEventQueue.WakeEventLoop()` signals the event-loop wait without adding an input event. Use it when the loop must reconsider work or deadlines; view-tree access and application teardown still belong to the UI thread. Drivers and wrappers need only implement the optional interfaces they support; an observer or grid-size interface on an underlying backend is visible to the framework only if the active wrapper exposes it.
