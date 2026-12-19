# TSharpVision Theme Designer (experimental)

Standalone editor for schema-v1 styled themes (`theme.json`), built with TSharpVision on the SDL GPU driver.

```shell
dotnet run --project tools/TSharpVision.ThemeDesigner -- [path/to/theme.json] [--themes <directory>]
```

* **New** derives a theme from Modern Light, Modern Dark or any valid theme folder, and saves only what you change.
* **Edit** all 70 color tokens and the 16 cell-palette colors, with inherited and own values and reset.
* **Workspace** for a large window: Groups, a Properties table (Status, Name, Value, Parent, Source, with swatches),
  the details below it under the property's key, Find at the top right, Validation and the file at the bottom.
* **Whole values**: Enter, a double click or *Edit...* opens a value's editor; *Edit > Whole value and parent* shows
  what a column cuts.
* **Switch** (F6) between the editor and the open live preview. The status line is F2, F3, F4, F6, F9, Ctrl+N,
  Ctrl+Z, Ctrl+Y, and Alt+X at the right.
* **Color picker** (Enter, Ctrl+Enter or a swatch): HEX, RGB, alpha and HSV fields with bars, and contrast before and after.
* **Cell palette** (F7): the 16 cell colors together, with the pairs that editors, tables and memos use.
* **Metrics** (11): typed numbers with range and unit. An unset one shows what the renderer does instead.
* **Decoration** (23): a list of the allowed values, with the meaning of each.
* **Typography** (9): text and title settings, the cell font, and an ordered font fallback list (`system:` fonts,
  `cell`, or files in the theme folder).
* **Import into theme** (in the font dialog): a `.ttf`, `.otf`, `.ttc` or `.tvf` file (a bitmap font from the
  [Font Designer](../TSharpVision.FontDesigner/README.md)), copied into the theme's folder by Save
  or Save as, never over another file.
* **Assets** (5): the theme's logo, imported as a PNG the runtime reads, with placement, size limits and opacity.
* **Undo / Redo** (Ctrl+Z / Ctrl+Y): one step per edit; the unsaved mark compares with the saved file.
* **Validation** also lists low-contrast pairs. Enter on one goes to its colors; none of them blocks saving.
* **Help** (F1, also in dialogs): an offline manual with a topic for every property, Contents, an Index and
  full-text Search, in TSharpVision's own help window.
* **Explain** (Shift+F1): what the selected setting does, or every contrast pair of the selected color.
* **Save / Save as** validate with the driver's own loader, write atomically and never overwrite silently.
* **Live preview** (F9) shows the unsaved theme, and the color picker's candidate, on a real sample application in
  a theme scope of its own. The editor's look does not change and nothing is written.
* **Apply saved** (Shift+F9) shows the whole designer in the saved theme. F8 closes either preview.

To use a theme, copy its folder (`<id>/theme.json` plus its assets, and the folders of external parents) into the
application's `themes` folder. There are no theme packages, and this tool is not packaged either.

The full workflow, keys and rules are in [docs/theme-designer.md](../../docs/theme-designer.md). The format is in
[docs/styled-themes.md](../../docs/styled-themes.md).

Tests: `tests/TSharpVision.ThemeDesigner.Tests` (real event loops on the null driver) and the `E8a` tests of
`tests/TSharpVision.Drivers.SDL.Tests` (document, real theme service, GPU captures), and the `E8b1` tests there for
metrics, decoration and typography, the `E8b2` tests for bundled and imported fonts, and the `E8b3` tests for
undo, contrast and the logo, the `E8b4` tests for the color picker and the palette table,
the `E8b5` tests for the memo, the `E8c` tests for the live preview, the `E8d1` and `E8d1b` tests for the workspace
and the `E8d2` tests for help.
