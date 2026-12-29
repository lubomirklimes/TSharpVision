# Theme Designer

> The [format of the themes](styled-themes.md) that the designer edits may still change before the final 2.0 release. Themes
> are not packages: an application gets a theme by copying its folder.

The Theme Designer creates and edits schema-v1 `theme.json` files: the theme's name, description, parent and
`appearance`, all 70 `colors` tokens, the 16 `cellPalette` colors, all 11 `metrics`, 23 `decoration` and 15
`typography` settings, and the logo of `assets`. It has undo and redo and reports contrast. It is a TSharpVision
application on the SDL GPU driver, and its preview is drawn by that driver's styled renderer.

## Run it

The designer is the [.NET tool](tools.md#theme-designer-and-font-designer) `svtd`:

```shell
dotnet tool install --global TSharpVision.ThemeDesigner --version 2.0.0-preview.1
svtd
svtd path/to/themes/my-theme/theme.json
svtd --themes path/to/themes
```

In a clone of the repository, `dotnet run --project tools/TSharpVision.ThemeDesigner -- <arguments>` runs it from the source.

`--themes` (or `TSHARPVISION_SDLGPU_THEMES_DIR`) is the folder offered for parents, Open and Save As. Without it,
external parents come from a `themes` folder next to the designer, if there is one, and Save As starts in
`Documents/TSharpVision Themes`, which an update of the tool does not replace.

Preview needs the SDL GPU driver on a backend with the shader pipeline (Direct3D 12, Vulkan, Metal).

## Make a theme

1. **File > New** (Ctrl+N). Enter an id (`a-z`, `0-9`, `-`; up to 48 characters), a name and optionally a description,
   and choose the parent. `modern-light` and `modern-dark` are always offered. To extend another theme, point
   *Parents from* at its themes folder and press *List*.
2. Choose a group, or type in **Find** (Ctrl+F), which searches the names and keys of every group.
3. Press Enter on a property, or double-click it. A color opens the color picker, a number is typed below the
   table, a decoration, a text style, a font or the logo opens its editor, and a text too long for the field opens
   in a dialog.
4. **File > Save** (F2). The first save asks for the themes folder and creates `<folder>/<id>/theme.json`.
5. **F9** shows the theme live, before and after saving. **Preview > Apply saved** (Shift+F9) applies the saved one
   to the whole designer.

## The workspace

The designer is made for a large window (the default is 120x37). Smaller ones work with shortened columns and less
of the editor. 80x25 is not a target.

| Part | What it has |
|---|---|
| Groups | the left panel |
| Properties | the table, with Find at its top right |
| Details, below the table and an empty row | headed by the property's key, for example `cellPalette.magenta`. Left, after an empty row: the value, its range or error, the value in effect and *Reset*, *Edit...*, *Parent...*. Right, from the key's row: what the setting does or a color's contrast pairs (F1 always has the whole topic) |
| Validation | three scrolling rows, two under 30 window rows, more on a very tall one |
| Bottom lines | `id extends parent`, errors and warnings, the file, and the last message |

Every kind of property has the same columns:

| Column | What it shows |
|---|---|
| Status | the marks below |
| Name | the property |
| Value | the value in effect, for a color with a swatch |
| Parent | the parent's value, for a color with a swatch, or a dash where there is none (only in a wide table, see below) |
| Source | `Own`, `Own = parent`, `Inherited`, `Logo default`, `Reset by UI font`, or `This theme` for id, name, description and parent |

A translucent swatch is over a checker and, where it has three cells, over its surface in the last one. A click on
the Value swatch opens the picker. A click on the Parent swatch selects the row.

**Narrow table**: beside a docked preview, and in a small window, the table leaves the Parent column out, so that Name
and Value can be read. Nothing is lost: *Source* still says where the value comes from, for an inherited value *Value*
is the parent's, and for a value of the theme's own the line below the Value field shows what the parent has instead of
repeating the value. A wider window (or closing the preview) brings the column back.

A column cuts only what is shown, with `…`. To see or change all of a value:

* Enter or a double click opens its editor. *Edit...* does the same, and for an id, name or description always a
  dialog.
* *Edit > Whole value and parent*, or a click on the *Effective* or *Parent* line below the Value field, shows both complete, to select or copy.
* *File > Theme path*, or a click on the path at the bottom, shows the whole path.

The Status column has these marks. *Source* says the rest in words, and *Validation* gives an error's reason:

| Mark | Meaning |
|---|---|
| `•` | The theme sets this value itself (also when it equals the parent's). |
| `*` | Changed since the last save. The title shows `*` too. |
| `!` | Not a valid value, or an error on this setting. It blocks Save and Preview; typed text stays as typed. |

| Key | Action |
|---|---|
| Enter | On a color, a choice or a font: open its editor. On another value: edit it, and Enter again returns to the list. |
| Ctrl+Enter | Open the selected color's picker or the selected value's editor, also from the Value field. |
| F6 | Change between the editor and the open live preview. Without one it does nothing but say so. |
| F7 | The 16 cell colors together. |
| Alt+V | Type into the Value field. |
| Alt+T | The selected color's contrast pairs, where the window has room for the list. |
| Esc | Drop an invalid entry, or return to the list. It never closes or discards the theme. |
| F4 | Reset the selected color or setting to inherited. |
| Ctrl+Z | Undo. |
| Ctrl+Y, Ctrl+Shift+Z | Redo. |
| Shift+F1 | Explain the selected setting and each of its values, or list the contrast pairs of the selected color. |
| Ctrl+L | The whole message selected under *Validation*, wrapped (Edit > Whole validation message). |
| F1 | [Help](#help) on what has the focus, also in every dialog. |
| F2 / F3 / Ctrl+N | Save / Open / New. |
| F9 | Open the live preview of the unsaved theme, or activate the open one. |
| Shift+F9 | Apply the saved theme to the whole designer. |
| F8 | Close either preview (the saved one restores the editor's look). |
| Ctrl+T | Typography details: what the live preview renders with (Preview > Typography details). |
| Ctrl+F | Find a property. |
| Ctrl+W | Close the theme. |
| Alt+X | Exit. |

Colors are `#RRGGBB`. A `colors` token may also be `#RRGGBBAA` (focus ring, shadows and similar). A `cellPalette`
color is always opaque `#RRGGBB`. Nothing you type is trimmed or repaired.

## Help

The designer carries its manual and needs no network: `Help/theme-designer.hlp` next to the executable, shown by
TSharpVision's own help window. Build, `dotnet run` and `dotnet publish` (single file too) put it there.

* **F1** opens the most specific topic of what has the focus: the selected property's own (meaning, valid values,
  built-in values, when it takes effect, inheritance and reset, related keys), the section of a group, a dialog's,
  the preview's. On a menu item it closes the menu and explains the item.
* **Help > Contents** is the manual by section.
* **Help > Index** lists every property by name and by key, the color groups and the concepts, alphabetically. Type
  the first letters to jump. Up, Down, Page Up and Page Down move the entry, Enter opens it.
* **Help > Search** searches the full text of all topics for every word typed, in any order, ignoring case, also
  inside longer words. More occurrences rank higher, title words count most and the exact phrase adds to the rank.
  There are no operators, quotes or wildcards. The index is listed last.
* In help, Tab and Shift+Tab select a link, Enter or a click follows it, Backspace returns to the place that was
  left, Alt+C, Alt+I and Alt+S open Contents, Index and Search. The status line shows those keys.

Help is modal, like a dialog: the designer's other keys wait, and Esc or the close button returns to exactly the
control, cursor, selection and candidate that were there. It changes neither the theme nor its history, the preview
or staged imports.

In Modern Light and Modern Dark the help page is light yellow. The other looks, a previewed theme included, keep
their own help colors, and the live preview's sample is never affected.

To change the manual, edit `tools/TSharpVision.ThemeDesigner/Help/theme-designer.txt` above `.topic Index=1`. An
empty row inside a topic is a line with one space. What follows `.topic Index=1` is generated from the designer's
and the driver's tables:

```powershell
$env:TSV_REGENERATE_DESIGNER_HELP = '1'
dotnet test tests/TSharpVision.ThemeDesigner.Tests --filter FullyQualifiedName~The_generated_part
Remove-Item Env:TSV_REGENERATE_DESIGNER_HELP
```

Without the variable that test fails when the generated part is out of date. A link to no topic fails the build.

## Colors

### States

| What | Where it shows |
|---|---|
| Effective color | the *Value* column with its swatch, and *Effective* with the *Pick* swatch below the table |
| Inherited color | the *Parent* column with its swatch, or in a narrow table the *Parent* line below the Value field |
| Own override | `•`, *Source* `Own` (`Own = parent` when it equals the parent's) |
| Unsaved edit | `*`, and `*` in the window's title |
| Not a value | `!`, *Invalid* and *Esc drops the entry* below the value, the reason under *Validation* |

### The color picker

Enter or a double click on a color, Ctrl+Enter, *Edit...*, a click on the swatch in its Value or on *Pick* all open
the same picker.

* **Hex** is focused and selected: type or paste, then Enter. Ctrl+C, Ctrl+V and Ctrl+X work as in any field.
* **Red, Green, Blue, Alpha** are numbers from 0 to 255. **Hue** is 0 to 360, **Sat** and **Val** are 0 to 100. Beside
  each is a bar of the colors it would give: click or drag, or use Left and Right (1), PgUp and PgDn or Ctrl with
  Left and Right (16), Home and End. Alpha is not offered for a cell color, which is opaque.
* *New* is the candidate. A translucent one is shown over a checker and over the surface below it. *Now* and *Parent*
  are for comparison. The line under the fields says what the focused control does, and *On OK* what OK will do.
* A field that is not a value keeps what you typed, is named and blocks OK. Nothing is clamped, shortened or stripped
  of its alpha.
* Nothing changes before **OK**, which is one undo step, however many changes led to it. Esc, Cancel and the close
  button change nothing. An OK without a change keeps the file's spelling and makes no step.
* **Reset to parent** (Alt+E or F4) also waits for OK.
* **OK, next** and **OK, previous** (Alt+N, Alt+P) set this color and go on to the next one of the list, one step
  each. Cancel then drops only the color in front.
* *Contrast* lists this color's pairs with the ratio now and with the candidate and the threshold of that pair,
  and a sample before and after. Enter on a pair is OK and then the picker of the other color.

### The cell palette table

F7 (*Edit > Cell palette*) shows the 16 indexed colors in four rows of four, with index, name, color and HEX. The
arrows, Home and End move. Enter, a double click or *Edit color* opens the picker; *Show in list* selects the
property.

A cell color is shared: each classic attribute with that index changes, in every Keep cell (editors, tables,
custom views) and in a memo that keeps cell colors (below). Cells with an RGB color of their own never change. Under the table are the indexed pairs the driver
checks, with a sample and what draws them:

* `text`: text that is read;
* `content`: a color that says something (a header, a NULL, bold);
* `backdrop`: a colored background of custom content.

`>` marks the pairs of the selected color. Enter on a pair marks its foreground, Enter again its background.

## Metrics, decoration and typography

The groups follow *Cell palette*. *Decoration* lists all 23 styles; *Frames*, *Controls* and *Menus* below it list
them by subject. Find searches their names and keys too (`metrics.`, `decoration.`, `typography.` list a section).

| Setting | How it is edited |
|---|---|
| Number (metrics, text size, title size, title nudge, pixel grid width and height) | Type it in the Value field. The range and unit are below the field. The decimal separator is a point, whatever the OS uses. |
| Choice (decoration, rendering, title weight and centering, cell graphics, pixel scaling, bold synthesis, cell grid, appearance) | Enter, or a click on the Value field, lists the allowed values with their meaning. Moving the highlight changes nothing; Enter or OK chooses, Esc cancels. |
| Fonts (UI font, semibold, cell font) | A dialog with eight ordered rows. Esc or Cancel changes nothing. |

An invalid entry (number, color, id, name or description) stays visible as typed, while the theme keeps the value
it had before you started typing. Esc or Undo drops the text.

### Auto

Some settings have no value until a theme of the chain sets one, and the renderer decides: *Auto (formula)* for the
window and menu radii and the shadow offset, *Whole cell* for the two scroll-bar thicknesses, *Auto (text)* for the
title size, *System UI font*, *Automatic* and *Built-in font* for the fonts. The format expresses this only by leaving the key out, so
a child theme cannot go back to it when its parent sets a value: Reset always means "the parent's value".

### Fonts

* A row is `system:<file name>` for an installed font (`system:verdana.ttf`), or the path of a `.ttf`, `.otf`,
  `.ttc` or `.tvf` (a [bitmap font](styled-themes.md#tvf-bitmap-fonts)) file inside the theme's folder (`fonts/Brand.ttf`). Put the file there yourself, or import it (below).
* The first installed entry is used. *Move up* and *Move down* (Alt+U, Alt+D) change the order. An empty row is an
  unused row. A comma never separates fonts.
* *Use cell* selects the built-in cell font, which is always a single value. In the *Cell font* row it switches a
  parent's cell font off.
* A font that is inherited stays inherited when you press OK without a change. *Make own* copies it into this theme.
  A parent's path is a file in the *parent's* folder, so it cannot be copied unless the same file is in this one.
* Setting the UI font resets the semibold face. A semibold face needs this theme's own UI font and cannot accompany
  `cell`. A conflict is reported under *Validation* and never repaired silently.
* An installed font is found by file name in the operating system's font folders, without their subfolders (on macOS
  also in `Supplemental`). Linux font folders are searched with their subfolders. A missing one is a warning, and the system UI font is used.

### Import a font

1. Select *UI font* (or *UI font, semibold*, or *Cell font*) and press Enter.
2. Select the row the font should take in the order and press **Import into theme** (Alt+I).
3. Choose the `.ttf`, `.otf`, `.ttc` or `.tvf` file. The dialog starts in the folder of the last font you imported in
   this session, else in the theme's own folder; for a new theme that has neither, it starts where the last file dialog was, else in the
   current folder. Its name appears in that row; the rows from there on move down.
4. OK, then Save (F2). Save copies the file into the theme's folder; the JSON holds the file name, never your path.

What to expect:

* Your file is only read. Until Save the copy is held in memory, so Cancel in either dialog, *Revert all changes*, a
  discarded theme or a failed save leaves no file behind. A failed Save takes back what it had copied.
* A new theme can import before it has a folder: the first save (Save As) writes the font with it. Save As of any
  theme takes its own fonts and the ones imported in this session along.
* The file name is kept where it is safe (the extension in lower case). The same content under that name reuses the
  file. Different content never replaces a file: the import becomes `name-2.ttf`, `name-3.ttf` and so on.
* A file that is already in the theme's folder is referenced where it is.
* Importing into an untouched inherited list makes it the theme's own: installed fonts stay as fallbacks, the
  parent's files and `cell` do not (a parent's file is in the parent's folder).
* The driver's font rules apply: at most 32 MiB, a TrueType / OpenType signature, no links. A file can pass them and
  still not open; the preview then shows the system UI font (the built-in font for a cell font) and says so. A cell
  font must also have whole font tables, which OK checks.
* A font that a save no longer references stays in the folder: the designer deletes none of your files.

The UI font is the text of bars, menus, titles, labels, buttons and check or radio captions. Input values, list rows,
static text, editors and help are cell content: they keep the built-in cell font unless the theme sets *Cell font*.
See [Bundled fonts](styled-themes.md#bundled-fonts) for what happens to wide, pixel and ASCII-only fonts as UI text
and [Cell fonts](styled-themes.md#cell-fonts) for cells.

### Cell font

*Cell font* (`typography.cellFont`) sets the typeface of input lines, memos, editors, lists, tables,
help and other cell-based views. The grid does not resize unless *Cell grid* is `font` (below). Select the row, press Enter, import or type a reference
and press OK: the live preview (F9) shows it before Save, and Undo, Cancel and Revert write nothing. Some characters
come from the built-in font (box drawing by default, and whatever the font cannot show correctly). F1 on the row
explains it, and *Cell fonts* in help lists the rules.

### Bitmap fonts (TVF)

*Cell font*, *UI font* and *UI font, semibold* take a `.tvf` from the
[Font Designer](../tools/TSharpVision.FontDesigner/README.md): import it with *Import into theme*, press F9 to see
it before Save, and undo and save as with any font. Only the font's Unicode map is used, so a raw import shows
nothing of its own until characters are mapped; Validation warns about a font without mappings. The full rules are
in [TVF bitmap fonts](styled-themes.md#tvf-bitmap-fonts) and in the Designer's help (*TVF bitmap fonts*).

### All typography settings

The *Typography* group has 15 keys:

| Key | Row | Edited as |
|---|---|---|
| `uiFont`, `uiFontSemibold`, `cellFont` | UI font, UI font semibold, Cell font | font list |
| `sizeScale`, `titleSizeScale`, `titleOffset` | Text size, Title size, Title vertical nudge | number |
| `rendering`, `titleWeight`, `titleCentering` | Text rendering, Title weight, Title centering | choice |
| `graphicGlyphs` | Cell graphics: `builtIn`, `fontPreferred`, `fontOnly` | choice |
| `pixelScaling` | Pixel scaling: `fit`, `uniform`, `independent` | choice |
| `pixelGridWidth`, `pixelGridHeight` | Pixel grid width and height, whole source pixels | number |
| `boldSynthesis` | Bold synthesis: `auto`, `none` | choice |
| `cellGrid` | Cell grid: `base`, `font` | choice |

The last six control box drawing in cells, whole-pixel scaling of `.tvf` and TrueType pixel fonts,
a made-up semibold and which font sets the cell size. Each has own and inherited values, Reset (F4), undo and redo
like any other key, and F1 explains it.

The embedded live preview has a geometry of its own: it lays the theme's own cell out in its area, so a
cell grid set by the font (`cellGrid: font`) and whole-pixel scaling show there as in an application in that theme,
while the designer keeps its cells. See [Preview geometry](#preview-geometry-and-typography-details).

### Appearance

*Appearance* (`appearance`) is listed in the *Theme* group after the id, name, description and parent. It says
whether the theme is meant as `light` or `dark`; Enter lists the two values. Without a value of its own a theme
inherits its parent's (`modern-light` is light, `modern-dark` dark), and Reset (F4), undo, redo and Save work as for
any choice. It is descriptive metadata: in version 2.0 nothing reads it, so it changes no rendering and nothing in
the preview.

### Settings that depend on others

* Radii are not used with `corners: square`.
* Focus ring width and gap are not used with `focus: dotted`; shadow offset is not used with `shadows: none`.
* The close inset needs button placement `frame` or `left`; the zoom inset needs `frame`.
* Title size is not used with title weight `activeSemibold`.
* Title centering and nudge show only when text size leaves room in the row (for example 0.8): at 1 the caption is as
  high as its row.
* The desktop dither shows only when the *Desktop pattern* color differs from *Desktop* (the Modern themes make
  them equal).

## Logo

*Assets* lists the five keys of `assets.logo`. *Edit > Logo* opens the file's dialog from anywhere.

| Setting | Key | Values | Default |
|---|---|---|---|
| Logo file | `path` | a `.png` inside the theme's folder | none |
| Logo placement | `placement` | `bottom-right`, `bottom-left`, `top-right`, `top-left`, `center` | `bottom-right` |
| Logo width limit | `maxWidthCells` | whole number, 1 to 200 | 24 |
| Logo height limit | `maxHeightCells` | whole number, 1 to 100 | 8 |
| Logo opacity | `opacity` | 0.05 to 1 | 1 |

* **Import into theme** (Alt+I in the dialog) takes a PNG the runtime reads: 8-bit, not interlaced, at most 1 MiB and
  1024 x 1024. Your file is only read. Naming, collisions, Cancel, failed saves and Save As work as for fonts,
  and so does the folder the file dialog starts in; logos and fonts each remember their own.
* The format inherits a logo **as a whole, not key by key**. Without a logo of its own a theme shows the parent's
  logo with the parent's options, and the four options cannot be edited.
* With a logo of its own, an option it does not set is the format's default, never the parent's: *Source* is `Logo
  default`. Importing over an inherited logo therefore writes the options that were in use (those that are not
  defaults) as the theme's own, as one undo step, so that only the picture changes.
* An inherited logo stays in the parent's folder and is never copied into the child. Save As into another directory
  offers to copy the parent, which takes its logo along. To make a child independent of it, import the file.
* F4 on *Logo file* removes the theme's whole logo object, so that the parent's applies again. The format has no way
  to switch an inherited logo off.
* The live preview shows the logo, unsaved too, on the sample's desktop. Apply saved shows it on a small patch of desktop beside the cell palette. Its real size shows
  on an application's desktop.

## Undo and redo

* Every edit is a step: a color, a number, a choice, a font list, the logo, a reset, the id, name or description, a
  parent change. The keys typed in one visit of a field are one step, which ends on Enter, on leaving the field or the
  row, and on a command.
* An invalid entry or a canceled dialog is no step. Undo drops an invalid entry first, and Redo waits until there is
  none.
* The `*` mark compares with the saved file: undoing back to it clears the mark, undoing past a save sets it.
* Save keeps the history. Save as keeps it under the new id, as far back as the parents of those steps exist in the
  new folder. New, Open, *Reload from disk*, closing and *Revert all changes* start a new one: what you discard does not come back.
* Undo and redo never write a file. The live preview follows them; Apply saved keeps showing what is saved.
* The last 256 steps are kept. Imported files that only the history needs are held in memory up to 64 MiB; beyond
  that the oldest steps go.
* An undone value that you save again is written in plain spelling (`2.5`, not the file's earlier `2.50`).

## Contrast

*Validation* measures the color pairs the renderer draws with the theme's own styles, over the theme as edited
(inherited values included). Translucent colors are composited over their surface. Nothing here blocks Save.

| Rule | Minimum | Shown as |
|---|---|---|
| Text: windows, menus, bars, buttons, fields, lists, titles, links, selections, hotkeys, memos, and the cell pairs of editor, outline, table and file views | 4.5:1 | Warning |
| Marks that are not text: focus ring, caret, check mark, window button icons | 3:1 | Note |
| Disabled text, which is low by intent | 1.5:1 | Note |
| Cell content in cyan, green and red: `0x30` (terminal selection), `0x3E` and `0x3F` (editor and table in a cyan window), `0x21`, `0x37` and `0x3A` (selection, table lines and table NULL there), `0x20`, `0x2F`, `0x4F` (custom views); on gray `0x7A` (table NULL) and `0x7F` (selection, table header) | 4.5:1 | Note |

A stock **memo** is text, so its two pairs are warnings. Which pairs those are depends on the theme:

* both `0x30` and `0x2F` read at 4.5:1 in the theme's cell palette: the memo keeps those cell colors,
  and the two rows are *memo text* and *memo selection*;
* otherwise the memo is drawn as an input field, so *fieldText* on *field* and *selectionText* on *selection* are its
  pairs, and `0x30` / `0x2F` are notes for what else draws them.

The runtime also warns about a low selection when it loads a theme. A theme's file is never changed for this.

* A pair the styles do not draw is left out: for example hotkey colors with `hotkeyEmphasis: underline`, or the
  pressed button face with `buttons: outline`.
* One row stands for one foreground and rule, with the worst surface and how many more fail. The raw-cell pairs are
  one row together. The text at the end is the required ratio.
* A row shows the beginning of a finding. Ctrl+L (Edit > Whole validation message) shows all of the selected one,
  wrapped and scrollable, for every kind of finding, also after Enter has moved on to its property.
* Enter on a row selects the foreground. Enter again on the same row steps through the other colors involved.
* For a selected color the right half of the editor lists its pairs, the worst first. Enter there selects the other color.
  In a window without room for the list it shows the worst pair, and the picker has all of them.
* Shift+F1 on a color lists every pair that uses it, passing ones too.
* While a color's text is not valid yet, the figures are those of the last valid value, and a note says so. While
  the theme does not resolve, the last figures stay, marked out of date.

Pairs that are not covered: borders, shadows, scroll bars, progress bars, the indicator's modified mark and other
cell attributes. The check is not a certificate of accessibility.

The built-in themes have these low pairs on purpose:

| Theme | Warnings | Notes |
|---|---|---|
| Modern Light | none | focus ring on panel; 8 raw-cell pairs |
| Modern Dark | none | 10 raw-cell pairs |

## Inheritance

A new theme is a delta: it contains only what you changed, and everything else follows its parent.

* Setting a new override back to the parent's value removes it again, except for fonts: the same font text can
  mean another file, and setting a UI font resets the semibold face, so an own font stays until reset.
* An override that was already in the file stays, also at the parent's value, until you reset it (F4).
* Changing the parent (*Edit > Change parent*) keeps the theme's own values and changes what is inherited. Unsaved
  changes are offered Save / Discard / Cancel first.

## What Save does and does not do

* Built-in themes cannot be overwritten: start from one with New.
* An opened file is changed only after you confirm the first overwrite. *Save as* keeps the original.
* Save refuses a file that changed on disk after it was opened (see [Reload from disk](#reload-from-disk)), and a
  change that would break a theme extending this one. A failed save leaves the old file whole and the theme unsaved.
* Every setting you did not touch is written back as it was, including a number's spelling and whether one font is a
  string or a list. A save without changes does not write at all. A save with changes re-indents the file and cannot
  keep JSON comments; a warning says so beforehand.
* The id of a saved theme is fixed, because other themes may extend it. Use *Save as* for a new id.
* *Save as* never overwrites. It copies the referenced logo and bundled or imported fonts (make sure you may
  redistribute them) and offers to copy a missing parent theme. A different theme with the parent's id in that folder is refused.
  A relative `$schema` editor hint is kept as written and may not point at a schema in the new place.
* New, Open, Reload from disk, Close and Exit ask about unsaved changes, whether by key, menu, mouse or the window's
  close button.

### Reload from disk

*File > Reload from disk* reads the theme's own file again, for example after a text editor or another program changed
it. Parents, fonts and the logo are read again too: a changed parent, or a replaced file under the same name, shows in
the inherited values, under *Validation* and in the live preview.

* With unsaved changes it asks first. **Discard** drops them and reads the file, **Cancel** returns to the editor with
  everything as it was. **Save** writes them first, which is refused when the file changed on disk; use *Save as* to
  keep both versions.
* What was read is the new saved state, and the undo history starts again there. The group, the search and the selected
  property stay.
* A file that is missing or not valid is refused with the reasons, and the theme in the editor stays, with its unsaved
  changes and its undo history.
* A theme that was never saved has no file to reload.

It has no key, and the designer does not watch files. *Preview > Apply saved* and an application's own *Reload current
theme* are something else: they show a saved theme and do not change what the editor holds.

Warnings (low contrast, a system font that is not installed, a typography setting that has no effect) and notes are
listed under *Validation* and do not block saving. The typography findings look at the whole chain of parents and
name the theme that sets each value, for example `typography.pixelGridWidth: 8 (from 'my-brand') is declared without
pixelGridHeight ...; fix: set pixelGridHeight too ...`. Each ends with a fix. A combination that is deliberate, such as
`boldSynthesis: none` with a UI font that has no semibold file, is a note, and so is a value without effect that
comes from a parent, which a child theme cannot clear. Enter on a finding jumps to its property. The rules are the
driver's own loader, so what the designer accepts, an application accepts.

## Live preview (F9)

F9 shows the theme **as it is being edited**, unsaved, beside the editor. The designer keeps its own look: the sample
is a scene of its own with a theme of its own, drawn by the same styled renderer as an application.

* It follows every committed edit: colors, cell palette, metrics, decoration, typography, fonts and logo (imports that
  are not saved yet included), reset, undo, redo, save, revert, a new parent, Open and New.
* It follows the **color picker's candidate** while the picker is open. Cancel returns to the committed state. The
  candidate is no edit: nothing is committed, saved or added to the history.
* It writes no theme, copies no asset, changes no driver theme and is in no theme list.
* The sample is a small application: menu bar with an open menu, settings dialog (label, input, disabled field, check
  and radio items, list, memo with a selection, progress, buttons, scroll bar, indicator), an inactive window with a
  help link and the cell colors, desktop and status line.
* The sample is a **live picture**, not a running application: it takes no mouse and no keys, and its controls do
  nothing. Its focus, selection, open menu, checked and disabled parts are set for it. Hover, a pressed button and the
  caret are not in it; *Apply saved* (Shift+F9) shows them on the designer itself, and TVDemo in an application. The
  preview's window works as any other: move and close it with the mouse, Esc closes it, F6 switches.

The first line above the sample says what is shown:

| Line | Meaning |
|---|---|
| `As saved` | nothing is unsaved |
| `Unsaved state, not the file` | the edits are shown |
| `Candidate: OK sets it, Cancel drops it` | the picker's color is shown |
| `STALE: ...` | the edit is invalid for the reason given; the last valid state is shown |
| `No preview: ...` | there was no valid state yet |

The second line says why the preview is not exactly the theme when that is so (no SDL GPU renderer, a draw that
failed, a theme font file that does not open). Otherwise it is the selected property's hint: what the sample cannot
show of it by itself (hover, a press, the caret, a setting that the theme switches off, or a part for which the window
is too small), or where to look for it. For *Cell grid* it is what the renderer did with the setting: the font's own
grid, the base cell, a check that is still running, a refusal, or the last valid state. Without a hint it shows what the renderer found on that property, else how
many renderer findings there are. When there is a hint and a renderer finding on the property, the first line ends
with `renderer note: Ctrl+T`; the whole text is in Typography details (Ctrl+T) and in the Validation list.

### Preview geometry and typography details

The preview's area is a rectangle of the designer's cells, which is a rectangle of pixels. The sample is laid out in
it in the theme's own cell: the cell font's grid when `cellGrid` is `font` and the font can own the cell, otherwise
the base font's cell. Whole cells only, anchored top-left; the pixels left over at the right and bottom stay empty
(letterbox). So the sample may have more or fewer columns and rows than the area has designer cells. A grid that waits for a TrueType pixel-face check shows the base cell
until the check answers, then the preview lays itself out again. If not one cell fits, the preview says so.
An area of more than 37.7 million pixels (8192 x 4608, more than a whole 8K screen) is refused with its reason, not
scaled down. All previews of a program together may use twice that area; one that does not fit keeps its last picture
and is drawn as soon as another is closed or made smaller. When a new size or font cannot be drawn, the last valid picture stays. A size
that failed is tried again after the size or the typography changes, a font that failed after the typography changes;
reopening the preview tries both.

These are limits on the pictures' own pixels, 4 bytes each: 144 MiB for one preview and 288 MiB for all. They are no
limit on the graphics memory a program uses. Not counted are glyph atlases, buffers, effect and logo textures, the
window's own images, what the graphics driver adds, and a replaced picture that the GPU has not finished with: while
a preview is resized or gets another font, the old and the new picture exist together for a few frames.

**Preview > Typography details** (Ctrl+T) is a read-only list of what the preview renders with: the area in pixels,
the host and preview cells, the preview grid and margins; the cell grid decision (`base`, `applied`, `pending`,
`refused` or `unavailable`) and why; the base cell font; the theme's cell font with its format and pixel fit; the cell
graphics and, under `fontOnly`, how many of the 160 box drawing, block and shade glyphs the font lacks; the UI faces,
their sizes, the semibold kind and bold synthesis; and every fallback. Arrows, PgUp, PgDn, Home and End move; Enter or
Esc closes. Before the renderer has drawn the newest edit, it says so.

Findings only the renderer can know also appear in the **Validation** list as `preview:` entries linked to their
property (Enter goes to it):

| Id | Finding | Kind |
|---|---|---|
| RW01 | A declared pixel grid that a TrueType font could not use (not a valid pixel face) | warning |
| RW02 | `cellGrid: font` refused (warning) or still pending or unavailable (note) | warning / note |
| RW03 | Under `fontOnly`, the graphics the cell font lacks (count and the first one) | note |
| RW04 | A theme font that did not open (the fallback in use) | warning |
| RW05 | Whole-pixel scaling requested but the font's box does not fit the cell once | warning |

They are not edits: the theme does not become unsaved, no undo step is made, nothing of them is written, and they
never block Save. A cause that a theme rule (TW01-TW10) already reports is not repeated by the renderer.

Layout:

* From **120 columns** the preview has its own place at the right. The editor narrows (never below 78 columns) and
  keeps the focus, and the picker opens over the editor, so the sample stays in sight.
* On a **narrower screen** it lies over the editor. The picker and the sample cannot be seen together there.
* **F6** changes between the editor and the preview at every width and brings that window to the front. It opens,
  closes, commits and resets nothing: selection, scrolling, the cursor and what is typed stay. An open menu closes
  first. In a modal dialog (the picker included) F6 is ignored.
* **F9** on an open preview brings it up to date and activates it. **F8** closes it.
* The sample's menu needs 66 columns or about 32 screen rows; the same holds for its inactive window.

It needs the SDL GPU driver with the shader pipeline, and says so without it.

## Apply saved (Shift+F9)

Apply saved shows the **saved** theme on real controls: window controls, menu, buttons, fields, check boxes, radio
buttons, list, group, progress bar, a horizontal scroll bar, a patch of desktop, the cell palette and help text,
and the logo when the theme has one.
Alt+L focuses the list, which shows its vertical bar; Alt+M opens the sample menu. With unsaved changes it asks you
to save or cancel. It is not live: press Shift+F9 again after saving.

The designer copies the saved theme and its parents into a private temporary folder of its own process and asks the
driver to rescan and apply it. No application's themes folder is touched, and other running applications are not
affected. While the preview window is open the whole designer is shown in that theme. Closing the window (or F8)
restores the editor's look, which *Preview > Editor in ...* selects.

## Use the theme in an application

Copy the theme's folder, and the folder of every external theme it extends, into the `themes` folder next to the
application:

```
MyApp(.exe)
themes/
  my-brand/theme.json
  parent/theme.json          only when my-brand extends it
```

Select it with `[sdl] style=my-brand`, with `TSHARPVISION_SDLGPU_STYLE=my-brand`, or at run time through
`IPresentationThemeService`. [Theme deployment](theme-deployment.md) has the MSBuild snippet
and complete examples.
There is no NuGet package for themes and nothing to register.

## The document API

The designer uses `TSharpVision.Drivers.SDL.Themes.StyledThemeDocument`: create or open a document, read and set
colors by key (`colors.accent`, `cellPalette.blue`), validate, save. The typed settings go by key too:

```csharp
StyledThemeProperty radius = document.GetProperty("metrics.controlRadius"); // rules, value, parent's value, state
if (!document.SetProperty("metrics.controlRadius", StyledThemeValue.FromNumber(6), out string? error))
    Console.WriteLine(error); // refused: nothing changed
document.SetProperty("decoration.buttons", StyledThemeValue.FromChoice("bevel"), out _);
document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts(["system:verdana.ttf", "system:arial.ttf"]), out _);
document.ResetProperty("decoration.corners");

string font = document.ImportFont(@"C:\Downloads\Pixel.ttf"); // "Pixel.ttf": read now, copied by Save / SaveAs
document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts([font]), out _);
document.DiscardUnusedImports();                               // forgets imports that neither theme nor history needs

string logo = document.ImportLogo(@"C:\Downloads\Mark.png");
document.SetProperty("assets.logo.path", StyledThemeValue.FromAsset(logo), out _);

document.BeginEdit();                    // one undo step, for example the keystrokes of one field
document.SetColor("colors.accent", "#136A8A");
document.EndEdit();                      // or CancelEdit(): no step
IReadOnlyList<string> changed = document.Undo();

foreach (StyledThemeContrast pair in document.GetContrast() ?? []) // null while the theme does not resolve
    if (pair.Ratio < pair.Minimum)
        Console.WriteLine($"{pair.Usage}: {pair.ForegroundKey} on {pair.BackgroundKey}");
```

A view can show a document's unsaved state in a theme scope of its own, while the rest of the screen keeps the active
theme:

```csharp
var view = new StyledThemePreviewView(bounds, root => root.Insert(new TDeskTop(root.GetExtent())));
view.Theme = document.CreateSnapshot(); // immutable; throws StyledThemeDocumentException while there are errors
window.Insert(view);
// ... view.Problem says when what is shown is not exactly that theme
view.ShutDown();
```

The delegate composes the view's content again when its size changes. The content has its own commands, and
`cmClose` and `cmQuit` are ignored in it. Only the SDL GPU driver draws it.

It is a [preview API](migration-1.5-to-2.0.md#preview-apis): using it raises
`TSVTHEME001`, which you suppress to opt in.

## Not in this version

An eyedropper, named or recent colors, HSL, palette-wide operations, switching an inherited logo off, image formats
other than the runtime's PNG, removing asset files, renaming an id with its dependants, live preview of typing in a
choice or font dialog before its OK, and side-by-side comparison of two themes.
