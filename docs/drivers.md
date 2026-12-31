# Drivers

Drivers render the core cell grid and translate host input. Select `TSHARPVISION_DRIVER` before runtime startup, or configure `[driver] name`; both accept the same names. The portable aliases `sdl` (`SDLGpuDriver`) and `console` or `terminal` (the native text driver: `Win32ConsoleDriver` on Windows, `AnsiTerminalDriver` on Linux and macOS) work on every OS, and an exact driver name selects exactly that driver. The environment takes precedence; otherwise the highest-priority installed driver for the OS is selected, preferring `SDLGpuDriver`, then `SDLDriver`, then the native text driver. An unavailable name prints a warning and falls back to the default, possibly `NullDriver`. At startup, an automatically selected `SDLGpuDriver` (or the `sdl` alias) that cannot create a GPU device or claim its window is replaced by `SDLDriver` once; see [SDL](#sdl). See [Environment variables](environment-variables.md#tsharpvision_driver) for the full table.

The runtime reads the user's `.tsvision.cfg`, then overlays `<AssemblyName>.cfg` beside the executable; the working directory is never searched. An application that calls `TSharpVisionRuntime.UseConfiguration` reads neither file (see [Configuration from code only](#configuration-from-code-only)). Driver discovery expects ordinary assembly files in the application output.

An application can instead name its driver in code with `TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver())`, optionally with a fallback (`UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver())`). The framework then starts that driver when the application starts, without discovery, `TSHARPVISION_DRIVER` or `[driver] name`. Native AOT applications must do this; see [Platform support](platform-support.md#native-aot).

| Driver | Host/output | Input limits |
|---|---|---|
| `Win32ConsoleDriver` | Windows console cells | Release and modifier reports; repeat counts are not expanded |
| `SDLDriver` / `SDLGpuDriver` | Desktop window, renderer / GPU | Native repeat and releases; separate Unicode/IME text input |
| `AnsiTerminalDriver` | Linux/macOS ANSI terminal | Release/modifier capabilities depend on negotiated flags |
| `NullDriver` | Headless | No interactive input |

The [event model](architecture/event-model.md) explains payloads, routing and terminal capability negotiation.

## Configuration files

Settings come from two text files, both optional: `.tsvision.cfg` in the user's home folder, and `<AssemblyName>.cfg` beside the executable, which wins for each key it sets. Where a setting also has an [environment variable](environment-variables.md), the variable wins over both.

```ini
; a comment starts with ; or #
[driver]
name=sdl

[graphics]
fontName=Cascadia Mono
fontSize=18

[sdl]
style=modern-light
```

| Section | Key | Values | Default | Read by |
|---|---|---|---|---|
| `[driver]` | `name` | `sdl`, `console`, `terminal` or an [exact name](environment-variables.md#exact-driver-names) | the best installed driver | the runtime |
| `[graphics]` | `fontName` | a font name, a file name or the path of a `.ttf` or `.tvf` file | a monospace font of the system | both SDL drivers |
| `[graphics]` | `fontSize` | points, a whole number | 20 | both SDL drivers |
| `[graphics]` | `fontFit` | `Condense`, `Uniform` ([font fitting](#fonts-and-font-fitting)) | `Condense` | both SDL drivers |
| `[graphics]` | `palette` | a [physical palette](views/display-presets.md) such as `Amber` | `Default` | `SDLGpuDriver` |
| `[graphics]` | `effect` | a [display effect](views/display-presets.md) such as `Scanlines` | `Default` | `SDLGpuDriver` |
| `[localization]` | `language` | `cs`, `de`, `en`, `es`, `fr`, `it`, `pl`, `sk` ([localization](localization.md)) | English | the runtime |
| `[sdl]` | `style` | `classic`, `modern-light`, `modern-dark` or the id of a [theme](theme-deployment.md) | `classic` | `SDLGpuDriver` |
| `[sdl]` | `themesDirectory` | a folder; a relative path starts at the executable's folder | `themes` | `SDLGpuDriver` |
| `[sdl]` | `fontScale` | `N` or `NxM`, 1 to 16 ([bitmap fonts](#bitmap-tvf-base-fonts)) | from `fontSize` | both, with a `.tvf` font |
| `[sdl]` | `graphicGlyphs` | `builtIn`, `fontPreferred`, `fontOnly` | `builtIn` | both, with a `.tvf` font |
| `[sdl]` | `backend` | `direct3d12`, `vulkan`, `metal` | SDL chooses | `SDLGpuDriver` |
| `[sdl]` | `presentMode` | `immediate`, `vsync`, `mailbox` | `immediate` | `SDLGpuDriver` |
| `[sdl]` | `allowedFrames` | `1`, `2`, `3` | that of SDL | `SDLGpuDriver` |
| `[sdl]` | `diagnostics` | `1`, `verbose` | off | `SDLGpuDriver` |

- Names of sections and keys, and the values listed here, are not case-sensitive. Blanks around a name or a value are dropped. A comment needs a line of its own.
- Unknown sections and keys are ignored without a message, so check the spelling when a setting has no effect.
- An unknown `fontFit` stops the start with an error.
- The files are read once, when the application starts.

## Console

Install `TSharpVision.Drivers.Console` and run in an attached Windows console, including Windows Terminal. Redirected handles and IDE output panes can leave the driver unattached with no UI. Native key records are preserved, but `wRepeatCount` is not expanded into multiple framework events.

Wide East Asian characters are written as leading and trailing cell pairs. When the console belongs to Windows Terminal (recognised by its pseudo-console window and owner, not by `WT_SESSION`), rows that hold emoji or other multi-character clusters are written as VT text so Windows Terminal draws them in colour; other hosts, including conhost, get a monochrome emoji or the base character of a sequence. `TSHARPVISION_WIN32_OUTPUT` overrides the choice. See [Unicode text and screen cells](architecture/unicode-text.md).

```csharp
using TSharpVision;
using TSharpVision.Drivers.Console;

TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

## ANSI terminal

Install `TSharpVision.Drivers.Terminal` for an interactive UTF-8 Linux/macOS TTY with xterm-style ANSI support. Rendering, mouse reports and key delivery depend on the emulator. The driver enters raw mode and the alternate screen, and restores terminal modes and screen state on shutdown, and also when SIGTERM or SIGHUP ends the process. An application that cancels such a signal should register its handler after the driver has started; with an earlier one the driver leaves the screen first and comes back about a second later. Until that handler has cancelled the signal or returned, however long it works, the terminal stays with the shell, because the process may end at any moment; a handler that asks the user first must therefore set `Cancel` before it asks and, if the user agrees, end the application normally instead of setting `Cancel` back. While it runs, automatic wrap at the right margin is off; every grapheme cluster is written whole and the cursor is placed after each wide or multi-character cluster, so a terminal that measures a character differently cannot shift the rest of the row. Its Windows initialization is a no-op; use Console there.

### Option as Alt in Terminal.app

Terminal.app on macOS sends the characters of the Option key, so Option+X types `≈` and is no Alt+X. Turn on **Use Option as Meta key** in Terminal > Settings > Profiles > Keyboard to use Option for the Alt shortcuts of menus and dialogs. The setting belongs to the profile and takes both Option keys: characters that need Option can then not be typed there. Without it, use the function keys and the menus. Command shortcuts belong to Terminal.app and do not reach the application.

### Signals

Limits when a signal ends or stops the process:

- When nobody reads the terminal, the driver gives up after a short time and restores the settings only. Modes of the emulator, such as mouse reports, can then stay on, and output that was on its way can still appear on the normal screen. `reset` clears both.
- Work that a handler of the application started before SIGHUP and that runs longer than a second is not recognised as part of that handler.
- After a stop and `fg` the driver takes the terminal again at the next `PumpMessages`. A host with its own loop has to call it.

```csharp
using TSharpVision;
using TSharpVision.Drivers.Terminal;

TSharpVisionRuntime.UseDriver(() => new AnsiTerminalDriver());
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

## SDL

Install `TSharpVision.Drivers.SDL`. Restore/publish must supply SDL3-CS native dependencies for the target OS and architecture. Both driver choices require a desktop display and a usable monospace font; [platform support](platform-support.md) covers assets and deployment limits.

```csharp
using TSharpVision;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Gpu;

TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

`SDLGpuDriver` uses the GPU, needs suitable graphics support and is the preferred SDL driver: automatic selection and the `sdl` alias choose it. `SDLDriver` uses SDL's renderer and is the compatibility path; to use it alone, write `UseDriver(() => new SDLDriver())`.

**Window size.** The window starts with 120 x 37 cells; the font decides how large that is. No configuration key changes the grid. An application can ask for another one before the driver starts:

```csharp
using TSharpVision;
using TSharpVision.Drivers.SDL.Gpu;

TSharpVisionRuntime.UseDriver(() =>
{
    var driver = new SDLGpuDriver();
    driver.SetGridSize(100, 30);   // columns, rows
    return driver;
});
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

**Startup fallback.** When `SDLGpuDriver` was chosen automatically (no driver configured, an unknown name, or the `sdl` alias), or with `UseDriver` and a fallback as above, and SDL cannot create a GPU device or claim the window for it (no Direct3D 12/Vulkan/Metal support, a remote or virtual display), the driver releases its window, SDL and SDL_ttf, prints `[driver] SDLGpuDriver could not start: ...` and `[driver] SDLDriver started (fallback from SDLGpuDriver).` to standard error, and the application starts with `SDLDriver`. This happens once, at startup only. It does not happen when:

- the exact name `SDLGpuDriver` is configured, or a GPU backend is forced with `TSHARPVISION_SDLGPU_BACKEND` / `[sdl] backend` (the startup error is reported instead);
- SDL itself, the window or the font cannot start (both SDL drivers need them; the error is reported);
- a driver decorator (`TSHARPVISION_DRIVER_DECORATOR`) is active.

An own driver can take part in this. When its `Initialize` finds that it cannot run on this computer, it releases what it has taken and throws `DriverStartupFallbackException` with one line that says why. The driver of the `fallback` argument then starts instead, and both facts are printed as above; an application that gave no fallback gets an `InvalidOperationException` with that line. Any other exception means that something is broken: it is never answered with a fallback and reaches the application.

```csharp
public void Initialize()
{
    if (!PanelIsConnected())
        throw new DriverStartupFallbackException("no panel is connected");
    // ...
}
```

If `SDLDriver` fails too, one error names both failures. There is never a fallback to the Console or Terminal driver, and nothing changes after startup. To require the GPU, configure `SDLGpuDriver`; to avoid it, configure `SDLDriver`. The driver that started is `TDisplay.driver`. Platform-specific limits are listed in [Platform Support](platform-support.md#platform-notes). SDL key events carry identity and repeat/release information, while TextInput supplies Unicode and IME text separately.

Both SDL drivers create high-pixel-density windows and render at the window's native pixel density, for example 2× on a Retina display. The grid, window size in points and `fontSize` keep their meaning: glyphs are rasterised at `fontSize` times the density, and a density change re-rasterises them without a restart. Command, the Windows key and Super are reported as `kbMetaShift`. Wheel and trackpad scrolling follow the operating system's scrolling preference, such as macOS natural scrolling.

### Option keys on macOS

In both SDL drivers Left Option is Alt and Right Option types: Left Option+F is Alt+F and no character, Right Option+F is the character of the layout (`ƒ` on US English), and Right Option also starts the dead accents. A Right Option chord without a character is the Alt shortcut. A key that has no Alt shortcut, such as punctuation, Space or a letter outside ASCII like `ů`, types with Left Option what it types alone. Characters that need Option, such as `@ # { }` on a Czech layout, are therefore typed with **Right** Option.

To change this, set SDL's hint `SDL_MAC_OPTION_AS_ALT` in the environment, or in code before the application starts, to `none` (both Option keys type; a chord without a character is the shortcut), `only_right` or `both`.

### Held keys on macOS

A held key repeats, as on the other systems. SDL's own default would open the accents menu of macOS for a held letter, and the letter would not repeat; both SDL drivers turn that off for their own process, and the system setting stays as it is. To get the accents menu, set SDL's hint `SDL_MAC_PRESS_AND_HOLD` to `1` in the environment, or in code before the application starts. The dead accents of the Right Option key do not depend on it. A value that the user has stored in macOS for `ApplePressAndHoldEnabled` takes precedence over the hint.

SDL reads the hint once per process, when it first starts; a later change has no effect until the application is started again.

### Resizing on macOS

While the user drags a window edge, macOS keeps the main thread to itself: the picture is only stretched, and the application draws again after the button is released. A picture presented within the first milliseconds after that can be lost, so the drivers draw once more 100 ms after the last size change.

### Hosting in another SDL program

Drawing the interface into a window or on a device of another program is not a supported API in 2.0. The driver has it for internal use only, and the sample `TSharpVision.Samples.SDLHostedUI` builds only inside this repository. It is no template for applications.

A program that uses it all the same owns SDL and its hints; the driver sets none there. On macOS:

- Set `SDL_MAC_OPTION_AS_ALT` to `only_left`. Without it Left Option is still the shortcut key, but a chord that is a dead accent on the layout (Option+E, U, I, N on US English) starts the accent instead of the shortcut.
- Set `SDL_MAC_PRESS_AND_HOLD` to `0` before `SDL_Init` if held letters should repeat.
- A program that draws its own picture only on demand should present it once more after a window edge was dragged.

### Files and the icon of the window

Both SDL drivers can exchange files with other applications by dragging; see [Files dragged to and from other applications](drag-and-drop.md). `SdlDriverConfiguration.WindowIcon` gives the window an icon; see [The icon of an application](application-icon.md).

### Display presets and pixel graphics

`SDLGpuDriver` can also recolour its output with a physical palette (`Default`, the classic VGA mapping, or a green, amber or grayscale monitor) and apply one display effect (`Scanlines`, `Glow`, `Curvature` or `ShadowMask`), selected with `[graphics] palette=` and `effect=` or at run time; see [physical palettes and display effects](views/display-presets.md).

Only `SDLGpuDriver` implements these display presets (the optional `IPhysicalPaletteDriver` and `IDisplayEffectDriver` interfaces). `SDLDriver` ignores `palette=` and `effect=` and always draws `Default`; the text drivers and `NullDriver` are unaffected. `SDLGpuDriver` applies a physical palette once to the whole presented frame: text, pixel graphics and, under a styled theme, the theme's surfaces and logos (see [scope](views/display-presets.md#scope-the-whole-frame)).

Both SDL drivers implement the optional `IPixelGraphicsDriver` capability: per-owner layers of lines, filled rectangles and decoded RGBA images, drawn over the cell grid and clipped to pixel rectangles. `SDLGpuDriver` draws them in an instanced GPU pass and `SDLDriver` with SDL's renderer. The Console, Terminal and Null drivers do not implement it, and a driver decorator hides it unless it forwards the interface. Applications normally use it through the optional `TSharpVision.Graphics` package, whose views show a text fallback on drivers without the capability; see [showing an image in a window](graphics/image-preview.md).

#### How `SDLGpuDriver` draws

Everything of this driver runs on one thread, the one that starts it: window, events, fonts, drawing and presentation. SDL requires that for the window, its swapchain and SDL_ttf fonts. There is no render thread. Start and run the application on the process's main thread; `TView.Post` and queued events remain the way in from other threads.

- **Frames.** A pump of the event loop presents at most one frame. The driver asks for a swapchain image without waiting for one. When none is free, the newest frame is kept and tried again after 1, 2 and then every 4 ms, after about three refreshes ever more rarely up to every 100 ms; a newer frame replaces it. The loop neither spins nor misses input meanwhile. A slow operation (the first frame, a theme with new fonts, another cell size) holds the loop while it is drawn, typically for some tens of milliseconds and at the start longer.
- **Window that shows nothing.** While the window is hidden, minimized or reported as covered, nothing is presented; the newest frame is shown when it is visible again. Windows does not report covered windows to SDL, so there drawing continues behind other windows.
- **Present mode.** The mode that is asked for ([`TSHARPVISION_SDLGPU_PRESENT_MODE`](environment-variables.md#tsharpvision_sdlgpu_present_mode)) may not be available; with diagnostics on, the start-up line names both, `presentMode=` and `effectivePresentMode=`.
- **Failures.** When a frame cannot be drawn, the shader pipeline is built again and the frame is repeated; if that fails too, the CPU draws the cells (classic look). When SDL reports errors, the frame is tried again up to once a second, so a display change that passes is survived. If the errors last about half a minute, or nothing can draw, the application gets one `InvalidOperationException` that says why, from its event loop. A lost graphics device (a reset, a removed adapter) ends this way at once, because SDL can crash when such a device is used on; the application must be restarted to draw on the GPU again. An application with unsaved work can catch it around `Run`, save and end; nothing is drawn after it. A cell size or density whose fonts cannot be built is refused with a message on standard error, and the one before it stays.
- **Limits of SDL.** Asking for an image does not wait for one, but the Vulkan driver can still take time inside that call, for example while the window is being resized. See [Platform Support](platform-support.md#supported-platforms) for the backends of each system.

### Fonts and font fitting

The `[graphics]` section selects the font for both SDL drivers. The font and size determine the cell size, and therefore the size of the window for its [grid](#sdl):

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

#### Bitmap (.tvf) base fonts

`fontName` may name a `.tvf` bitmap font (an absolute path, or a path relative to the application directory, then the working directory). That font then owns the cell of both SDL drivers, the classic SDL renderer, the SDL GPU renderer and its CPU-compositing fallback:

```ini
[graphics]
fontName=fonts/MyFont-8x16.tvf
fontSize=20

[sdl]
; optional: a whole scale, one factor or across x down (1-16); without it fontSize chooses one
fontScale=2
; optional: where box drawing, blocks and shades come from: builtIn (default) | fontPreferred | fontOnly
graphicGlyphs=builtIn
```

- **Cell.** The logical cell is the font's native glyph box times whole factors: `fontScale`, else the one factor whose line is nearest to `fontSize × 4/3` pixels (with the default 20 pt: 8x16 → 2x, 8x8 and 8x10 → 3x, 6x6 → 4x). `fontSize` keeps its TrueType meaning; for a bitmap font it only picks this factor. The display density is applied once, to the factor: the drawable cell is `native × round(factor × density)` on each axis, so every source pixel is a whole rectangle of device pixels (at 125 %, a 2x factor becomes 3x; at 200 %, 4x). A drawable cell is at most 256 device pixels on a side.
- **Glyphs.** The font's Unicode map selects glyphs; a mapped blank glyph stays blank. `graphicGlyphs` applies to U+2500-259F as for a theme cell font: `builtIn` keeps the generated graphics, `fontPreferred` takes the font's where it has them, `fontOnly` never falls back (its replacement glyph U+FFFD, else blank). Characters the font does not map come from the default monospace TrueType font, fitted into the bitmap cell, and then from the fallback chain below; clusters (emoji, combining marks) are shaped by that face.
- **Without TrueType fonts.** A bitmap base font starts even when no monospace TrueType font is installed. Characters it does not map are then not drawn, and the styled presentation's UI text and theme cell fonts are unavailable; the log says so.
- **Errors.** A `.tvf` that is missing, damaged, of a newer TVF version or maps no character is reported in one line on stderr (`[SDLGpu] Base font: ...` or `[SDLRenderer] Base font: ...`) and the default monospace TrueType font is used, as for a TrueType name that is not found. An invalid `fontScale` or `graphicGlyphs` is reported and ignored. `fontScale` and `graphicGlyphs` do nothing with a TrueType base font.
- **Overrides.** `TSHARPVISION_SDL_FONT`, `TSHARPVISION_SDL_FONT_SCALE` and `TSHARPVISION_SDL_GRAPHIC_GLYPHS` replace `fontName`, `fontScale` and `graphicGlyphs` for one run (see [Environment variables](environment-variables.md)).
- **Diagnostics.** With `TSHARPVISION_SDLGPU_DIAGNOSTICS=1` (or `TSHARPVISION_SDL_DIAGNOSTICS=1` for `SDLDriver`) the log has `baseFont=... format=tvf native=WxH baseline=B scale=KxK pixelScale=PxP cell=... from=fontSize N|fontScale graphics=... outline=...`.

In the styled presentation of `SDLGpuDriver` a theme's cell font can own the cell instead; see `typography.cellGrid` in [Styled themes](styled-themes.md#font-owned-cell-grid).

The driver selects, scales and draws the font. To read, create, check or save a `.tvf` file in a program of your own use the package `TSharpVision.Graphics`, which needs no SDL: see [TVF format](tvf-format.md).

#### Emoji, East Asian text and other fonts

Characters the configured font does not cover come from fallback fonts, chosen once per grapheme cluster so that an emoji sequence, a flag or a character with combining marks is shaped as a whole by one font. On Windows the chain is Segoe UI Emoji (`seguiemj.ttf`), then Yu Gothic (`YuGothM.ttc`) or Microsoft YaHei (`msyh.ttc`), then Segoe UI Symbol (`seguisym.ttf`). An emoji variation selector (VS16) or an emoji modifier prefers the emoji font, a text variation selector (VS15) prefers the others. Emoji are sized to fit two cells and keep their own colours; other text is tinted with the cell's foreground. A cluster no font covers draws a missing-glyph box in its cells. Segoe UI Emoji has no flag glyphs, so flags draw their two letters. Fonts are not bundled. macOS and Linux have lists of their own, which are only partly tested. `TSHARPVISION_SDL_FALLBACK_FONTS` replaces the chain. On Linux the bundled SDL_ttf cannot draw Noto Color Emoji; the driver then uses the next font that has the character, or the missing-glyph box. On macOS, Apple Color Emoji cannot be drawn either; see [Platform Support](platform-support.md#macos). See [Unicode text and screen cells](architecture/unicode-text.md).

#### Typed configuration

`fontFit` is the typed `GraphicsDriverConfiguration.FontFit` property (enum `TSharpVision.Config.FontFitMode`), next to `FontName` and `FontSize`. Both SDL drivers read that property; the .cfg file and code produce the same value.

```csharp
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Drivers;

// Read the configured mode (after TSharpVisionRuntime.Configure or Run has loaded the .cfg files).
GraphicsDriverConfiguration graphics = ScreenDriverFactory.Configuration!.Graphics;
FontFitMode mode = graphics.FontFit;   // Condense unless configured

// Select a mode in code, without a .cfg file: before Run.
TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
{
    Graphics = new GraphicsDriverConfiguration
    {
        FontName = "consola.ttf",
        FontSize = 20,
        FontFit  = FontFitMode.Uniform,   // or FontFitMode.Condense
    },
});
```

`TSharpVisionConfiguration` and `GraphicsDriverConfiguration` are immutable (`init`). To keep the loaded .cfg values and override only the mode, call `TSharpVisionRuntime.Configure()` and give a new configuration built from the result to `UseConfiguration`, before `Run`:

```csharp
TSharpVisionConfiguration loaded = TSharpVisionRuntime.Configure();
TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
{
    Driver       = loaded.Driver,
    Localization = loaded.Localization,
    RawSections  = loaded.RawSections,   // [sdl] and other driver sections
    Graphics     = new GraphicsDriverConfiguration
    {
        FontName = loaded.Graphics.FontName,
        FontSize = loaded.Graphics.FontSize,
        Palette  = loaded.Graphics.Palette,
        Effect   = loaded.Graphics.Effect,
        FontFit  = FontFitMode.Uniform,
    },
});
```

#### SDL settings in code

What the `[sdl]` section of a .cfg file holds is `SdlDriverConfiguration` in code, from `TSharpVision.Drivers.SDL`. Put it into `DriverSections`:

```csharp
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu;

TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
{
    Graphics = new GraphicsDriverConfiguration { FontName = "fonts/MyFont-8x16.tvf" },
    DriverSections =
    [
        new SdlDriverConfiguration
        {
            Style = "modern-dark",        // classic, modern-light, modern-dark or the id of a theme
            ThemesDirectory = "themes",   // relative to the executable
            FontScale = "2",              // these two only with a .tvf font
            GraphicGlyphs = "fontPreferred",
        },
    ],
});
TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
return TSharpVisionRuntime.Run(() => new TApplication(), "TSharpVision");
```

The properties take the same text as the keys, and one that is not set has the same default. The environment variables of the [table](environment-variables.md) win over them, as they win over the file. The object replaces a section of its name in `RawSections` as a whole; to keep the values of the file and change one, call `Bind` with `loaded.GetRawSection("sdl")` first, if that is not null. Both are looked up in any case: `SDL` and `presentmode` are found as `sdl` and `presentMode`.

A configuration given in code is used as-is; it is not merged with the .cfg files. Do not assign `ScreenDriverFactory.Configuration` for this: `Configure` and `Run` set that property again, so the value is lost. It holds only in a program that calls neither.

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

`new TSharpVisionConfiguration()` gives the defaults: English, the title passed to `Run` or `Configure` (else the entry assembly name), automatic driver selection unless `UseDriver` names one, and default fonts. The `[sdl]` settings go in [`DriverSections`](#sdl-settings-in-code). A section of another driver goes in `RawSections`, by the names in its documentation. Call `UseConfiguration` once at startup; it holds for the rest of the process, and a later call replaces the configuration applied by the next `Configure` or `Run`.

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
terminal, the Windows console and `NullDriver` draw the cell's `Attr` (the documented fallback).

`IDriver.SupportsTrueColor` does not answer this question. It says whether the driver writes the 16 palette colours as
24-bit values, and is true for `AnsiTerminalDriver` only. No member of `IDriver` tells whether explicit RGB cells are drawn.

## Headless

`NullDriver` is included in core. Without a programmed exit, its event loop would wait for input indefinitely. This example exits on its first idle pass:

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;

TSharpVisionRuntime.UseDriver(() => new NullDriver());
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

To test an application without a screen, run it with `NullDriver` and drive it with [UI automation](architecture/automation.md): it finds controls, acts on them and waits until the event loop has handled everything.

## Clipboard

Each driver has a clipboard service of its own. It becomes `ClipboardService.Current` when the driver starts and goes away when it ends:

| Driver | Clipboard |
|---|---|
| `Win32ConsoleDriver` | Windows |
| `AnsiTerminalDriver` | macOS: `pbcopy` and `pbpaste`. Linux: `wl-copy` and `wl-paste`, else `xclip`, else `xsel`; one of them has to be in the `PATH` |
| `SDLDriver`, `SDLGpuDriver` | that of the system, through SDL |
| `NullDriver` | none |

An application can use another one, for example `InMemoryClipboardService` in a test or its own `IClipboardService`. Set it before `Run` or at any time later: `ClipboardService.Current = new InMemoryClipboardService();`. A service that the application has set stays, whatever drivers start and end, until the application sets another one. `ClipboardService.Reset()` leaves the choice to the driver again; that takes effect when the next driver starts. To have no clipboard at all, set a `NullClipboardService` of your own. How editors use it is in [Editors](editors/editor-architecture.md#clipboard).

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

## Optional driver extensions

Set `TSHARPVISION_DRIVER_DECORATOR` before startup to the assembly-qualified type name of an `IDriverDecorator` implementation, and deploy its assembly beside the application. The factory resolves the type and constructs it with `Activator.CreateInstance`; provide a parameterless constructor. Empty or whitespace-only values leave decoration disabled. The provider receives the selected, uninitialized backend and the requested backend name in `Decorate(IDriver backend, string? requestedBackend)`. With decoration enabled, a startup failure does not fall back to another backend. Provider activation errors, exceptions and null results fail startup.

Ownership transfers only after `Decorate` returns a non-null driver. Until then the factory owns the backend and disposes it on failure if it implements `IDisposable`, without calling `Shutdown`; a failing provider must not dispose it. Returning the backend itself is allowed. After successful decoration, the returned driver owns backend initialization and shutdown. A wrapper must undo its own partial initialization before throwing and shut down the backend exactly once, without also disposing an already shut-down backend. The provider is a stateless, single-use factory and is never disposed by the framework. It must not select, initialize or shut down the backend during decoration.

An active driver may implement `IEventLoopObserver.OnIdleBoundary(TProgram application)`. The base `GetEvent` calls it on the UI thread after `Idle`, before waiting, when pending input and posted queues are empty. Owning and nested modal loops are observed; direct probes outside a loop and terminated or shut-down programs are excluded. Callbacks are not reentered, including through a nested modal loop. This boundary does not guarantee asynchronous quiescence or completed rendering/presentation. Keep work short and synchronous, never wait for GPU fences, tasks, transport I/O or timers, and do not retain borrowed screen buffers. Exceptions propagate to the running loop. Queueing work or waking the loop during the callback prevents sleeping in that pass.

`IGridSizeDriver.SetGridSize(ushort columns, ushort rows)` is an optional owner-thread request implemented by both `SDLDriver` and `SDLGpuDriver`. Before initialization it sets the initial grid; after initialization it resizes the native window through normal resize handling. Requests require at least two columns and one row and may throw if the host rejects the geometry. Check the actual geometry; the call does not guarantee drawing or presentation completion.

`IPointerBoundaryDriver.ReportsPointerOutside` tells whether mouse events with a held button carry `Events.meOutside` when the pointer is outside the client area of the window. Both SDL drivers implement it; see [Starting only outside the window](drag-and-drop.md#starting-only-outside-the-window).

`TEventQueue.WakeEventLoop()` signals the event-loop wait without adding an input event. Use it when the loop must reconsider work or deadlines; view-tree access and application teardown still belong to the UI thread. Drivers and wrappers need only implement the optional interfaces they support; an observer or grid-size interface on an underlying backend is visible to the framework only if the active wrapper exposes it.
