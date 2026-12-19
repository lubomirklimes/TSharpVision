# TSharpVision Font Designer (experimental)

A general bitmap-font editor for TSharpVision Font files (`.tvf`), built with TSharpVision on the SDL GPU driver. The
format is specified in [docs/tvf-format.md](../../docs/tvf-format.md). The tool is not packaged.

```shell
dotnet run --project tools/TSharpVision.FontDesigner -- [path/to/font.tvf]
```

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
| TrueType, OpenType, the first font of a collection | signature and table directory | bitmaps and the font's own Unicode map |
| Raw 1-bit rows | common sizes as *Possible*, or described by you | positions in the map `raw`, no Unicode |

Raw options are width, height, baseline, count, byte offset, glyph-by-glyph or scanline layout, and which bit is at the
left. PSF, BDF, WOFF, PNG and Windows FNT/FON are not read. Nothing is searched for inside programs, ROMs or disk
images, and there is no TTF or OTF export.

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

For 128 glyphs of 8x8 in screen-code order: F9 to import the file, Shift+F8, the standard or international screen-code
profile, check that A is at position 21, review `Hello 0123`, Finish, then Save As.

A size cannot tell a standard from an international set, so that choice is yours. The international profile leaves
two disputed positions unmapped. The [format](../../docs/font-mapping-profiles.md) is documented, and
[MappingProfiles/README.md](MappingProfiles/README.md) has the sources of every built-in table.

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

## Command line

```shell
TSharpVision.FontDesigner --import outline SomeFont.ttf somefont.tvf --shape 8x16x0 --baseline 13
TSharpVision.FontDesigner --import rows    custom.bin   custom.tvf   --shape 12x20x256 --baseline 16
TSharpVision.FontDesigner --inspect somefont.tvf
```

The file names are examples: any name works, and only the profile says what a file is. An import never overwrites.

### Compatibility profiles

Specialized layouts of the first version. Their IDs and results are unchanged on the command line. The wizard lists
them only after *Also offer compatibility profiles* in step 1.

| Profile | Expects | Creates |
|---|---|---|
| `atari8` | 1024 bytes: 128 glyphs of 8x8 in screen-code order | map `atari-screen`, 80-FF inverse |
| `capek21` | 1024 bytes: 128 glyphs of 8x8, encoding unknown | map `raw` |
| `tos6x6`, `tos8x8`, `tos8x16` | 1536, 2048, 4096 bytes of extracted `glyph_rows` | map `atari-st` |
| `gemform` | a fixed-pitch GEM `original_form`, with the measures from its metadata | map `atari-st` |

No bitmap import creates a Unicode or ATASCII map: the files do not say what the pictures mean. Proportional GEM
fonts and `FONT_HEAD` files are not read.

## Structure

| Folder | Holds | May depend on |
|---|---|---|
| `Import/` | source snapshot, detectors, importers, registry and bounded job runner | TVF, SDL_ttf |
| `Mapping/` | profile model, strict loader, discovery, mapping proposal | Editing, TVF |
| `MappingProfiles/` | the profiles, as data files | |
| `Editing/` | immutable edits, session and history, comparison, merge plan | TVF |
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

### Note for a later tutorial

The actions have stable command names and numbers in `Cmd.cs`, and each screen has its own help context in
`HelpTopics.cs`. A tutorial can target these without reading labels:

| Screen | Help context | Commands |
|---|---|---|
| Welcome | `GettingStarted` | `New`, `Import`, `Open`, `GettingStarted` |
| Import steps | `ImportSource`, `ImportInterpret`, `ImportConfigure`, `ImportDestination` | `WizardBrowse`, `WizardBack`, `WizardNext` |
| Workspace | `Workspace`, `Grid`, `Pixels`, `Mappings`, `Preview` | `AddUnicode`, `AddCode`, `Save`, `Reference`, `Compare` |
| Mapping steps | `MapProfile`, `MapSource`, `MapReview`, `MapApply` | `ApplyProfile`, `WizardBrowse`, `WizardBack`, `WizardNext` |
| Compare | `Compare` | `MergeMissing`, `MergeReplace`, `MergeMappings`, `MergeCopyGlyph`, `CompareMaps`, `CompareShow` |
| Review | `MergeReview` | `ReviewAllAlike`, `cmOK`, `cmCancel` |

There is no tutorial engine, presenter or automation API.

## Sample and rights

`Samples/tsharpvision-sample.tvf` is original art under the repository's MIT license. Its source is the `.txt` beside
it. Extracting a font from a ROM or a program gives no right to distribute it: keep such imports out of this
repository and of packages.

Tests: `tests/TSharpVision.FontDesigner.Tests`, and the `FontDesignerE8d4` captures in
`tests/TSharpVision.Drivers.SDL.Tests`.
