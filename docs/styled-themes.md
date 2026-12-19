# Styled GPU themes (experimental)

> **Experimental.** Themes are part of the TSharpVision 2.0 semantic GPU rendering, in development for the 2.0 release. They
> work only with the SDL GPU driver (`SDLGpuDriver`) on a backend with the shader pipeline (Direct3D 12, Vulkan,
> Metal). The format and the configuration keys may change before release. A small public, driver-neutral
> control API is `IPresentationThemeService` ([below](#using-themes-in-your-application)). Released 1.x behaviour is
> unchanged: classic mode is the default and reads no theme files.

A theme decides how the SDL GPU driver *presents* the application's views: colours, metrics, a closed set of
decoration styles, the UI font and an optional desktop logo. It never changes the views themselves: the cell buffer,
focus, selection, values, cursor, scroll positions, window order and every hit region stay exactly what Turbo Vision
computes. A packaged application can therefore be re-branded by deploying a folder of data next to it, without
recompiling.

To create or edit a theme without writing JSON by hand, use the [Theme Designer](theme-designer.md).

## Built-in themes

The SDL GPU driver has exactly three built-in presentations. They need no file and are always available, also
when no themes directory exists.

| Id | What it is |
|---|---|
| `classic` | The classic cell renderer (default). Not a token set: it cannot be a base theme. |
| `modern-light` (aliases `light`, `modern`) | The light presentation. |
| `modern-dark` (alias `dark`) | The dark presentation. |

## Optional data themes

The Windows 3.1, Atari ST GEM and macOS families are **data-only themes**: one `theme.json` each, in the repository's
`themes/` folder, deployed next to an application like any external theme. They contain no code; the shapes they
select (bevels, sizing frames, striped titles, traffic lights, ...) are generic decoration styles of the driver, so a
theme can change or replace them without new binaries. They keep their former ids and names, and select exactly as
before when their folder is deployed; without it they are simply not listed (Classic and Modern still work).

| Id | Folder | Group | What it is |
|---|---|---|---|
| `windows-31` | `themes/windows-31/` | Retro | A Windows 3.1-inspired family. Grey faces, a navy active title, sizing frames, raised bevel buttons and window boxes, sunken fields, boxed scroll bars, dotted focus, crisp Microsoft Sans Serif (from the OS; Arial, Liberation Sans or DejaVu Sans when it is missing). |
| `atari-st-gem` | `themes/atari-st-gem/` | Retro | An Atari ST GEM-inspired family. Black outlines on white, striped active title bars with the caption on a plate, outlined closer and fuller boxes, inverted pressed buttons, filled check marks, a dithered desktop, crisp UI text in `SF Atarian System.ttf` from its folder (the cell font before), and its letters in cells. |
| `atari-8` | `themes/atari-8/` | Retro | An Atari 8-bit-inspired family for menu bars, status lines and settings dialogs. Deep navy surfaces, cyan lines, title and selection bands with navy ink, amber key hints, square edges, no shadows, crisp UI text in `atarcc__.ttf` from its folder, and cell text too. |
| `macos-light` | `themes/macos-light/` | macOS | A macOS-inspired light family. Modern geometry with larger window radii, a blue accent, a wide translucent focus ring and red / yellow / green traffic-light close, minimize and zoom controls at the left of the title. |
| `macos-dark` | `themes/macos-dark/` | macOS | The same shapes on dark graphite surfaces. |

The four packaged theme files are self-contained (every colour token, all 16 cell colours, every decoration, every set
metric, the typography; `atari-8` states only what differs from `modern-dark`); `windows-31`, `atari-st-gem` and `macos-light` name `modern-light` as `baseTheme`, `macos-dark` names
`modern-dark`, and only unset optional metrics (window/menu radius formulas, shadow offset, scroll-bar thickness) come
from the base. The fixtures `win31-teal-example` and `scrollbar-thickness-fixture` extend `windows-31`: deploy the Retro
group with them. They are reported as `External` by `IPresentationThemeService` (folder name = id) and are reloadable.
The packaged themes reproduce the former built-in definitions value for value (a test compares every field), except
the GEM UI font and the GEM `cellFont`, which were added later.

**Minimize gadget.** A window that opts in with `wfMinimize` (and sits on the desktop) gets a minimize gadget
in every presentation, shown only while it can minimize now: Classic draws `[↓]` left of `[↑]` (the window number moves
left), Modern a dash, Windows 3.1 a down-triangle bevel box beside the maximise box, GEM an "iconifier" box, macOS the
yellow light. External themes need no new key: the minimize mark follows the family's `zoomIcon`. Windows that do not
set `wfMinimize`, dialogs and modal views look and act exactly as before. Minimized windows come back through
*Window → Window list…* (Alt+0) or Alt+number. The Window List is Core's `TWindowListDialog`; any
application can open it with `TWindowListDialog.Run(DeskTop)` from a command of its own.

**Inactive windows in macOS Light / Dark.** An inactive window shows neutral grey lights (`trafficInactive`)
in the slots of the gadgets it really has (close, minimize, zoom); a missing gadget leaves its slot empty. They are
drawn only: no hover marks, no Move cursor, and a click on them activates the window and does nothing else (the slots
deliver to a plain title cell), so a second click operates the then coloured light. Classic and every other family show
no gadgets on inactive frames, as before.

The retro families recreate period visual cues from primitives. They are not pixel copies of the original systems,
and no ROMs or bitmaps are bundled. The driver bundles no font; the two Atari folders carry one font file each. Any built-in or deployed data theme can be a `baseTheme`; see
`themes/win31-teal-example`.

## Deployment layout

```
MyApp.exe
themes/
  acme-corporate/
    theme.json
    logo.png
    fonts/Brand-Regular.ttf      (optional, only if you ship a font you may redistribute)
  another-theme/
    theme.json
```

* The themes directory is `themes` next to the executable (`AppContext.BaseDirectory`). Override it with
  `[sdl] themesDirectory=...` in the application's `.cfg` file or `TSHARPVISION_SDLGPU_THEMES_DIR`. A relative value
  is resolved against the executable's folder, never against the current directory.
* Each theme is one sub-folder with a `theme.json`. Only the first level is read (no recursive scan), folders whose
  name starts with `.` are skipped, at most 64 folders are read (sorted by name), and a folder that is a symbolic link
  or junction is refused.
* Start an application in a theme with `[sdl] style=<id>` or `TSHARPVISION_SDLGPU_STYLE=<id>` (built-in or external).
  An unknown or invalid id prints one warning and the application starts in classic. External ids match
  case-insensitively (`Windows-31` selects `windows-31`).

## Packaging and deploying optional themes

A theme is deployed by copying its folder; nothing is registered, compiled or downloaded. The driver never reads user
profile folders, the current directory or the network: only the one themes directory above, and only at startup (when a
non-built-in style is configured or the theme list is requested), on *Rescan* and on *Reload*.

**Minimal deployment** (Classic, Modern Light, Modern Dark): ship the application only. No `themes` folder is needed.

**Full deployment** (all seven styled themes, as TVDemo):

```
MyApp(.exe)
themes/
  windows-31/theme.json        Retro group
  atari-st-gem/theme.json      Retro group
               SF Atarian System.ttf
  atari-8/theme.json           Retro group
          atarcc__.ttf
  macos-light/theme.json       macOS group
  macos-dark/theme.json        macOS group
  my-brand/theme.json          your own, e.g. "baseTheme": "macos-dark"
```

Deploy any subset, each folder whole (a theme that names a font file is invalid without it): each is independent, except that a theme naming another external theme as `baseTheme` needs
that folder too (a missing base is reported as `base theme 'windows-31' not found in the themes directory (deploy the
theme folder that defines it)`, and the dependent theme is listed as invalid; nothing else is affected).

**From MSBuild** (copied on build and on `dotnet publish`, independent of the working directory), pick the folders you
want from a checkout or a copy of the repository's `themes/` folder:

```xml
<ItemGroup>
  <!-- Optional TSharpVision data themes: one line per folder you deploy. -->
  <None Include="path\to\themes\windows-31\**\*" Link="themes\windows-31\%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />
  <None Include="path\to\themes\macos-dark\**\*" Link="themes\macos-dark\%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

The `Link` names the `themes\<id>\` folder, which the driver needs (one level below `themes`). TVDemo copies the whole
folder with `..\..\themes\**\*` and `Link="themes\%(RecursiveDir)..."`, so its build and publish output carry all five
data themes with their fonts, the example fixtures, the schema and the README.

**Removing a theme**: delete its folder. On the next *Rescan* it disappears from the list; if it was active, it stays
active (last known good) until another theme is applied, *Reload* reports that it is no longer in the themes directory,
and it can no longer be re-applied. `PreserveNewest` never deletes files: clean the output folder when you drop a theme
from a project.

**Upgrading a theme** without touching the driver: replace its `theme.json` (and assets) and use *Reload current theme*
or restart. The id stays the same, so configurations keep working. A broken file is listed as invalid and the last good
version stays active.

**Distributing your own theme**: a folder with `theme.json` (plus optional `logo.png` and redistributable fonts), named
after its id. Users copy it into the application's `themes` folder. Build on a data theme by naming it in `baseTheme`
and shipping or requiring that folder.

NuGet: there is no theme package (the repository packs an explicit allowlist of library and tool projects). A
content-only package per group, `contentFiles` plus a `buildTransitive` copy rule and no assembly, is the proposed shape
if one is wanted.

## `theme.json` (schema version 1)

```json
{
  "schemaVersion": 1,
  "id": "acme-corporate",
  "name": "ACME Corporate",
  "description": "optional",
  "baseTheme": "modern-light",
  "appearance": "light",
  "colors":     { "accent": "#0E7C7B", "focusRing": "#0E7C7BB0" },
  "metrics":    { "controlRadius": 3, "windowRadius": 6 },
  "decoration": { "corners": "rounded", "buttons": "flat", "shadows": "soft" },
  "typography": { "uiFont": "system:verdana.ttf", "uiFontSemibold": "system:verdanab.ttf", "sizeScale": 0.92 },
  "assets":     { "logo": { "path": "logo.png", "placement": "bottom-right", "maxWidthCells": 22, "maxHeightCells": 5, "opacity": 0.9 } }
}
```

Unknown keys are errors, so a typo is reported instead of silently ignored. `themes/theme.schema.json` describes the
same format for editors that validate JSON. Comments and trailing commas are accepted.

| Key | Required | Meaning |
|---|---|---|
| `schemaVersion` | yes | `1`. Other versions are refused with a clear message. |
| `id` | yes | 1–48 characters `a-z`, `0-9`, `-`; unique; must not be a built-in id or alias (`classic`, `modern-light`, `light`, `modern`, `experimental`, `experimental-neutral`, `modern-dark`, `dark`, `experimental-alt`, `experimental-warm`). The data themes' ids are ordinary external ids; when two folders define one id the first folder (by name) wins and the other is listed as a duplicate. |
| `name` | yes | Display name (≤ 64 characters). |
| `description` | no | One line for theme lists (≤ 512 printable characters; shown by TVDemo's Theme window, exposed as `PresentationThemeInfo.Description`). Not inherited. |
| `baseTheme` | yes | A built-in (`modern-light`, `modern-dark`) or another external theme id, such as the data themes `windows-31`, `atari-st-gem`, `macos-light`, `macos-dark` when their folder is deployed. Inheritance is resolved deterministically; cycles, missing or invalid bases and chains deeper than 8 are errors. |
| `appearance` | no | `light` or `dark` (inherited when absent). |
| `colors` | no | Colour tokens, `#RRGGBB` or `#RRGGBBAA` (straight alpha). Unset tokens come from the base. |
| `metrics` | no | Numbers in device-independent pixels (multiplied by the display density). |
| `decoration` | no | One value per style, from a closed list. |
| `typography` | no | UI text font, cell font, rendering and title typography. Keys merge over the base theme's typography one by one (setting `uiFont` also resets the semibold face unless `uiFontSemibold` is given). |
| `assets` | no | `logo` only in this version. |

### Colour tokens

`desktop`, `desktopPattern` (the dots of `decoration.desktopPattern`; defaults to `desktop`), `panel`, `panelBorder`, `titleActive`, `titleInactive`, `titleSeparator`, `windowShadow`, `text`,
`textSecondary`, `textDisabled`, `titleText`, `titleTextInactive`, `accent`, `accentHover`, `accentPressed`,
`onAccent`, `focusRing`, `field`, `fieldBorder`, `fieldBorderHover`, `fieldText`, `selection`, `selectionText`,
`caret`, `button`, `buttonBorder`, `buttonBorderHover`, `buttonHover`, `buttonPressed`, `buttonText`, `buttonShadow`,
`bevelLight`, `bevelDark`, `checkBox`, `checkBorder`, `checkHover`, `list`, `listBorder`, `listText`, `listSelected`,
`listSelectedText`, `listHover`, `separator`, `track`, `thumb`, `thumbHover`, `arrow`, `menuBar`, `menu`,
`menuBorder`, `statusBar`, `barText`, `barHotkey`, `barHover`, `barOpen`, `barBorder`, `closeButton`,
`closeButtonHover`, `icon`, `iconOnHover`, and (used only by `windowButtons: "traffic"`; every theme inherits macOS-like defaults) `trafficClose`, `trafficMinimize`, `trafficZoom`, `trafficBorder`, `trafficIcon`, and `trafficInactive`, the neutral fill of the render-only lights of inactive windows.
The hotkey emphasis colours (see `hotkeyEmphasis` below) are `hotkey`, the hotkey letter of a label, check
item, menu item or button on its panel, menu or button surface, and `hotkeyOnAccent`, the same on an accent surface
(the selected menu item, an `inverse` menu-bar title, an `accent` default button, a pressed `outline` button). The menu
bar titles and the status line keep `barHotkey`. A disabled item's hotkey is drawn in `textDisabled`, like the rest of
its text. Themes that do not set these keys inherit them from their base theme.

Every built-in theme draws hotkeys in red, in the spirit of Turbo Vision: a darker red on light surfaces, a
lighter red on dark surfaces, and yellow on accent surfaces. Each value was chosen by its WCAG contrast on the surfaces
it is actually drawn on (panel, menu, hovered menu item, button at rest / hover / pressed, menu bar, status line, hovered
and open bar title, and the accent states).

| Theme | `hotkey` (lowest contrast) | `barHotkey` (lowest) | `hotkeyOnAccent` (accent / hover / pressed) |
|---|---|---|---|
| `modern-light` | `#B01C1C` 5.02:1 (pressed button) | `#B01C1C` 5.02:1 (open title) | `#FFFF80` 5.18 / 4.64 / 6.05 |
| `modern-dark` | `#FFA8A8` 4.87:1 (hovered button) | `#FFA8A8` 5.67:1 (open title) | `#FFFF80` 5.12 / 4.94 / 5.48 |
| `windows-31` | `#A00000` 4.63:1 (grey faces) | `#A00000` 4.63:1 (status line) | `#FFFF00` 14.9 (navy selection) |
| `atari-st-gem` | `#9E0000` 6.86:1 (hovered button) | `#9E0000` 6.86:1 (hovered title) | `#FF9C9C` on black |
| `macos-light` | `#B01C1C` 5.32:1 (pressed button) | `#B01C1C` 4.70:1 (open title) | `#FFFF80` 5.29 / 4.75 / 7.01 |
| `macos-dark` | `#FFBDBD` 4.68:1 (hovered button) | `#FFA0A0` 4.97:1 (open title) | `#FFFF80` 4.91 / 4.98 / 6.57 |

The accent surfaces are dark enough for both (Modern Light `accent` / `accentHover`
`#2A64D0` / `#2F6CDA`, Modern Dark `#2C66CC` / `#2D68D2`, macOS Dark `accentHover` `#0F6AD0`), so both the white
on-accent text and the yellow hotkey reach 4.5:1 on every accent state of every built-in theme.

The `link` key is the colour of a help cross-reference on the help document surface (`list`); the selected
link is drawn on the accent with `onAccent`. Built-ins: Modern Light `#1A5FB4`, Modern Dark `#7CB0FF`, Windows 3.1
`#008000`, Atari ST GEM `#0000B6`, macOS Light `#0058C8`, macOS Dark `#5CA8FF` (each at least 4.5:1 on `list`).
Themes that do not set it inherit it from their base.
An external theme can choose its own values with the existing keys, for example
`"colors": { "hotkey": "#7A0000", "barHotkey": "#7A0000", "hotkeyOnAccent": "#FFD700" }`; a theme that sets none of
them inherits its base theme's values (the shipped example themes keep their own `barHotkey`).

Readability is checked when a theme loads: text/panel, button text, text on the accent, field text, bar text, title
text and list text below WCAG AA (4.5:1) are reported as **warnings** (the theme still loads). Translucent colours
are measured as composited over their surface. `selectionText` on `selection`, the
selection of fields and memos, is checked after those seven. The [Theme Designer](theme-designer.md#contrast) reports
the other pairs the renderer draws.

### Cell palette

Content that has no styled adapter — editors, help text, a game grid, any custom `TView.Draw()` — is drawn from its
cells (`Keep`). In a styled frame those cells take the theme's **cell palette**: one colour for each of the 16 classic
colour indices, used for both the foreground and the background channel (a set high bit is a bright background; there
is no blink). Classic presentation keeps the VGA colours, unchanged.

```json
"cellPalette": { "blue": "#2A54A6", "cyan": "#00838F", "yellow": "#FFD75E" }
```

Keys: `black`, `blue`, `green`, `cyan`, `red`, `magenta`, `brown`, `lightGray`, `darkGray`, `lightBlue`, `lightGreen`,
`lightCyan`, `lightRed`, `lightMagenta`, `yellow`, `white`; values are opaque `#RRGGBB`. Every key is optional and
inherited from `baseTheme`, so an existing `theme.json` without the section loads unchanged and takes its base's palette.
An unknown key or a value with alpha makes the theme invalid.

The mapping is by **index**, deterministic: a `TColorAttr` is an already resolved index pair, so the `TPalette` role that
produced it is unknown and roles sharing an index share the mapped colour. Components with a styled adapter keep their
semantic tokens (a `GlyphOnly` label's ink, a `Replace` button) as before. Each built-in palette keeps the 16 hues
apart (every pair at least 40 RGB units apart, the 12 chromatic indices visibly saturated), so coloured content stays
distinguishable: Modern Light / Dark use softened modern hues, Windows 3.1 the period's 16 standard colours, Atari ST
GEM the same hues on the ST's 3-bit channel levels, macOS Light / Dark system-style hues. The blue,
yellow and light-green entries of the light themes (and light green of the dark ones) so that the classic blue-window
content pairs — `0x1E`, `0x1F`, `0x17`, `0x71`, `0x1A` (editors, outline, table and hex views, file viewer) — read at
4.5:1 or better in every built-in theme.

**Help text** cannot be served by one palette entry set: black on cyan (`0x30`) and the yellow link on cyan (`0x3E`)
need opposite cyan lightness, and a dark yellow would break yellow-on-blue editor text. So `THelpViewer` has a styled
adapter: the topic stays grid-exact cells on a document surface (`list`, `listText`), links take `link`,
the selected link the accent. A viewer with page colors of its own
([THelpColors](views/help-search.md#page-colors-experimental)) keeps those exact colors instead.
`TOutline` is drawn as a list well (rows and selection like a list box; tree connectors in
`textSecondary`). The classic help and outline colours are unchanged.

**Memos**: a stock `TMemo` has a styled adapter. A theme whose cell palette reads both of a memo's
pairs at 4.5:1 (`0x30` text, `0x2F` selection) keeps those colours. Any other theme draws the memo as a multi-line input
field with `field`, `fieldText`, `selection`, `selectionText` and `caret`. Text, selection, caret position, scroll bars
and editing are the same. A subclass with its own `Draw` or `GetPalette` keeps its cells, and Classic is unchanged.

**Custom views in gray windows**: in a window whose own interior is light grey (every dialog, a classic gray
window), the cells of a custom `Draw()` view that are exactly the classic "text on the window surface" pair — palette
background light grey with a black or explicit RGB foreground and no explicit background — are drawn on the window's
styled surface in the theme `text` colour (an explicit foreground keeps its colour). Every other cell keeps its own
colours, so deliberate highlights stay visible. Blue and cyan windows are not affected (their interior colour is the
classic document colour).

Cells can also carry **explicit RGB** colours (`TScreenChar.ForegroundRgb` / `BackgroundRgb`, see
[drivers](drivers.md#explicit-rgb-cell-colours)). An explicit channel is never remapped by the cell palette. Per
treatment:

| Treatment | Foreground | Background |
|---|---|---|
| `Keep` | explicit RGB, else cell palette[fg] | explicit RGB, else cell palette[bg] |
| `GlyphOnly` | explicit RGB, else the adapter's theme ink, else cell palette[fg] | the styled surface (the cell background is not drawn) |
| `Replace` | the styled element (the cell is not drawn) | the styled element |

`Replace` deliberately takes over its cells: their explicit colours do not appear there. Under a classic shadow core
writes the shadow attribute and drops the RGB channels; in a styled frame a `Keep` cell under a window shadow is drawn
with its lower window's attribute **and** RGB channels (the theme draws its own shadow over it).

### Metrics

| Metric | Range | Default (modern) |
|---|---|---|
| `controlRadius` | 0–24 | 5 (also capped at a quarter of the cell height) |
| `windowRadius` | 0–24 | max(4, 0.75 × cell width) |
| `menuRadius` | 0–24 | max(4, 0.5 × cell width) |
| `borderWidth` | 0–4 | 1 |
| `focusRingWidth` | 1–4 | 2 (never 0: the keyboard focus indicator stays) |
| `focusRingGap` | 0–6 | 2.5 |
| `shadowOffset` | 0–16 | unset: 0.1 cell right, 0.3 row down (menus 0.15); set: the same offset right and down |
| `verticalScrollBarThickness` | 2–64 | unset: the whole cell column. The width of vertical scroll bars. |
| `horizontalScrollBarThickness` | 2–64 | unset: the whole cell row. The height of horizontal scroll bars. |
| `windowCloseInset` | 0–24 | 0. With `windowButtonPlacement: "frame"`: the gap between the frame's inner line and the close box. |
| `windowZoomInset` | 0–24 | 0. The same for the zoom box. |

**Scroll-bar thickness and its limit.** The two thickness metrics are independent, so a theme can make
horizontal bars thinner than vertical ones (the row is about twice as high as a cell is wide). A bar never grows past
its own cells: the drawn width is `min(value × density, cell width)` for vertical bars and
`min(value × density, cell height)` for horizontal bars (inside a frame, also minus the frame's inner border). A
larger value is clamped there, so nothing is drawn over content and no clickable area grows. The cell size comes from the
cell font, so the largest useful value is the cell width / height in DIP (for example 12 and 27 at a 12x27 cell). A bar
docked in a window frame keeps its outer edge on the frame; a free bar (next to a list) keeps its left / top edge on
the list side. The bar's clickable cells stay the whole cell: a click in the uncovered part of the cell still reaches
the bar.

### Decoration styles

| Style | Values (first = modern default) |
|---|---|
| `corners` | `rounded`, `square` |
| `buttons` | `flat`, `bevel` (raised 3D edges in `bevelLight` / `bevelDark`, inverted when pressed) |
| `shadows` | `soft`, `hard`, `none` (the only window and menu shadow in styled mode, see below) |
| `windowButtons` | `round`, `square` (boxed close / zoom buttons) |
| `checkMark` | `check`, `cross`, `fill` (a filled inner square) |
| `titleAlignment` | `center`, `left` |

Decoration styles (also `buttons: "outline"` and `windowButtons: "bevel"`). Every first value is the original
presentation, so existing themes render unchanged:

| Style | Values | Effect |
|---|---|---|
| `titleBar` | `panel`, `fullRow` | `fullRow`: the window panel starts at the top of the title row and the title band fills the row inside the frame, with a separator line below. The band never leaves the title row. |
| `titleFill` | `solid`, `lines` | `lines`: the active band is striped in `titleSeparator` over `titleActive`, and the caption sits on a plate of `titleActive`. Inactive titles stay solid. |
| `windowFrame` | `hairline`, `sizing` | `sizing`: outer and inner `panelBorder` lines with a `panel` band between them. |
| `windowButtons` | `round`, `square`, `bevel`, `traffic` | `bevel`: raised 3D boxes. `traffic`: filled circles in `trafficClose` / `trafficMinimize` / `trafficZoom` with a `trafficBorder` ring; their ×, − and + marks (`trafficIcon`) appear while the pointer is over any of the window's lights. Made for `windowButtonPlacement: "left"`. |
| `closeIcon` | `cross`, `bar` | `bar`: a control-menu bar. |
| `zoomIcon` | `square`, `triangle`, `nested` | Maximise triangle, or a "fuller" box in a box. |
| `buttons` | `flat`, `bevel`, `outline` | `outline`: a bordered face without a shadow, drawn inverted (`accentPressed` / `onAccent`) when pressed. |
| `defaultButton` | `accent`, `border` | `border`: a normal face with an extra `panelBorder` outline. |
| `fields` | `flat`, `sunken` | `sunken`: inputs and lists get a 3D inset edge; focus draws the inner line in `accent`. |
| `checkBoxes` | `accent`, `plain` | `plain`: a checked box keeps `checkBox`, and the mark is drawn in `text`. |
| `scrollBars` | `rounded`, `boxed` | `boxed`: a full-cell outlined track; the arrow cells and the thumb are boxes in the button style. |
| `arrows` | `chevron`, `triangle` | Scroll, input-scroll and submenu arrows as stepped filled triangles. |
| `focus` | `ring`, `dotted` | `dotted`: a one-pixel dotted rectangle inside a button face or around a check item's text. |
| `barHighlight` | `pill`, `inverse` | `inverse`: the open menu-bar title in `accent` with `onAccent` text. |
| `desktopPattern` | `none`, `checker` | A deterministic one-dot dither of `desktopPattern` over `desktop`, scaled with the display density. |

Two more styles; the modern built-ins use them:

| Style | Values | Effect |
|---|---|---|
| `windowButtonPlacement` | `center`, `edge`, `frame`, `left` | `left`: all gadgets at the left of the title band in three fixed slots, close, minimize, zoom, starting `windowCloseInset` inside the frame; an absent action leaves its slot empty (no inert button); routed like `frame`, and TFrame's right-hand zoom / minimize cells then act as title. `edge`: the close box sits flush with the left edge of its clickable cells and the zoom box with the right edge of its cells (the side facing the frame). The boxes never leave those cells, so clicking is unchanged. `frame`: the close box sits at the frame's inner line on the left and the zoom box on the right (`windowCloseInset` / `windowZoomInset` inside it). The box then leaves Turbo Vision's close and zoom cells, which start 1.5 cells inside the frame; the styled pointer router makes the whole drawn box act as the gadget, and the old cells the box no longer covers act as the title (drag, double-click zoom). Classic mode keeps Turbo Vision's cells. |
| `listFrame` | `outset`, `inset` | `inset`: the list frame lies inside the list's own cells, with four continuous edges, and row highlights stay inside it. `outset` is the original geometry, 2 px outside the cells, whose top and bottom edges are clipped away. It exists only so old data reproduces old pixels. |

Two more:

| Style | Values | Effect |
|---|---|---|
| `hotkeyEmphasis` | `color`, `underline`, `colorAndUnderline` | How the hotkey letter (`~F~ile`) of menu-bar titles, menu items, status items, buttons, labels and check items is shown, one rule for all of them. `color` (every built-in theme, Borland Turbo Vision's convention): the letter in its state's emphasis colour (`barHotkey`, `hotkey`, `hotkeyOnAccent`). `underline`: the letter underlined in the text colour, the original look of menus, buttons and labels. `colorAndUnderline`: both, the underline in the emphasis colour. Accelerators work the same in every mode. |
| `menuAttachment` | `floating`, `attached`, `overlappingBorder` | Where a menu box opened from the menu bar (and a submenu) sits. `floating`: a detached popup inset inside the box's cells, with a small gap under the bar (Modern, macOS). `attached`: the box's panel fills exactly the box's cells, so it touches the bar with no gap. `overlappingBorder` (Windows 3.1, Atari ST GEM): as `attached`, and a box directly under the menu bar uses the bar's bottom line as its own top border (one line, no seam). Nothing is drawn outside the box's cells, so the drawn box is exactly the clickable box; the menu's cells, keyboard and mouse handling are unchanged, and Classic is unaffected. |

Migration note: a theme written before `hotkeyEmphasis` existed now shows hotkeys in colour instead of underlined.
Set `"hotkeyEmphasis": "underline"` to keep the old look.

All built-in themes use `listFrame: "inset"`; `windows-31` and `atari-st-gem` use `windowButtonPlacement: "frame"` and leave both scroll-bar thicknesses unset, so their bars fill the whole one-cell channel inside the frame. An external theme can still set `horizontalScrollBarThickness` for thinner horizontal bars (`scrollbar-thickness-fixture` uses 7).
**Modern Light / Modern Dark** now use `titleBar: "fullRow"` (with rounded band corners on rounded windows) and the
typography `titleCentering: "ink"` with `titleWeight: "activeSemibold"`. External themes based on them, such as
`acme-example` and `square-bevel-fixture`, inherit these values unless they set the keys themselves; set
`"titleBar": "panel"`, `"listFrame": "outset"` and `"titleCentering": "line"` to keep the title and list look.

**Seated scroll bars (every styled theme, no key).** When a window's scroll bar lies in the window's frame column or
frame row, as `TWindow.StandardScrollBar` and `TEditWindow` place it, the frame edge on that side runs along the outer
edge of those cells. The bar then sits inside the frame instead of straddling it. A boxed bar shares its outer and
top border with the frame. A window without such bars is unchanged. The frame keeps this shape while the
bars are hidden (an inactive editor window hides its bars), so the window's outer edge, frame lines and shadow do not
move when it is activated or deactivated. A hidden bar leaves an empty channel (boxed bars: its outline only), and with
both bars a corner box sits below the vertical bar, in the grow-corner cells. The frame's outer line stays visible over
a shown bar too.

**Shadows over editors and other cell-drawn views.** Turbo Vision writes its classic shadow into the
cells of the views below a shadowed window or menu: dark grey on black (`0x08`). Styled views redraw their own cells, but
an editor or another view without a styled role is drawn from its cells, so that classic shadow used to appear there as
a black band (the only shadow in `windows-31`, a second, darker one under a soft theme shadow). In styled mode such a
cell is now drawn with the colour the lower window holds in its own buffer, and the theme's `shadows` style alone
decides the shadow: none in Windows 3.1, GEM's thin hard shadow, the soft modern shadow over the real text colours.
The cells themselves and classic mode are unchanged. A view that sits directly in the desktop without a window (no
buffer of its own) keeps the classic shadow.

**Window edges over editors.** A styled window's panel sits inside its edge cells: its frame line runs
through the middle of them, and rounded themes also leave the corners open. That part of an edge cell shows what lies
below. Over an editor, it used to show the editor window's panel colour, a grey strip along the dialog's left and bottom
edges, because Turbo Vision had written the dialog into those cells and the editor's own cells were not available. Such
a cell is now filled with the background colour the lower window holds there in its own buffer. The glyphs of the lower
cell are not drawn in that half-cell margin. Over the desktop, frames and styled controls nothing changes, and classic
mode is unchanged.

**History drop-down.** The arrow beside a file dialog's name input (`THistory`, also in the change-directory
dialog) is drawn as a small button in the theme's button style, with the theme's down arrow. It follows hover and
disabled states (disabled while its input line is disabled) and behaves exactly as before: a click, or Down in the input
line, opens the history list. `TComboBox` is styled (field, arrow and dropdown) in the same vocabulary.

**More controls.** Five more stock controls follow the theme; classic mode and their behaviour are
unchanged.

* **Group boxes** (`TGroupBox`): the box line runs through the middle of the border cells, as Turbo Vision draws its box
  characters: an etched groove in bevel themes, a square line in square themes, a rounded hairline otherwise. The title
  sits on a plate of the dialog surface that interrupts the top line, in the text colour (disabled colour when the group
  is disabled). The inside of the group is the dialog surface. Nothing a control inside the group draws reaches the
  border.
* **Progress bars** (`TProgressBar`): a track with an `accent` fill (sunken field in sunken themes, a square outlined
  field in square themes, a slim rounded track otherwise). The fill covers exactly the cells Turbo Vision fills, so it
  moves when the classic bar moves; an indeterminate bar shows its activity block. The percentage keeps its text.
* **File information pane** (`TFileInfoPane`, at the bottom of the file dialogs): a read-only area in the list style,
  the file name in `listText`, the path and details rows in `textSecondary`. It no longer shows the classic blue band.
* **History list** (`THistoryWindow`): drawn as a popup like the combo box dropdown (list surface, no title band). Its
  close box stays visible and still closes the list (it is the only mouse way to cancel); Enter, Esc, double-click and
  the scroll bars work as before.
* **Editor indicator** (`TIndicator`, the `line:column` in an editor's bottom frame): the numbers sit on the window
  surface in `textSecondary`, with the modified mark in `accent`. The frame's own line is not redrawn under it, and
  nothing is drawn outside the window or over the scroll bar.

**Pointer and cursor.** The styled renderer builds a small hit map from the same
snapshot and the same geometry it draws with. Presses on a `frame`-placed close or zoom box go to that gadget through
Turbo Vision's own frame (same commands, flags, focus and press / release rules); presses on cells the box left behind
go to the title. The offset chosen at a press is kept until every button is released, so a drag never jumps and a
release off the box does nothing. Curvature is undone once before the lookup. The system cursor shows a move cursor on
the title of the active window when it can be dragged, and the NW-SE resize cursor on the grow corner of the active
window when it can be resized. Turbo Vision resizes only from that bottom-right corner, so no other resize cursor
appears. Everywhere else, and in classic mode, the cursor is the default arrow. It does not change while a button is
held and returns to the default when the pointer leaves the window.

`themes/scrollbar-thickness-fixture` is the engine fixture: a `windows-31`-based theme with a full-width
vertical bar, a 7-DIP horizontal bar and frame-placed gadgets with a 1-DIP inset.

These styles are data: the renderer has one implementation per style, not per theme or per control.
`themes/square-bevel-fixture` remains the engine fixture.

### Typography

* `uiFont` / `uiFontSemibold`: a `.ttf`, `.otf`, `.ttc` or `.tvf` file **inside the theme folder** (for example
  `fonts/Brand-Regular.ttf`), or `system:<file name>` for a font installed in the operating system's font folder
  (for example `system:verdana.ttf`). Only ship fonts whose licence allows redistribution; `system:` references ship
  nothing.
* A missing `system:` font is a warning and the system UI font is used (machines differ). A missing or non-font file
  inside the theme folder is an error. A font that fails to open at render time also falls back to the system UI font.
* Either key may also be an ordered **fallback list** of 1–8 references, for example
  `["system:micross.ttf", "system:arial.ttf", "system:LiberationSans-Regular.ttf", "system:DejaVuSans.ttf"]`
  (`windows-31`). The first entry that resolves is used and later entries are only checked for syntax; one warning is
  reported only when none resolves. `"cell"` cannot be part of a list.
* `sizeScale` (0.7–1.0) shrinks UI text relative to the size that fits a cell; text never grows past the cell.
* A theme's own font is fitted to the cell grid and completed from the cell font; see
  [Bundled fonts](#bundled-fonts).
* `cellFont` sets the face of cell content; see [Cell fonts](#cell-fonts).
* `uiFont: "cell"` uses the built-in cell font (monospace) for UI text, whatever `cellFont` says. `rendering`: `smooth` (default) or
  `crisp` (monochrome hinting and one-bit coverage: a bitmap-like look).
* Title typography (all optional; when none is set, titles are drawn as by default):
  * `titleSizeScale` (0.6–1.0): the title face size relative to the UI text.
  * `titleWeight`: `regular` or `semibold`, used for active and inactive titles alike. `activeSemibold`
    keeps the weights (active semibold, inactive regular) from the UI faces at the UI size; `titleSizeScale`
    does not apply to it.
  * `titleCentering`: `line` (centre the text line box) or `ink` (centre the cap height, measured from the face's
    "H"; stable across fonts and densities).
  * `titleOffset` (−4 to 4): a vertical nudge in device-independent pixels. With `sizeScale` 1 the caption is as
    high as its row and cannot move, so this and `titleCentering` show only at smaller sizes.
  * `titleSizeScale: 0.6`, the documented minimum, is accepted. Earlier builds refused it because of a
    rounding error.

  A title never changes the logical title row. Its raster is clamped inside the row, and the window buttons keep
  their cells.

### Bundled fonts

Put the font next to the theme's `theme.json` (or in a sub-folder) and name it relative to that folder, or use
[Import into theme](theme-designer.md#import-a-font) in the Theme Designer:

```
themes/my-pixel/theme.json     "typography": { "uiFont": "Pixel.ttf", "rendering": "crisp", "sizeScale": 0.8 }
themes/my-pixel/Pixel.ttf
```

**UI font and cell font.** The theme's font draws the styled UI text: menu bar, menus, status line, window titles,
labels, group captions, buttons, check and radio captions. Input values, list rows, static text, help, editors, box
drawing and every other cell are drawn in the built-in cell font unless the theme sets [`cellFont`](#cell-fonts).
The grid, every hit region and every caret position are the same with any theme font.

**Fitting.** For a font that `uiFont` names (not for `cell` and not for the system UI font):

* The size follows `sizeScale` and never makes a line higher than a cell. A fixed-pitch font that would then be wider
  than a cell (8x8 pixel fonts are a full em wide) is condensed horizontally to exactly one cell, so a caption needs
  no more cells than Turbo Vision gave it. Proportional fonts are not condensed.
* A character the font lacks comes from the fallback fonts. Latin letters and punctuation, the ellipsis of cut text
  included, come from the cell font. A font without accented Latin gets a line box with room for those accents.
  Words that mix both, as Czech does with the two Atari fonts, show both faces.
* Some pixel fonts store inverse-video or graphics glyphs at the code points of `á`, `…` and other characters and
  report them as present. They are recognised by ink in U+00A0, the no-break space, which is blank in Unicode; from
  such a font only ASCII is used.
* Inside ASCII the font decides. `SF Atarian System.ttf` draws lower case as small capitals and Atari logos for
  `#`, `*` and `@`; `atarcc__.ttf` draws ATASCII symbols for `` ` ``, `{`, `}` and `~`.
* Pixel fonts are sharpest where a font pixel is a whole number of device pixels, for example at display density 2.

**Replacing a font.** A loaded font is identified by its path. Reload does not notice new bytes under the same name,
and Windows may refuse to replace a file that is in use: give the new font another name and change the reference.
(This is about `uiFont`. A cell font is read once and Reload notices a replaced file.)

### Cell fonts

Experimental and opt-in:

```
"typography": { "uiFont": "Pixel.ttf", "cellFont": "Pixel.ttf", "rendering": "crisp" }
```

`cellFont` takes the references of `uiFont`: a file in the declaring theme's folder, `system:<file name>`, a list of
1-8 of those, or `"cell"` for the built-in cell font. It is inherited by itself, independently of `uiFont`. When no
theme of the chain sets it, cells look exactly as they do without the feature.

It draws cell content in styled frames: input lines, memos, editors, list and table rows, help, static text and
custom cell views. Classic frames, the CPU-compositing fallback, the other drivers and grapheme clusters always use
the built-in fonts.

**Fitting.** The cell, the baseline and the cap height are the built-in font's, so columns, rows, wrapping, caret,
selection and hit regions cannot change. A fixed-pitch face is condensed as a whole to one cell. In a proportional
face each glyph is centered and only one that is too wide is condensed. `rendering` applies and `sizeScale` does not.
With `crisp`, a square 8x8-style face snaps down to a multiple of 8 pixels, unless that loses over a quarter of its
size.

**Which face draws a character.**

| Character | Standard face | Other fixed-pitch face | Other proportional face |
|---|---|---|---|
| ASCII letters | theme | theme | theme |
| Digits | theme | theme | theme |
| ASCII signs | theme | theme, except ``^ ` { } ~`` | built-in |
| Latin letters U+00C0-017F (Czech) | theme, where it has them | built-in | built-in |
| Box drawing, blocks, arrows, other Unicode | built-in | built-in | built-in |

* A *standard* face has all 95 ASCII characters with distinct shapes and maps U+00A0 as a blank. Another face has a
  character set of its own (ATASCII, for example), and its code points cannot be trusted beyond text.
* A missing or blank glyph comes from the built-in font. So does the second of two glyphs that look the same, as
  designed or in the cell: a letter keeps its glyph, otherwise the lower code point does.
* When one digit comes from the built-in font all do, so that a number never mixes two faces.
* These are rules about faces. No theme id or file name is special. They cannot recognize a picture that a standard
  face, or a fixed-pitch face at another position, puts in place of a character.

With the bundled fonts: `atarcc__.ttf` supplies ASCII except ``^ ` { } ~``. `SF Atarian System.ttf` supplies the
letters only (lowercase as small capitals): it draws `0` as `O` and `1` as `I`, and its signs include logos.

**Errors.** A missing file, a wrong signature or a damaged table directory is a theme error. A face that still does
not open is reported (stderr, and in the Theme Designer's preview) and the built-in cell font is drawn.

### TVF bitmap fonts

Experimental. `cellFont`, `uiFont` and `uiFontSemibold` also take a `.tvf`, a fixed-cell 1-bit font in
the [TVF format](tvf-format.md) that the [Font Designer](../tools/TSharpVision.FontDesigner/README.md) writes:

```json
"typography": { "uiFont": "Retro.tvf", "cellFont": "Retro.tvf", "rendering": "crisp" }
```

* **Only the Unicode map selects glyphs.** A glyph ID, an Atari screen code and an ATASCII byte are not characters.
  A theme never turns a legacy map on: `@` shows an Atari logo only if the font maps U+0040 to that glyph.
* An unmapped character takes the key's normal fallback. A mapped blank glyph stays blank.
* Unlike a TrueType cell font, a TVF is not classified: every mapped character is used, Czech and Greek included.
  The exception is U+2500-259F in cells, which stays built-in so that borders and shades join.
* Cells draw BMP characters of one cell. Clusters, wide characters and characters above U+FFFF keep the built-in
  path. UI text also draws mapped characters above U+FFFF. A base letter with combining marks takes the fallback.
* The grid, baseline, caret, hit testing and wrapping never follow the font. The bitmap is fitted to the cell:
  * across, a whole scale when that fills three quarters of the cell, else the cell's width;
  * down, a whole scale of at most 1.5 times the scale across, else the scale across as far as the cell allows.
* With the 12x27 cell of 20 pt JetBrains Mono an 8x8 font becomes 12x16, an 8x12 font 12x24 and an 8x16 font 12x24.
  At density 2 they are 24x32, 24x48 and 24x48, with every stroke a whole number of pixels. At density 1 a 1.5 times
  stroke is one or two pixels wide.
* Enlarging is nearest neighbor. Reducing keeps any ink. `rendering: smooth` does not soften a TVF.
* UI text has a fixed advance of the scaled glyph. `sizeScale` and `titleSizeScale` choose the nearest whole step, so
  0.8 may equal 1.0 or the next smaller step. A semibold face is never synthesized from a bitmap: name a second
  `.tvf` in `uiFontSemibold`.
* A damaged, oversized (over 16 MiB) or newer TVF makes the theme invalid, with the reason. A TVF without Unicode
  mappings is valid and gives a warning. There is no `system:` TVF.
* A font is identified by the SHA-256 of its content, so a reload sees a replaced file.
* **Compatibility:** a driver without TVF support rejects the `.tvf` extension and lists the theme, and every
  child of it, as invalid. Ship a TTF reference in themes that must run on older drivers. A fallback list does not
  help, because such a driver checks every entry of the list.

### Logo

* `path`: a PNG inside the theme folder (8-bit greyscale, RGB, RGBA or palette; not interlaced), at most 1 MiB and
  1024 × 1024. SVG is not supported in this version.
* `placement`: `bottom-right` (default), `bottom-left`, `top-right`, `top-left`, `center`; inside the desktop with a
  one-cell margin. The logo is drawn at its natural size (image pixels × display density), scaled down to fit
  `maxWidthCells` × `maxHeightCells` (defaults 24 × 8), never up. `opacity`: 0.05–1, both bounds included.
* A `logo` object replaces the base theme's logo as a whole: an option it leaves out is the default, not the base's.
  Without one the base's logo is inherited. An inherited logo cannot be switched off.
* It is clipped to the visible desktop cells: windows, menus and bars always cover it.

### Safety rules

* No code, scripts, expressions, shaders or plug-ins are ever loaded from a theme.
* Asset paths must be relative and stay inside the theme folder: rooted paths, drive letters, `:`, `.`, `..` and
  empty segments are refused, and so is any symbolic link or junction on the way to the file.
* Limits: `theme.json` ≤ 64 KiB (JSON depth ≤ 16); PNG ≤ 1 MiB and 1024 × 1024 (every chunk CRC is checked and the
  decompressed size is bounded); fonts ≤ 32 MiB with a TrueType/OpenType signature.
* Diagnostics name the theme folder and theme-relative paths only, never absolute paths or file contents.

## Physical palettes and display effects

The driver's physical palette (Options > Physical palette, `[graphics] palette=`) applies to the whole styled frame
once it is composed: theme surfaces, borders, shadows, UI text, icons, the logo and pixel graphics, and the classic
cells a theme keeps. A theme's colours are therefore shown in Amber, Green or Grayscale like the classic screen;
`Default` leaves them untouched. The display effect runs after the palette. Explicit RGB cell colours are
part of the composed frame and are transformed too (this is the physical palette, not theme remapping). The order is:
cell palette lookup, explicit RGB substitution, composition, physical palette, display effect. When the final-frame
pass cannot be created, the 1.2 per-cell table fallback transforms the theme's cell palette and each explicit colour
per cell, so the result matches the pass. See
[display presets](views/display-presets.md#scope-the-whole-frame) for the transform and the pass order.

## Switching and reloading at runtime

* Applying a theme is a single reference swap of an immutable, fully validated theme. The next frame uses it; the
  renderer pins the theme together with the scene and the cells, so one frame never mixes two themes.
* Colour, metric, decoration and logo changes reuse the UI text cache; only a typography change rebuilds the UI fonts
  and their atlas. A cell font has its own glyph atlas, rebuilt only for another cell font, rendering or display
  density, and released with the theme. A new logo gets a new GPU texture; the old one is released only after the frames using it finish.
* **Reload is explicit.** The theme files are read at startup (only when an external theme is configured or the theme
  list is requested), when *Rescan* is invoked, and when *Reload current theme* is invoked. There is no file watcher,
  no polling and no timer: editing `theme.json` changes nothing until you reload.
* A failed apply or reload keeps the last good theme active and reports why.
* On a backend without the GPU shader pipeline (the CPU-compositing fallback) or with another driver, a theme cannot
  take effect: the request reports this clearly and the classic cells stay on screen.

## Trying it in TVDemo

```
set TSHARPVISION_DRIVER=SDLGpuDriver
dotnet run --project samples/TSharpVision.Samples.TVDemo -c Release
```

*Options → Theme…* opens a window that lists the built-in themes and those in TVDemo's `themes` folder (the repository
`themes/` folder is copied there on build and publish, so TVDemo offers all seven styled themes) with their status.
External themes are listed after the built-ins by id. Select one and press *Apply* (or Enter / double-click);
the window stays open, so you can keep using the other demos (dialogs, lists, menus, input, check and radio buttons,
the editor, moving and resizing windows, Unicode) while switching. *Reload current theme* (also in the Options menu)
re-reads the active external theme after you edit its files; *Rescan folder* picks up new or removed theme folders.
To start in a theme: `set TSHARPVISION_SDLGPU_STYLE=acme-example`.

The items appear only when the active driver offers themes (`TDisplay.PresentationThemes`, the SDL GPU driver); on
other drivers the Options menu is unchanged.

## Using themes in your application

No code is needed to brand an application: ship a `themes/<folder>/theme.json` next to it and set
`[sdl] style=<id>` in its configuration file.

To list and switch themes at run time, use the optional capability `TSharpVision.Drivers.IPresentationThemeService`.
It is defined in the core `TSharpVision` assembly (no reference to the SDL driver is needed) and implemented by the SDL
GPU driver; `TDisplay.PresentationThemes` returns the active driver's service, or `null` when the driver has none
(console, terminal, null and SDL renderer drivers, or a decorator that does not forward it). Read it when you need it:
it belongs to the driver instance and must not be cached across a driver change.

```csharp
using TSharpVision;
using TSharpVision.Drivers;

static string SwitchTheme(string id)
{
    if (TDisplay.PresentationThemes is not { } themes)
        return "This display driver has no themes.";
    foreach (PresentationThemeInfo t in themes.Themes)
        Console.Error.WriteLine($"{t.Id}: {t.Name} ({t.Presentation}, {t.Source}{(t.IsValid ? "" : ", invalid")})");
    PresentationThemeResult result = themes.Apply(id);   // e.g. "macos-dark", an external id, or "classic"
    return result.Message;                               // on failure the last good theme stays active
}
```

| Member | Behaviour |
|---|---|
| `Themes` | `classic` (`PresentationMode.Classic`), the built-ins, then external themes, invalid ones with `Errors`. Reflects the last scan. |
| `ActiveThemeId`, `Status` | The theme in effect and the last operation's message. |
| `Apply(id)` | Switch; unknown or invalid ids, or a driver that is not running, fail and change nothing. |
| `ReloadActive()` / `CanReloadActive` | Re-read the active external theme; a broken file keeps the last good version. |
| `Rescan()` | Re-read the themes directory; the active theme does not change. |

Everything is explicit: no watcher, polling or automatic reload. Call it on the UI thread (from a command handler).
The service selects a *theme*; the physical palette (`IPhysicalPaletteDriver`), display effect (`IDisplayEffectDriver`)
and the application's logical palette stay independent settings.
