# TSharpVision Font Designer

A general bitmap-font editor for TSharpVision Font files (`.tvf`), built with TSharpVision on the SDL GPU driver. The
format is specified in [docs/tvf-format.md](../../docs/tvf-format.md). A program reads and writes TVF files with the [package TSharpVision.Graphics](../../docs/tvf-format.md#using-a-tvf-font-from-net).

```shell
dotnet tool install --global TSharpVision.FontDesigner --version 2.0.0-preview.2
svfd [path/to/font.tvf]
```

From the source: `dotnet run --project tools/TSharpVision.FontDesigner -- <arguments>`.

Without a font it starts on **Welcome**: New Font, Import Font, Open TVF and Getting Started. *Help > Getting Started*
has seven short tasks, from drawing an `A` to using the font in a theme. The manual is F1.

A TVF has fixed-cell, 1-bit glyphs with numeric IDs, a Unicode map, and named legacy byte maps. The three numberings
are independent: a glyph ID is not a character, and a legacy code is not Unicode.

## Where things are

| Task | Menu | Key |
|---|---|---|
| Create | File > New | Ctrl+N |
| Import | File > Import Font | F9 |
| Open | File > Open TVF | F3 |
| Save | File > Save, Save As | F2 |
| Export TrueType, RAW, PNG, PSF, BDF | File > Export | |
| Back to Welcome | File > Close font | |
| Edit pixels | select a glyph, Enter | Space paints |
| Map | Map > Add Unicode, Add code | Ctrl+U, Ctrl+L |
| Map a whole known layout | Map > Apply Unicode Mapping Profile | Shift+F8 |
| View by code | Map > View by ID or code | F4 |
| Preview | the two strips below the editor | Alt+U, Alt+B |
| Reference | Tools > Open reference font, Import reference font | F7; F6 goes through the windows |
| Compare and merge | Tools > Compare / Merge | Shift+F7 |
| Czech candidates | Tools > Generate Czech letters | F8 |
| Undo, Redo | Edit > Undo, Redo | Ctrl+Z, Ctrl+Y |

The line above the previews says the next useful step.

## Import

The wizard has four steps and changes nothing before *Finish*. Esc cancels and Back keeps what was entered.

1. **Select source.** The file is read once, read-only.
2. **Interpret.** Candidates with a confidence, a reason and a preview. *Certain* and *Likely* come from a signature.
   *Possible* means that a common raw layout fits the size, which proves nothing. *Manual* is a layout you describe.
3. **Configure and preview.** The atlas, the glyph's source bytes and the coverage follow every change.
4. **Destination.** A new document, or a read-only reference. An import never merges.

| Format | Detection | Creates |
|---|---|---|
| TVF | signature | a copy, as stored |
| Pixel TrueType (outlines on a pixel grid, such as an export) | signature and outlines | the exact bitmaps, glyph IDs from `gidN` names, Unicode, names |
| TrueType, OpenType, the first font of a collection | signature and table directory | bitmaps rasterized at a chosen cell, and the font's own Unicode map |
| PSF1, PSF2 | signature | bitmaps by position, the Unicode table; you give the baseline |
| BDF 2.1, fixed cell | `STARTFONT` | bitmaps, baseline, Unicode, names |
| RAW or PNG with a sidecar `NAME.json` beside it | the sidecar | everything the export held, exactly |
| PNG atlas | signature | a grid you describe (cell, columns, spacing, scale, first cell, how ink is told from paper); no Unicode |
| Raw 1-bit rows | common sizes as *Possible*, or described by you | positions in the map `raw`, no Unicode |

Raw options are width, height, baseline, count, byte offset, glyph-by-glyph or scanline layout, and which bit is at the
left. Every format import lists in its notes what the format could not give, the same report as on the
command line. WOFF and Windows FNT/FON are not read; nothing is searched for inside programs, ROMs or disk images.

## Export

*File > Export* writes the open font in another format; the document, its undo history and its saved state do not
change. Choose a format, then its options (a TrueType family and style, a RAW layout, an atlas with or without
sidecar, and so on; each has a working default), then the file. An existing file is replaced only after you confirm,
and the data file and its sidecar are written together. The summary afterwards says what the format kept and what it
could not. Formats, options and contracts are in [Font interchange formats](../../docs/font-interchange.md); the
TrueType export draws the bitmaps pixel for pixel in SDL3_ttf and FreeType at whole multiples of the cell height.

## Give a raw font its characters

The whole path is: New or Import, check the preview, Shift+F8 for characters, edit, optionally Compare / Merge
(Shift+F7), Save As `.tvf`, then choose the file as `cellFont` or `uiFont` in Theme Designer.

A raw import has positions and no characters. Its bytes look right, and text shows nothing until the Unicode map has
entries. *Map > Apply Unicode Mapping Profile* (Shift+F8) takes them from a text file, in four steps:

1. **Choose a profile:** one of `MappingProfiles/`, or *Browse* for your own file.
2. **Match the source:** a legacy map or the glyph IDs, with samples such as `41 > 21 > glyph 33 (0x21) > U+0041 A`.
   Another cell, count or map has to be confirmed.
3. **Review:** what is added, kept, unresolved in the profile or absent from the font, with the previews.
4. **Apply:** *Finish* is one Undo step. Only the Unicode map changes.

For 128 glyphs of 8x8 in screen-code order: write a profile for that layout (none is supplied), F9 to import the file, Shift+F8, *Browse* for the profile,
check that A is at position 21, review `Hello 0123`, Finish, then Save As.

A size does not tell which character set a font has, so that choice is yours. A profile for a layout of your own is a
small JSON file: see the [format](../../docs/font-mapping-profiles.md).

## Compare and merge

The reference is the source and the edited font the target. They are compared by **Unicode scalar**, by the **code**
of two named maps, or by **glyph ID** (equal IDs do not imply equal characters). Nothing is matched by appearance.

| Operation | Goes through by itself | Waits for a decision |
|---|---|---|
| Copy Missing | a free key in the same cell; an alias of one identical glyph | ambiguous alias, another cell, another map definition, a derived code |
| Replace Selected | a glyph that only this key shows, after a confirmation | shared glyph, occupied ID, another cell |
| Merge Mappings | a free entry with exactly one identical counterpart in the chosen mode | collision, no or several counterparts, another bitmap, another map definition |
| Copy Glyph | a new glyph without mappings, in the same cell | another cell |

Another cell is padded on the baseline only after you choose it, and ink is never cropped or scaled: such a glyph can
only be skipped. Every operation is reviewed with its result, *Apply* waits until all conflicts are resolved, and
each applied merge is one Undo step. Inside Compare / Merge, Undo and Redo reach only the merges made there; close
it to undo earlier edits. The reference and its file never change.

## Glyph construction

The Tools menu makes glyphs from other glyphs and from parameters: *Transform glyphs* (move, mirror, rotate, scale,
resample, shear, align, crop, row edits, thicken, dilate, erode, outline), *Compose glyph* (up to four components from
this font, a reference or pixel art), *Accented letters* (marks from the font's own accents, a reference or
templates), *Graphic glyphs* (box drawing from line topology, block elements, shades, arrows and symbols), *Apply
recipes*, *Complete repertoire* and *Find similar glyphs*. Each shows a preview of every glyph it would change, as
it was, as it would be and the difference, with clipping and what needs a look; *Apply* is one undo step and
*Cancel* changes nothing. Ink is never clipped or a letter shortened without your choice. The editor keeps no record
of how a glyph was made; the command line writes it into a provenance sidecar. See
[Font Designer glyph construction](../../docs/font-glyph-construction.md).

## Command line

```shell
svfd --import outline SomeFont.ttf somefont.tvf --shape 8x16x0 --baseline 13
svfd --import rows    custom.bin   custom.tvf   --shape 12x20x256 --baseline 16
svfd --inspect somefont.tvf
```

The file names are examples: any name works, and only the profile says what a file is. An import never overwrites.

Every editor operation also has a noninteractive command, with text or JSON reports and fixed exit codes:

```shell
svfd --validate font.tvf --require required.txt --json
svfd --map raw.tvf my-layout.tvmap.json mapped.tvf --source map:raw --aliases
svfd --edit mapped.tvf named.tvf --family "My Font" --attribution "Drawn by me"
svfd --merge merged.tvf base.tvf extra.tvf --conflicts keep
svfd --compare base.tvf merged.tvf --json
svfd --batch Samples/Production/production.batch.json     # in this folder of a clone
svfd --export font.tvf ttf font.ttf --family "My Pixels"
svfd --export font.tvf atlas font.png --metadata font.png.json --scale 2
svfd --import atlas font.png back.tvf --metadata font.png.json --strict
svfd --generate font.tvf boxed.tvf --kind box --json
svfd --recipes font.tvf my.recipes.json more.tvf --reference ref=other.tvf --provenance more.json
svfd --complete font.tvf required.txt --plan --reference ref=other.tvf
```

`--coverage`, `--profile` and `--inspect --json` complete the set, and `--help <command>` describes each one. A batch
manifest runs a whole production (import, map, edit, merge, validate, save) reproducibly, writes nothing unless every
step succeeds, and can write a provenance sidecar beside each font. The [command-line reference](../../docs/font-designer-cli.md)
covers syntax, exit codes, repertoire files, the manifest and the report formats. The
[Samples/Production](Samples/Production) folder is a complete synthetic example, and
[Samples/Interop](Samples/Interop) exports the sample font in every format and reads each back, and
[Samples/Construction](Samples/Construction) completes an incomplete synthetic font with references, recipes,
transforms, accents and generators, and demonstrates each refusal.

## Structure

| Folder | Holds | May depend on |
|---|---|---|
| `Import/` | source snapshot, detectors, importers, registry and bounded job runner | TVF, SDL_ttf |
| `Mapping/` | profile model, strict loader, discovery, mapping proposal | Editing, TVF |
| `MappingProfiles/` | the profiles, as data files | |
| `Editing/` | immutable edits, session and history, comparison, merge plan, multi-font merge, diff, coverage, provenance | TVF |
| `Glyphs/` | glyph construction: bitmap primitives, transforms, composition, accents, generators, recipes, completion, similarity | Editing, TVF |
| `Cli/` | commands, batch manifest and runner, staged outputs, JSON reports; no SDL, no views | Editing, Mapping, Import, Glyphs |
| `Wizard/` | the four steps of an import and of a mapping, each over one draft | Import, Mapping, views |
| `Dialogs/`, `Views/` | the workspace, Compare, review | Editing |

* **A new format** is an `IFontDetector` (cheap, no changes, candidates with confidence and reason) and an
  `IFontImporter` (source and settings to a font of its own), both registered in `ImportRegistry.CreateDefault`. The
  wizard knows only the option sets.
* **Threads:** detection and every edit run on the UI thread. Imports run on workers, at most three at once, and
  outline conversions one at a time. A worker only returns a result and posts `Cmd.PreviewReady`; it never sees the
  session.
* **A mapping** is a pure plan too: `MappingProposal.Result` returns one font. A new character set is a new data
  file, never a branch in the engine or the wizard.
* **A merge** is a pure plan. `MergePlan.Apply` returns one font, which `FontSession.Apply` records as one step.

## Sample and rights

`Samples/tsharpvision-sample.tvf` is original art under the repository's MIT license. Its source is the `.txt` beside
it. The fonts of `Samples/Production` and `Samples/Construction` are synthetic and have the same license. Extracting a
font from a ROM or a program gives no right to distribute it: check the license of a font before you share it.

Tests: `tests/TSharpVision.FontDesigner.Tests`, and the Font Designer tests in `tests/TSharpVision.Drivers.SDL.Tests`.
