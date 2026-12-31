# Styled GPU themes

> Themes are new in TSharpVision 2.0. They work only with the SDL GPU driver (`SDLGpuDriver`) on a backend with the shader
> pipeline (Direct3D 12, Vulkan, Metal). Classic mode is the default, looks as in 1.x and reads no theme files.
>
> **Supported:** choosing a theme. That is the built-in `classic`, `modern-light` and `modern-dark`, the settings
> `[sdl] style` and `themesDirectory`, and the driver-neutral `IPresentationThemeService`
> ([below](#using-themes-in-your-application)).
>
> **Supported as well:** the format of `theme.json`, `schemaVersion` 1. See the [version policy](#version-policy).
>
> **[Preview API](migration-1.5-to-2.0.md#preview-apis):** the API that edits a theme (`StyledThemeDocument`, diagnostic `TSVTHEME001`). Details of
> the look of the two modern themes may change, too.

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

## External themes

These three are also the only themes that TSharpVision distributes. Every other theme is **external data**: one folder
with a `theme.json`, and the fonts and the logo it names, deployed next to an application. It contains no code; the
shapes it selects (bevels, sizing frames, striped titles, traffic lights, ...) are generic decoration styles of the
driver, so a theme can change or replace them without new binaries. Without its folder a theme is simply not listed.

An external theme names a built-in or another external theme as `baseTheme`. It is easiest to deploy when it builds on
a built-in and carries its own fonts: then its folder is all it needs. [Theme deployment](theme-deployment.md) shows
every step, from copying one folder to switching at run time.

**Minimize gadget.** A window that opts in with `wfMinimize` (and sits on the desktop) gets a minimize gadget
in every presentation, shown only while it can minimize now: Classic draws `[↓]` left of `[↑]` (the window number moves
left), Modern a dash, `zoomIcon: "triangle"` a down-triangle box beside the maximise box, `"nested"` an "iconifier" box,
`windowButtons: "traffic"` the yellow light. External themes need no new key: the minimize mark follows the family's `zoomIcon`. Windows that do not
set `wfMinimize`, dialogs and modal views have no such gadget. Minimized windows come back through
*Window → Window list…* (Alt+0) or Alt+number. The Window List is Core's `TWindowListDialog`; any
application can open it with `TWindowListDialog.Run(DeskTop)` from a command of its own.

**Inactive windows with traffic lights.** With `windowButtons: "traffic"` an inactive window shows neutral grey lights (`trafficInactive`)
in the slots of the gadgets it really has (close, minimize, zoom); a missing gadget leaves its slot empty. They are
drawn only: no hover marks, no Move cursor, and a click on them activates the window and does nothing else (the slots
deliver to a plain title cell), so a second click operates the then coloured light. Classic and every other family show
no gadgets on inactive frames.

The driver bundles no font.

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
  case-insensitively (`Acme-Corporate` selects `acme-corporate`).

## Packaging and deploying optional themes

A theme is deployed by copying its folder; nothing is registered, compiled or downloaded. The driver never reads user
profile folders, the current directory or the network: only the one themes directory above, and only at startup (when a
non-built-in style is configured or the theme list is requested), on *Rescan* and on *Reload*.

[Theme deployment](theme-deployment.md) has the steps: copying a folder, the MSBuild lines for build and publish, another
themes folder, and themes that build on another theme. The three built-in themes need no `themes` folder.

**Removing a theme**: delete its folder. On the next *Rescan* it disappears from the list; if it was active, it stays
active (last known good) until another theme is applied, *Reload* reports that it is no longer in the themes directory,
and it can no longer be re-applied.

**Upgrading a theme** without touching the driver: replace its `theme.json` (and assets) and use *Reload current theme*
or restart. The id stays the same, so configurations keep working. A broken file is listed as invalid and the last good
version stays active.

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

Unknown keys are errors, so a typo is reported instead of silently ignored. A key repeated in one object is an error
too (`theme.json repeats the key 'colors.accent' (line 7)`). `themes/theme.schema.json` describes the
same format for editors that validate JSON (see [Schema and loader](#schema-and-loader)). Comments and trailing commas are accepted by the loader (JSONC); a strict
JSON validator refuses them, so a theme meant for one should use neither. `$schema` may name the schema for editors;
it is ignored by the loader (a value that is not a string is a warning).

| Key | Required | Meaning |
|---|---|---|
| `schemaVersion` | yes | `1`. Other versions are refused with a clear message. |
| `id` | yes | 1–48 characters `a-z`, `0-9`, `-`; unique; must not be a built-in id or alias (`classic`, `modern-light`, `light`, `modern`, `modern-dark`, `dark`). When two folders define one id the first folder (by name) wins and the other is listed as a duplicate. |
| `name` | yes | Display name (≤ 64 characters, at least one non-space character, no control characters). |
| `description` | no | One line for theme lists (≤ 512 printable characters; shown by TVDemo's Theme window, exposed as `PresentationThemeInfo.Description`). Not inherited. |
| `baseTheme` | yes | A built-in (`modern-light`, `modern-dark`) or the id of another external theme whose folder is deployed. Inheritance is resolved deterministically; cycles, missing or invalid bases and chains deeper than 8 are errors. |
| `appearance` | no | `light` or `dark` (inherited when absent). Descriptive metadata: nothing in version 2.0 reads it, so it changes no rendering, preview or contrast check. The Theme Designer edits it (Properties > Theme). |
| `colors` | no | Colour tokens, `#RRGGBB` or `#RRGGBBAA` (straight alpha). Unset tokens come from the base. |
| `metrics` | no | Numbers in device-independent pixels (multiplied by the display density). |
| `decoration` | no | One value per style, from a closed list. |
| `typography` | no | UI text font, cell font, rendering and title typography. Keys merge over the base theme's typography one by one (setting `uiFont` also resets the semibold face unless `uiFontSemibold` is given). See [Inheritance](#inheritance) and [Typography diagnostics](#typography-diagnostics). |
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
`closeButton` is a **reserved compatibility token**: it is accepted, validated, inherited and edited, but nothing in
version 2.0 draws with it. The close gadget is drawn with `button`, `buttonBorder`, `closeButtonHover`, `icon` and
`iconOnHover` (by `closeIcon` and `windowButtons`). It is kept so that existing themes stay valid.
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

The accent surfaces are dark enough for both (Modern Light `accent` / `accentHover`
`#2A64D0` / `#2F6CDA`, Modern Dark `#2C66CC` / `#2D68D2`), so both the white
on-accent text and the yellow hotkey reach 4.5:1 on every accent state of every built-in theme.

The `link` key is the colour of a help cross-reference on the help document surface (`list`); the selected
link is drawn on the accent with `onAccent`. Built-ins: Modern Light `#1A5FB4`, Modern Dark `#7CB0FF`
(each at least 4.5:1 on `list`).
Themes that do not set it inherit it from their base.
An external theme can choose its own values with the existing keys, for example
`"colors": { "hotkey": "#7A0000", "barHotkey": "#7A0000", "hotkeyOnAccent": "#FFD700" }`; a theme that sets none of
them inherits its base theme's values.

Readability is checked when a theme loads: text/panel, button text, text on the accent, field text, bar text, title
text and list text below WCAG AA (4.5:1) are reported as **warnings** (the theme still loads). Translucent colours
are measured as composited over their surface. `selectionText` on `selection`, the
selection of fields and memos, is checked after those seven. The [Theme Designer](theme-designer.md#contrast) reports
the other pairs the renderer draws.

### Cell palette

Content that has no styled adapter — a game grid, an editor subclass that draws itself, any custom `TView.Draw()` that does not
[describe itself](views/custom-surfaces.md) — is drawn from its cells (`Keep`). In a styled frame those cells take the theme's **cell palette**: one colour for each of the 16 classic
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
semantic tokens (a `GlyphOnly` label's ink, a `Replace` button). Each built-in palette keeps the 16 hues
apart (every pair at least 40 RGB units apart, the 12 chromatic indices visibly saturated), so coloured content stays
distinguishable: Modern Light and Modern Dark use softened modern hues. The blue,
yellow and light-green entries of the light themes (and light green of the dark ones) are chosen so that the classic blue-window
content pairs — `0x1E`, `0x1F`, `0x17`, `0x71`, `0x1A` (editors, the file viewer, custom blue-window views) — read at
4.5:1 or better in every built-in theme.

**Help text** cannot be served by one palette entry set: black on cyan (`0x30`) and the yellow link on cyan (`0x3E`)
need opposite cyan lightness, and a dark yellow would break yellow-on-blue editor text. So `THelpViewer` has a styled
adapter: the topic stays grid-exact cells on a document surface (`list`, `listText`), links take `link`,
the selected link the accent. A viewer with page colors of its own
([THelpColors](views/help-search.md#page-colors)) keeps those exact colors instead.
`TOutline` is drawn as a list well (rows and selection like a list box; tree connectors in
`textSecondary`). The classic help and outline colours are unchanged.

**Extension views.** The table, hex and code views of the extension packages describe themselves; every character stays
in its cell, in the cell font:

| View | Styled drawing |
|---|---|
| `TTableView` | Titles on `panel`, rows on `list` in `listText`. The current row takes `inactiveSelection`, the current cell `focusedSelection` while the view has the focus. NULL, blob and loading cells are `textSecondary`, errors `errorText`. The separators are hairlines. |
| `THexView` | Addresses in `textSecondary` on `panel`; byte and character columns on `list`, with a hairline before each. |
| `TCodeEditor` | Text on `list`, selection as in memos. Each syntax class keeps the hue of its classic colour, moved toward `listText` until it reads at 4.5:1; white (keywords) takes the accent or the link colour. |
| `TTerminal` | The window and its scroll bar are styled. The content is the program's own: its cells and colours are kept and go through the cell palette. |

A subclass that draws itself, or that returns another palette, is drawn from its cells like any custom view, unless it
[says that it is still that control](views/custom-surfaces.md#a-framework-control-with-its-own-draw).

**Memos**: a stock `TMemo` has a styled adapter. A theme whose cell palette reads both of a memo's
pairs at 4.5:1 (`0x30` text, `0x2F` selection) keeps those colours. Any other theme draws the memo as a multi-line input
field with `field`, `fieldText`, `selection`, `selectionText` and `caret`. Text, selection, caret position, scroll bars
and editing are the same. A subclass that draws or colours itself keeps its cells (see below), and Classic is unchanged.

**Editors**: a stock `TEditor` or `TFileEditor` is always drawn as a multi-line input field with `field`,
`fieldText`, `selection`, `selectionText` and `caret`. Characters, tabs, scrolling, the caret and every command are the same. A subclass with its
own `Draw`, `GetPalette`, `GetColor`, `MapColor` or `WriteLine` keeps its cells, and Classic is unchanged.

**Custom views in gray windows**: in a window whose own interior is light grey (every dialog, a classic gray
window), the cells of a custom `Draw()` view that are exactly the classic "text on the window surface" pair — palette
background light grey with a black or explicit RGB foreground and no explicit background — are drawn on the window's
styled surface in the theme `text` colour (an explicit foreground keeps its colour). Every other cell keeps its own
colours, so deliberate highlights stay visible. A view that [describes itself](views/custom-surfaces.md) does not need this rule. Blue and cyan windows are not affected (their interior colour is the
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
| `hotkeyEmphasis` | `color`, `underline`, `colorAndUnderline` | How the hotkey letter (`~F~ile`) of menu-bar titles, menu items, status items, buttons, labels and check items is shown, one rule for all of them. `color` (every built-in theme, Borland Turbo Vision's convention): the letter in its state's emphasis colour (`barHotkey`, `hotkey`, `hotkeyOnAccent`). `underline`: the letter underlined in the text colour. `colorAndUnderline`: both, the underline in the emphasis colour. Accelerators work the same in every mode. |
| `menuAttachment` | `floating`, `attached`, `overlappingBorder` | Where a menu box opened from the menu bar (and a submenu) sits. `floating`: a detached popup inset inside the box's cells, with a small gap under the bar (Modern, macOS). `attached`: the box's panel fills exactly the box's cells, so it touches the bar with no gap. `overlappingBorder`: as `attached`, and a box directly under the menu bar uses the bar's bottom line as its own top border (one line, no seam). Nothing is drawn outside the box's cells, so the drawn box is exactly the clickable box; the menu's cells, keyboard and mouse handling are unchanged, and Classic is unaffected. |

All built-in themes use `listFrame: "inset"`; a theme with `windowButtonPlacement: "frame"` that leaves both scroll-bar thicknesses unset gets bars that fill the whole one-cell channel inside the frame. `horizontalScrollBarThickness` makes the horizontal bars thinner.

**Modern Light / Modern Dark** use `titleBar: "fullRow"` (with rounded band corners on rounded windows) and the
typography `titleCentering: "ink"` with `titleWeight: "activeSemibold"`. External themes based on them
inherit these values unless they set the keys themselves, for example
`"titleBar": "panel"`, `"listFrame": "outset"` or `"titleCentering": "line"`.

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
an editor or another view without a styled role is drawn from its cells. In styled mode a
cell with that classic shadow is drawn with the colour the lower window holds in its own buffer, and the theme's `shadows` style alone
decides the shadow: none, a thin hard one, or the soft modern shadow over the real text colours.
The cells themselves and classic mode are unchanged. A view that sits directly in the desktop without a window (no
buffer of its own) keeps the classic shadow.

**Window edges over editors.** A styled window's panel sits inside its edge cells: its frame line runs
through the middle of them, and rounded themes also leave the corners open. That part of an edge cell shows what lies
below. Over an editor such a cell is filled with the background colour the lower window holds there in its own buffer. The glyphs of the lower
cell are not drawn in that half-cell margin. Over the desktop, frames and styled controls nothing changes, and classic
mode is unchanged.

**History drop-down.** The arrow beside a file dialog's name input (`THistory`, also in the change-directory
dialog) is drawn as a small button in the theme's button style, with the theme's down arrow. It follows hover and
disabled states (disabled while its input line is disabled) and behaves as in classic mode: a click, or Down in the input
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
  the file name in `listText`, the path and details rows in `textSecondary`.
* **History list** (`THistoryWindow`): drawn as a popup like the combo box dropdown (list surface, no title band). Its
  close box stays visible and still closes the list (it is the only mouse way to cancel); Enter, Esc, double-click and
  the scroll bars work as in classic mode.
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

These styles are data: the renderer has one implementation per style, not per theme or per control.

### Typography

* `uiFont` / `uiFontSemibold`: a `.ttf`, `.otf`, `.ttc` or `.tvf` file **inside the theme folder** (for example
  `fonts/Brand-Regular.ttf`), or `system:<file name>` for a font installed in the operating system's font folder
  (for example `system:verdana.ttf`). Only ship fonts whose licence allows redistribution; `system:` references ship
  nothing. On Linux the folders are `/usr/share/fonts`, `/usr/local/share/fonts`, `fonts` below each folder of
  `XDG_DATA_DIRS` and `XDG_DATA_HOME`, `~/.local/share/fonts` and `~/.fonts`, all with their subfolders; a name that is
  not found as written is also accepted in another case (`arial.ttf`, `Arial.ttf`).
* A missing `system:` font is a warning and the system UI font is used (machines differ). A missing or non-font file
  inside the theme folder is an error. A font that fails to open at render time also falls back to the system UI font.
* Either key may also be an ordered **fallback list** of 1–8 references, for example
  `["system:micross.ttf", "system:arial.ttf", "system:LiberationSans-Regular.ttf", "system:DejaVuSans.ttf"]`.
  The first entry that resolves is used and later entries are only checked for syntax; one warning is
  reported only when none resolves. `"cell"` cannot be part of a list.
* `sizeScale` (0.7–1.0) shrinks UI text relative to the size that fits a cell; text never grows past the cell.
* A theme's own font is fitted to the cell grid and completed from the cell font; see
  [Bundled fonts](#bundled-fonts).
* `cellFont` sets the face of cell content; see [Cell fonts](#cell-fonts). `graphicGlyphs` chooses where its box
  drawing, blocks and shades come from; see [Cell graphics](#cell-graphics).
* `pixelScaling`, `pixelGridWidth` and `pixelGridHeight` scale pixel fonts by whole factors; `boldSynthesis` turns
  synthetic semibold off. See [Pixel fonts](#pixel-fonts).
* `cellGrid: "font"` lets the cell font set the cell size, and so the columns and rows. See
  [Font-owned cell grid](#font-owned-cell-grid).
* `uiFontSemibold` needs `uiFont` in the same file, and that `uiFont` must not be `"cell"` (the built-in cell font has
  no semibold file). The loader, the schema (`dependentSchemas`) and the Theme Designer refuse it otherwise.
* **Font references.** A bundled reference is a relative path of at most 200 characters, `/` or `\\` separated, whose
  segments are not empty, `.` or `..`, contain no `:`, `*`, `?`, `"`, `<`, `>`, `|` or control character, and end in
  `.ttf`, `.otf`, `.ttc` or `.tvf` (any case). `system:<file>` is a bare file name ending in `.ttf`, `.otf` or `.ttc` (a
  `.tvf` is never a system font). A list has 1–8 entries and cannot contain `"cell"`. The loader additionally checks
  that a bundled file exists, stays inside the folder and is a font; the schema cannot.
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
The grid, every hit region and every caret position are the same with any theme font, unless the theme sets
[`cellGrid`](#font-owned-cell-grid) to `font`.

**Fitting.** For a font that `uiFont` names (not for `cell` and not for the system UI font):

* The size follows `sizeScale` and never makes a line higher than a cell. A fixed-pitch font that would then be wider
  than a cell (8x8 pixel fonts are a full em wide) is condensed horizontally to exactly one cell, so a caption needs
  no more cells than Turbo Vision gave it. Proportional fonts are not condensed.
* A character the font lacks comes from the fallback fonts. Latin letters and punctuation, the ellipsis of cut text
  included, come from the cell font. A font without accented Latin gets a line box with room for those accents.
  Words that mix both, as Czech does with an ASCII-only font, show both faces.
* Some pixel fonts store inverse-video or graphics glyphs at the code points of `á`, `…` and other characters and
  report them as present. They are recognised by ink in U+00A0, the no-break space, which is blank in Unicode; from
  such a font only ASCII is used.
* Inside ASCII the font decides. A display font may draw lower case as small capitals, or logos and symbols for signs
  such as `#`, `@` and `~`.
* Pixel fonts are sharpest where a font pixel is a whole number of device pixels, for example at display density 2.

**Replacing a font.** A bundled font (one inside the theme folder) is identified by its content (SHA-256), not by its
path, length or time: *Reload current theme* notices new bytes under the same name, also when the length and the write
time are unchanged, and rebuilds the UI text. Bundled outline UI fonts are read into memory when the UI text is built,
so the file is not held open and can be replaced on Windows while the theme is shown. Nothing
changes until you reload: there is no file watcher. `system:` fonts are the operating system's and are identified by
their path. A cell font and a font-owned grid are identified by content too.

### Cell fonts

Opt-in:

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
selection and hit regions cannot change (unless [`cellGrid`](#font-owned-cell-grid) is `font`). A fixed-pitch face is condensed as a whole to one cell. In a proportional
face each glyph is centered and only one that is too wide is condensed. `rendering` applies and `sizeScale` does not.
With `crisp`, a square 8x8-style face snaps down to a multiple of 8 pixels, unless that loses over a quarter of its
size.

**Which face draws a character.**

| Character | Standard fixed-pitch face | Standard proportional face | Other fixed-pitch face | Other proportional face |
|---|---|---|---|---|
| ASCII letters | theme | theme | theme | theme |
| Digits | theme | theme | theme | theme |
| ASCII signs | theme | theme | theme, except ``^ ` { } ~`` | built-in |
| Latin letters U+00C0-017F (Czech) | theme, where it has them | theme, where it has them | built-in | built-in |
| Other one-cell characters: Latin-1 signs, Latin Extended, Greek, Cyrillic, currency, arrows, math, U+FFFD | theme, where it has them | built-in | built-in | built-in |
| Box drawing, blocks, shades U+2500-259F | [`graphicGlyphs`](#cell-graphics) | built-in; blank with `fontOnly` | built-in; blank with `fontOnly` | built-in; blank with `fontOnly` |

* A *standard* face has all 95 ASCII characters with distinct shapes and maps U+00A0 as a blank. Another face has a
  character set of its own, and its code points cannot be trusted beyond text.
* A missing or blank glyph comes from the built-in font. So does the second of two glyphs that look the same, as
  designed or in the cell: a letter keeps its glyph, otherwise the lower code point does.
* When one digit comes from the built-in font all do, so that a number never mixes two faces.
* These are rules about faces. No theme id or file name is special. They cannot recognize a picture that a standard
  face, or a fixed-pitch face at another position, puts in place of a character.
* *One-cell characters* are visible narrow characters of the BMP: no controls, format characters, combining marks,
  spaces, private use or unassigned code points, and nothing of East Asian width W or F or with emoji presentation.
  A standard fixed-pitch face decides each of them on its first use, by whether its glyph has ink.

**Errors.** A missing file, a wrong signature or a damaged table directory is a theme error. A face that still does
not open is reported (stderr, and in the Theme Designer's preview) and the built-in cell font is drawn.

### Cell graphics

`typography.graphicGlyphs` chooses where box drawing, block elements and shades (U+2500-259F) in cells come from while
a `cellFont` is in effect. It is inherited like the other typography keys.

```json
"typography": { "cellFont": "Pixel.ttf", "graphicGlyphs": "fontPreferred" }
```

| Value | Cell graphics |
|---|---|
| `builtIn` (default) | The built-in glyphs: generated CP437 lines, blocks and shades and the built-in face for the rest of the range. They reach every cell edge. |
| `fontPreferred` | The cell font's own glyph where it has one, else built-in. |
| `fontOnly` | The cell font's glyphs only. A graphic the font lacks is drawn as the font's U+FFFD, else left blank. |

* A font's graphic is stretched to the whole cell, so that lines touching the edge of the font's glyph box touch the
  edge of the cell and join. A TVF glyph box is the font's cell (nearest neighbor). An outline font's box is its line
  (ascent to descent) by the glyph's advance, area-averaged. `crisp` makes it one-bit: a stroke split between two pixel rows or columns is kept, and an even tone (a shade) is dithered.
* A `.tvf` supplies the graphics it maps. An outline font supplies them only when it is a standard fixed-pitch face
  (see above), and only those that leave ink in the cell. Other outline faces never supply graphics, so with `fontOnly` their graphics
  are blank.
* Without a cell font the setting does nothing: the built-in cell font draws the graphics.
* Only cells are affected. UI text (menus, captions, labels, buttons) always takes a character from its UI font and
  then the fallback fonts, whatever this says. Styled frames, scroll bars, shadows and window chrome are GPU shapes and
  never glyphs.
* Changing the value rebuilds the cell font and its glyph atlas, never the UI text.

### TVF bitmap fonts

`cellFont`, `uiFont` and `uiFontSemibold` also take a `.tvf`, a fixed-cell 1-bit font in
the [TVF format](tvf-format.md) that the [Font Designer](../tools/TSharpVision.FontDesigner/README.md) writes:

```json
"typography": { "uiFont": "Retro.tvf", "cellFont": "Retro.tvf", "rendering": "crisp" }
```

* **Only the Unicode map selects glyphs.** A glyph ID and a code of an older character set are not characters.
  A theme never turns a legacy map on: `@` shows a special picture only if the font maps U+0040 to that glyph.
* An unmapped character takes the key's normal fallback. A mapped blank glyph stays blank.
* Unlike a TrueType cell font, a TVF is not classified: every mapped character is used, Czech and Greek included.
  U+2500-259F in cells follows [`graphicGlyphs`](#cell-graphics): built-in by default, so that borders and shades join.
* Cells draw BMP characters of one cell. Clusters, wide characters and characters above U+FFFF keep the built-in
  path. UI text also draws mapped characters above U+FFFF. A base letter with combining marks takes the fallback.
* The grid, baseline, caret, hit testing and wrapping do not follow the font unless
  [`cellGrid`](#font-owned-cell-grid) is `font`. By default the bitmap is fitted to the cell:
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

### Pixel fonts

A *pixel font* is a `.tvf`, or a TrueType font made from a bitmap whose native grid the
theme declares. All keys are optional, inherited and changed in the Theme Designer (Properties > Typography):

```json
"typography": {
  "uiFont": "fonts/Retro-8x16.ttf", "cellFont": "fonts/Retro-8x16.ttf",
  "pixelScaling": "uniform", "pixelGridWidth": 8, "pixelGridHeight": 16, "boldSynthesis": "none"
}
```

* `pixelScaling`: `fit` (the default) is the scaling described in [TVF bitmap fonts](#tvf-bitmap-fonts),
  which may scale by 1.5 or stretch one axis, and sizes a TrueType font continuously. `uniform` uses one whole factor
  `k = min(floor(cellW / W), floor(cellH / H))` for both axes, so a square source pixel is a k x k square.
  `independent` uses `floor(cellW / W)` across and `floor(cellH / H)` down, so a source pixel may be a rectangle, but
  every one has the same whole size. `W x H` is the native glyph box; the cell is the drawable cell in device pixels,
  so the display density is already in it and is never applied twice.
* Placement: centred across; the glyph baseline (`ky` times the font's rows above the baseline) on the cell's text
  baseline, moved only as far as needed to keep the whole box in the cell. The rest of the cell is margin. Nothing is
  clipped and nothing is stretched. A native box that does not fit the cell once (for example 8x16 in a 7x15 cell)
  keeps `fit`, and the diagnostics say so (`pixelScaling=uniform->fit fallback="..."`).
* UI text: the same factors for a box of the cell's height (and width). Below `sizeScale` 1 the factor nearest to
  `k x sizeScale` by ratio is taken (at least 1, at most `k`; per axis for `independent`), so `0.8` of 2x is 2x and
  `0.8` of 3x is 2x. Equal native fonts get equal line height, baseline and advance whether they are TVF or TrueType.
  A pixel font is never emboldened; give a second file in `uiFontSemibold` for a semibold.
* `pixelGridWidth`, `pixelGridHeight` (1-64): the native grid of the theme's own TrueType faces (`uiFont`,
  `uiFontSemibold`, `cellFont`), for example 8 and 16. They are needed because a TrueType file does not say which
  bitmap it came from; nothing is guessed from its name, family, pitch or em square. The declaration is checked: the
  face must be fixed pitch, its ascent plus descent must be `pixelGridHeight` rows at one pixel per source pixel, and
  its printable ASCII outlines must lie on that grid. Otherwise it keeps continuous scaling and the diagnostics give the
  reason. A `.tvf` carries its own grid and ignores them. Without `pixelScaling` they do nothing.
* With the 12x27 cell of 20 pt JetBrains Mono: an 8x8 font is 8x8 (`uniform`, 2 pixels of margin left and right) or
  8x24 (`independent`); an 8x16 font is 8x16 under both. With the 16x35 cell of 26 pt an 8x8 font is 16x16 or 16x32.
  Whole factors can therefore be smaller than `fit`, which uses 1.5 across; with
  [`cellGrid: "font"`](#font-owned-cell-grid) the grid follows the font instead.
* Cell graphics of the font (`graphicGlyphs` `fontPreferred` or `fontOnly`) are drawn exactly like text, and the margin
  around the glyph is filled so that frames still join: box drawing and blocks repeat their outermost row or column,
  shades (U+2591-2593) continue their pattern. Inside the glyph box every source pixel stays a whole rectangle; only
  margin pixels are added. With `fit` graphics are stretched to the whole cell. Built-in graphics and styled
  GPU frames do not change.
* `boldSynthesis`: `auto` (the default) emboldens a TrueType face that has no semibold file (also for
  `titleWeight: semibold`). `none` never does: semibold text uses `uiFontSemibold` when it names another file, else the
  regular face. Modern themes keep `auto`.
* `rendering` does not soften a pixel font under `uniform` or `independent`: it is drawn with hard pixels.
* With `TSHARPVISION_SDLGPU_DIAGNOSTICS=1` every font build logs the resolved file, format, native size, requested
  and effective scaling, scale factors, glyph box and place, cell, baseline, line height, density, the display's
  content scale and the weight rule, once per build, for the screen and for Theme Designer previews.
* Limits of the TrueType grid: one grid serves all of a theme's TrueType faces (and is inherited by a child theme
  that changes the font), so two TrueType pixel fonts of different sizes cannot both be pixel faces. Which characters a
  TrueType cell font supplies is still decided by the cell font rules above (a face with ink at U+00A0, for example,
  supplies ASCII only); a TVF supplies every character it maps. Only printable ASCII is checked against the grid;
  other glyphs are snapped to it. The check works on whole rows at one pixel per source pixel, which is exact when
  the em square is a whole number of source pixels across (as in fonts converted from bitmaps).
* A glyph that a TrueType pixel face maps but leaves blank (a deliberate space-like glyph) is drawn blank, as in a TVF;
  it is not replaced by the built-in graphic. An ordinary (non-pixel) TrueType cell font keeps the ink rule above.
* Caches are bounded: at most 4,096 cell masks per TrueType cell font and 4,096 decoded glyphs per pixel
  face. When a cache is full it is emptied and refilled on demand; the drawing does not change.

### Font-owned cell grid

By default the base font (`[graphics] fontName`, a TrueType font or a `.tvf`) sets the
terminal cell and a theme's `cellFont` is fitted into it. With `cellGrid: "font"` the theme's cell font owns the cell:

```json
"typography": { "cellFont": "fonts/Retro-8x10.tvf", "cellGrid": "font", "pixelScaling": "uniform" }
```

* **Eligible fonts.** A `.tvf`, or a TrueType font with `pixelScaling` `uniform` or `independent` and
  `pixelGridWidth`/`pixelGridHeight` that passes the pixel-face check of [Pixel fonts](#pixel-fonts) (run once per
  file content). Anything else keeps the base cell: no `cellFont`, a conventional TrueType font,
  a font that cannot be opened, the classic presentation and the CPU-compositing fallback. The reason is logged
  (`[SDLGpu] cellGrid=font not applied: ...`, once per reason).
* **Pixel-face check timing.** The check runs when the theme is applied, on the thread of the application, once per file
  content; it normally takes a few milliseconds. At startup it comes before the window is sized, so the configured
  columns and rows are kept. A check that could not finish (the renderer closed, or a file locked while it is being
  saved) is not remembered and runs again on the next theme application; a definite answer, pass or refusal, is
  remembered for the file content.
* **Cell that cannot be built.** The new cell's fonts and pipeline are complete before the old ones go. If they cannot be
  built, the cell before stays, the layout returns to it and the reason is logged; the same theme does not try again
  until it is applied anew.
* **Styled failure.** If the styled presentation becomes unavailable after a font-owned grid was applied (for example
  a pipeline rebuild that fails), the base cell is restored on the next pass of the event loop, with the reason
  `the styled presentation is unavailable (...); the base cell is kept`. The grid is not re-applied by itself when
  the styled presentation recovers, and that theme's grid is not requested again (`styled rendering failed with this
  theme's font grid`); applying another theme, or this theme again from its file, does that.
* **Size.** The logical cell is the native box times the whole factors nearest to the base font's logical cell: one
  factor from the heights (the line is kept), or one per axis under `independent`. An 8x10 font over a 10x20 base
  cell is 16x20 (2x); an 8x8 font is 24x24 (3x) or 8x24 under `independent`. The baseline is the native baseline
  times the vertical factor. The density applies once, to the factor, as for a bitmap base font: never fractional,
  never twice; at most 256 device pixels a side.
* **What changes.** The cell metrics, the columns and rows (`cmScreenResized`), the pointer and hit mapping, the
  styled chrome geometry, the glyph cache and atlas (rebuilt once, before the first frame laid out for the new cell),
  and the UI text size, which follows the cell. The window keeps its size, maximized or full screen too; the grid is
  recomputed from the drawable, and a remainder of less than one cell is letterbox. When the theme is the
  configured style at startup, the window is sized for the configured columns and rows instead (unless maximized or
  full screen). A display density change keeps the theme's grid. Switching to a theme without it, to the classic
  presentation or off restores the base cell exactly. A colour-only change, or a reload that leaves the font file
  unchanged, does not touch the layout; a changed file is read again.
* **Base font.** Characters the cell font does not supply come from the base font, drawn into the theme's cell.
* **Theme Designer.** The key is edited, validated, saved, reset and undone like the other typography keys. The
  embedded preview (`StyledThemePreviewView`) has a geometry of its own: its rectangle of host cells is a
  pixel rectangle in which the theme's own cell is laid out in whole cells, anchored top-left, with the remainder left
  as letterbox. The grid is decided by the screen's own resolver and rules (including the pending pixel-face check);
  the preview's fonts are built for that cell (the screen's font set is shared only when it is built for the same
  density and grid) and released with the preview. The preview is a picture: no input goes
  into its content. The host's cells and theme are untouched. `StyledThemePreviewView.Diagnostics` reports the geometry, the grid decision, the
  effective fonts and the renderer's findings (RW01-RW05); the designer shows them with Ctrl+T and under Validation.
* **Limits.** Tested on Windows only. A very large cell in a small window can leave only a few
  columns; the grid never drops below 2x1, as with any font.
* **Bitmap base font at startup.** With a `.tvf` base font the configured columns and rows are reduced,
  if needed, so that the first window fits the usable area of its display (one stderr line names the reduction; 48 px are left for the title bar and 16 px for the side borders).
  TrueType base fonts are not changed.

### Typography diagnostics

The catalog (TVDemo's theme list, `IPresentationThemeService` diagnostics) and the Theme Designer check
the **resolved** typography of a theme, inheritance included, for settings that cannot behave as written. These are
static checks: no font is opened and nothing is drawn. Errors stay loader errors; these findings are *warnings* (a
fallback the theme can correct) or *notes* (expected behaviour worth knowing, or an inherited value the child cannot
clear). Each one starts with the key, its value and, when another theme of the chain declares it, `(from 'parent')`,
and ends with a fix. Overlapping findings are reported once, by the root cause.

| Rule | Severity | When |
|---|---|---|
| TW01 | warning (note when inherited) | A whole pixel grid, but no TrueType font of the theme can use it (a `.tvf` carries its own grid; the system UI font, `uiFont: cell` and the built-in cell font never use one). |
| TW02 | warning | Only one of `pixelGridWidth` / `pixelGridHeight`: an incomplete grid is not used. |
| TW03 | warning (note with a `.tvf` role) | `pixelScaling` uniform or independent, TrueType roles, no declared grid: they keep continuous scaling. |
| TW04 | warning | A whole grid with `pixelScaling: fit`: the grid is used only with uniform or independent. |
| TW05 | warning | `cellGrid: font` without a cell font in effect: the base cell is kept. |
| TW06 | warning | `cellGrid: font` with a TrueType cell font that is not a pixel face (fit, no grid): the base cell is kept. |
| TW07 | warning (note when inherited) | `graphicGlyphs` other than `builtIn` without a cell font: it has no effect. |
| TW08 | note | `boldSynthesis: none` and no separate semibold file: semibold UI text and titles use the regular face. |
| TW09 | note | `boldSynthesis: none` with `.tvf` UI faces, which are never emboldened anyway. |
| TW10 | note | `graphicGlyphs: fontOnly` with a TrueType cell font: graphics come only from that font; one it lacks is its U+FFFD or blank, and a proportional or non-standard outline face supplies none. |

What only the renderer can know (whether a TrueType font passes the pixel-face check, which graphics a given font
really has under `fontOnly`, a font that fails to open) is logged at run time and is not part of these checks; TW10
only names the combination. `fontOnly` never substitutes: a graphic the cell font lacks is its U+FFFD or blank. A
`system:` font that is not installed on the checking machine counts as the system UI font there, so a finding that
depends on it (TW01, TW03, TW08) can differ between machines; the missing font is reported as its own warning.

### Inheritance

Schema v1 has three states per key: **absent** (inherited from `baseTheme`), **own** (this file's value) and, in the
Theme Designer, **reset** (removing the own value, so the key is inherited again). There is no syntax to *unset* an
inherited value in a child: a child cannot return a key to the built-in default except by stating that default value.
In particular:

* `uiFontSemibold` needs `uiFont` in the same file: a child that wants another semibold face restates `uiFont`.
  Setting `uiFont` alone resets the semibold face to the regular face (synthetic bold unless `boldSynthesis: none`).
* `pixelGridWidth` and `pixelGridHeight` are inherited one by one: a child that sets one side inherits the other.
* `cellFont` set to `"cell"` returns cell text to the built-in cell font; an inherited `graphicGlyphs` or pixel grid
  then has no effect and is reported as a note (TW07, TW01).
* A `logo` object replaces the base's logo as a whole; an inherited logo cannot be switched off.
* `description` is not inherited; `appearance` is.
* `decoration.desktopPattern` and other defaults of the built-ins come from the built-in at the root of the chain.

### Theme order

Theme lists are deterministic: `classic`, then the built-ins in their fixed order (`modern-light`, `modern-dark`),
then every external entry ordered by entry id (ordinal). Folders are read in ordinal folder-name order (at most 64),
and when two folders define the same id the first folder wins. There is no `order` key: to place a theme,
choose its id. An invalid folder, or a later folder that repeats a valid theme's id, is listed under its own entry id
`invalid:<folder>` with its errors, so selecting it can never apply the theme that won the id.

### Schema and loader

`themes/theme.schema.json` (draft 2020-12) and the loader agree on every key, type, range, pattern and dependency.
A JSON Schema cannot express a few rules of the loader: duplicate keys
(a JSON parser merges them before validation), comments and trailing commas, files that must exist, inheritance
(base theme existence, cycles, depth), duplicate ids across folders, `name` trimming and platform-specific file-name
rules. `schemaVersion` must be written as the integer `1`: the loader refuses `1.0` and `1e0`, which JSON Schema's
`const: 1` treats as equal.

### Version policy

- A `theme.json` with `schemaVersion` 1 that is valid in 2.0.0 stays valid in every later 2.x version.
- A later 2.x version may add optional keys and values. An older version reports them as errors, so a theme that uses them needs
  the version that brought them, or a newer one.
- What a theme inherits is not frozen: colours and details that it takes from `modern-light` or `modern-dark` may be refined. Set
  what must not change in the theme itself.
- The policy is about the file. The API that edits it is a [preview](migration-1.5-to-2.0.md#preview-apis).

### Logo

* `path`: a PNG inside the theme folder (8-bit greyscale, RGB, RGBA or palette; not interlaced), at most 1 MiB and
  1024 × 1024. SVG is not supported in this version.
* `placement`: `bottom-right` (default), `bottom-left`, `top-right`, `top-left`, `center`; inside the desktop with a
  one-cell margin. The logo is drawn at its natural size (image pixels × display density), scaled down to fit
  `maxWidthCells` × `maxHeightCells` (defaults 24 × 8), never up. `opacity`: 0.05–1, both bounds included.
* A `logo` object replaces the base theme's logo as a whole: an option it leaves out is the default, not the base's.
  Without one the base's logo is inherited. An inherited logo cannot be switched off.
* Applying a theme without a logo releases the logo's GPU texture; returning to a theme with one
  uploads it again.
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

*Options → Theme…* opens a window that lists the built-in themes and those in the themes folder with their status. TVDemo
ships no external theme: copy theme folders to `themes` next to it, or name a folder of them with
`TSHARPVISION_SDLGPU_THEMES_DIR`.
External themes are listed after the built-ins by id. Select one and press *Apply* (or Enter / double-click);
the window stays open, so you can keep using the other demos (dialogs, lists, menus, input, check and radio buttons,
the editor, moving and resizing windows, Unicode) while switching. *Reload current theme* (also in the Options menu)
re-reads the active external theme after you edit its files; *Rescan folder* picks up new or removed theme folders.
*Details* has the selected theme's whole description and every error or warning, however long: press Tab or Alt+L to
go there, and scroll with the arrow and page keys or the wheel. A result message too long for its rows is shown there
as well.
The active theme is marked `(•)`. When its file cannot be used any more (a failed *Reload current theme*, or a rescan),
its last good version stays on screen and its entry is marked `(!)`; *Details* says what is wrong with the file, and
after a failed reload that entry is selected. Applying it is refused until the file is right again.
The window stays inside the desktop when a theme with its own cell grid changes the number of cells: it moves, and on
a desktop smaller than its usual size it gets smaller.
To start in a theme: `set TSHARPVISION_SDLGPU_STYLE=modern-dark`.

The items appear only when the active driver offers themes (`TDisplay.PresentationThemes`, the SDL GPU driver); on
other drivers the Options menu is unchanged.

## Using themes in your application

No code is needed to brand an application: ship a `themes/<folder>/theme.json` next to it and set
`[sdl] style=<id>` in its configuration file. An application that is [configured in code](drivers.md#sdl-settings-in-code)
sets `SdlDriverConfiguration.Style` and `ThemesDirectory`.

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
    PresentationThemeResult result = themes.Apply(id);   // e.g. "modern-dark", an external id, or "classic"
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
