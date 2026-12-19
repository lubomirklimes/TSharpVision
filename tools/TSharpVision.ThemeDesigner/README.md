# TSharpVision Theme Designer

Standalone editor for schema-v1 styled themes (`theme.json`), built with TSharpVision on the SDL GPU driver.

```shell
dotnet tool install --global TSharpVision.ThemeDesigner --version 2.0.0-preview.1
svtd [path/to/theme.json] [--themes <directory>]
```

From the source: `dotnet run --project tools/TSharpVision.ThemeDesigner -- <arguments>`.

* **New** derives a theme from Modern Light, Modern Dark or any valid theme folder, and saves only what you change.
* **Edit** all 70 color tokens and the 16 cell-palette colors, with inherited and own values and reset.
* **Workspace** for a large window: Groups, a Properties table (Status, Name, Value, Parent, Source, with swatches;
  a narrow one shows the parent's value below the table instead), the details below it under the property's key, Find at the top right, Validation and the file at the bottom.
* **Whole values**: Enter, a double click or *Edit...* opens a value's editor; *Edit > Whole value and parent* shows
  what a column cuts.
* **Switch** (F6) between the editor and the open live preview. The status line is F2, F3, F4, F6, F9, Ctrl+N,
  Ctrl+Z, Ctrl+Y, and Alt+X at the right.
* **Color picker** (Enter, Ctrl+Enter or a swatch): HEX, RGB, alpha and HSV fields with bars, and contrast before and after.
* **Cell palette** (F7): the 16 cell colors together, with the pairs that editors, tables and memos use.
* **Metrics** (11): typed numbers with range and unit. An unset one shows what the renderer does instead.
* **Decoration** (23): a list of the allowed values, with the meaning of each.
* **Typography** (15): text and title settings, the cell font, and an ordered font fallback list (`system:` fonts,
  `cell`, or files in the theme folder), plus cell graphics, pixel scaling, the pixel grid width and height, bold
  synthesis and the cell grid. The embedded preview has a geometry of its own: it lays the theme's own cell (a
  font-owned grid included) out in its area, and Preview > Typography details (Ctrl+T) lists what it renders with.
* **Appearance**: `light` or `dark`, listed with the theme's id, name, description and parent. It is descriptive
  metadata, inherited when absent, and changes no rendering in version 2.0.
* **Import into theme** (in the font dialog): a `.ttf`, `.otf`, `.ttc` or `.tvf` file (a bitmap font from the
  [Font Designer](../TSharpVision.FontDesigner/README.md)), copied into the theme's folder by Save
  or Save as, never over another file. The file dialog starts where the last one was, else in the theme's folder.
* **Assets** (5): the theme's logo, imported as a PNG the runtime reads, with placement, size limits and opacity.
* **Undo / Redo** (Ctrl+Z / Ctrl+Y): one step per edit; the unsaved mark compares with the saved file.
* **Validation** also lists low-contrast pairs, and typography combinations that have no effect (warnings) or are
  deliberate (notes), following inheritance and naming the theme that sets the value. Enter on one goes to its
  property; none of them blocks saving.
* **Help** (F1, also in dialogs): an offline manual with a topic for every property, Contents, an Index and
  full-text Search, in TSharpVision's own help window.
* **Explain** (Shift+F1): what the selected setting does, or every contrast pair of the selected color.
* **Save / Save as** validate with the driver's own loader, write atomically and never overwrite silently.
* **Reload from disk** (File menu) reads the file, its parents, fonts and logo again after another program changed
  them. It asks about unsaved changes, and a file that is not valid leaves the open theme as it is.
* **Live preview** (F9) shows the unsaved theme, and the color picker's candidate, on a sample application in a
  theme scope of its own. It is a live picture: it takes no mouse and no keys. The editor's look does not change and
  nothing is written.
* **Typography details** (Ctrl+T) lists what the live preview renders with: its cell and grid, the cell grid
  decision, the fonts, their fallbacks and the renderer's findings, which also appear under Validation as
  `preview:` entries (no edit, never saved).
* **Apply saved** (Shift+F9) shows the whole designer in the saved theme. F8 closes either preview.

To use a theme, copy its folder (`<id>/theme.json` plus its assets, and the folders of external parents) into the
application's `themes` folder. There are no theme packages.

The full workflow, keys and rules are in [docs/theme-designer.md](../../docs/theme-designer.md). The format is in
[docs/styled-themes.md](../../docs/styled-themes.md).

Tests: `tests/TSharpVision.ThemeDesigner.Tests` (the editor on the null driver) and
`tests/TSharpVision.Drivers.SDL.Tests` (themes, live preview and rendering).
