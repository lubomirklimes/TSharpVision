# Font Designer command line

The [Font Designer](../tools/TSharpVision.FontDesigner/README.md) is an editor, and every operation it uses on a font
is also a noninteractive command: import, export, inspect, validate, coverage, mapping profiles, metadata and
structure, merge and compare, and a batch manifest that chains them. One operation has no command: adding a single
legacy code (Ctrl+L in the editor). The interchange formats (pixel TrueType, RAW,
PNG atlas, PSF, BDF) are described in [Font interchange formats](font-interchange.md). A command never opens a window and never starts SDL. The commands
work on [TVF v1](tvf-format.md) files and [mapping profiles](font-mapping-profiles.md); they do not change either
format.

```shell
svfd                     # the editor
svfd font.tvf            # the editor, with a font
svfd --help [command]    # this reference, short
svfd --version           # the name and version
```

`--help` right after a command, or wherever an option may stand, shows that command's help (`--export font.tvf
--help`); as the value of an option it is only a value (`--family --help` names the family `--help`). A lone `--` ends
the options: every argument after it is a file or other positional argument, even one that starts with `--`
(`--inspect -- --odd.tvf`). Messages and reports use invariant formatting whatever the system's language: numbers
never take a local minus sign or digits.

Install it with `dotnet tool install --global TSharpVision.FontDesigner --version 2.0.0-preview.1`; see
[Command-line tools](tools.md#theme-designer-and-font-designer). In a clone of the repository,
`dotnet run --project tools/TSharpVision.FontDesigner -- <arguments>` runs it from the source.

## Conventions

| | |
|---|---|
| Standard output | What the command found or did, as text. With `--json` only one JSON report, and nothing else. Redirected to a file or a pipe it is UTF-8. |
| Standard error | Messages, warnings (`warning: ...`) and, for a batch with `--timings`, step times. |
| `--report FILE` | The same JSON report in a file, with or without `--json`. |
| Relative paths | From the working directory; in a batch manifest, from the manifest's folder. |
| Outputs | Never an input of the same command, compared after resolving `.`, `..`, case where the file system ignores it, and symbolic links. Inputs include mapping profiles a profile `extends`, the built-in profile library, repertoires, sidecars and the manifest. An existing file is replaced only with `--overwrite`. A font output must end in `.tvf`; an export output must not. A report file is checked with the outputs, so a report that could not be written stops the fonts too. |
| Writing | See [Output safety](#output-safety). |
| Determinism | The same inputs and options give the same bytes: no times, user names, machine names or absolute paths are written unless a path was given that way. |

### Exit codes

| Code | Meaning | Examples |
|---:|---|---|
| 0 | Done | A font written, a report produced, warnings only |
| 1 | An input or the operation failed | Missing, unreadable or invalid file, unsupported TVF version, invalid profile or repertoire, output exists, an edit that would crop ink |
| 2 | Malformed command or manifest | Unknown command or option, missing argument, invalid manifest, unsupported manifest version |
| 3 | Valid inputs that do not satisfy the request | Required characters missing, `--strict` warnings, a mapping or merge conflict under the fail policy, a profile that does not fit the font, an incompatible cell, `--fail-on-difference` with differences |

With `--json` a failed command still prints its report, with `status` `failed`, `usage-error` or `check-failed`, unless
the command line itself could not be understood: then the usage goes to standard error and standard output is empty.
A batch manifest that cannot be read or is malformed still gives a report (`invalid-manifest`, exit 2) when one was
asked for.

## Commands

### `--import`

```shell
svfd --import <profile> <input> <output.tvf> [--shape WxHxCOUNT] [--baseline N]
svfd --import <format> <input> <output.tvf> [options] [--strict] [--overwrite] [--json] [--report FILE]
```

In the first form `rows` reads raw row bytes, and `outline` rasterizes a TrueType or OpenType font. `rows` creates no
Unicode entries: apply a mapping profile with [`--map`](#--map) afterwards. The compatibility profiles that the import
dialog offers have fixed measures and do not take `--shape`, except the scanline form. This form never overwrites a file.

The second form reads an interchange format and reports a [conversion](font-interchange.md#what-a-conversion-report-says):

| Format | Options |
|---|---|
| `pixel-ttf` | none: a TrueType font on a pixel grid, such as a `ttf` export |
| `raw` | `--metadata FILE`, or `--cell WxH` with `--count N`, `--layout rows\|scanline`, `--bit-order msb\|lsb`, `--pad byte\|word`, `--offset N`, `--baseline N` |
| `atlas` | `--metadata FILE`, or `--cell WxH` with `--count N`, `--columns N`, `--origin X,Y`, `--spacing N`, `--scale N`, `--ink auto\|dark\|light\|alpha`, `--threshold 1-255`, `--baseline N` |
| `psf` | `--baseline N` (PSF1 and PSF2) |
| `bdf` | none |

An option that does not apply to the format is a usage error (exit 2). `--strict` refuses (exit 3) an import that
would lose or leave anything unresolved, such as raw rows without a sidecar. The report's `result` holds `format`,
`font`, `statistics` and `conversion`; each `lost`, `unsupported` or `unresolved` item is also a warning.

### `--export`

```shell
svfd --export <font.tvf> <format> <output> [options] [--strict] [--overwrite] [--json] [--report FILE]
```

Writes the font in `ttf`, `raw`, `atlas`, `specimen`, `psf1`, `psf2` or `bdf`; the TVF file is not changed. The
options of each format are in [Font interchange formats](font-interchange.md) and in `--help export`. `--metadata FILE`
(RAW and atlas) writes the sidecar with the data, and both are outputs. The report's `result` holds `format`, `output`,
`metadata`, `order` (RAW and images) and `conversion`. A conversion that would lose something is written and reported
as warnings; with `--strict` it is refused with exit 3, and one the format cannot represent at all (more glyphs than
the format holds, PSF1 wider than 8 pixels, a slot with no glyph under `--missing fail`) is refused with exit 1.

```shell
svfd --export font.tvf ttf font.ttf --family "My Pixels"
svfd --export font.tvf raw font.bin --metadata font.bin.json
svfd --import raw font.bin back.tvf --metadata font.bin.json --strict
```

### `--inspect`

```shell
svfd --inspect <font.tvf>
svfd --inspect <font.tvf> [--json] [--mappings] [--report FILE]
```

The first form prints a short text. With `--json` the report holds the cell, metadata, legacy maps and
mapping statistics (glyphs, blank glyphs, Unicode entries, mapped glyphs, aliases, unmapped and unreachable glyphs);
`--mappings` adds every Unicode entry, every alias group (several characters on one glyph) and every legacy map entry.

### `--validate`

```shell
svfd --validate <font.tvf> [--require <repertoire.txt>] [--strict] [--json] [--report FILE]
```

Reads the file with the strict TVF reader, as the editor and the runtime do, and needs no window or GPU. The error
codes tell the outcomes apart:

| `errors[].code` | Exit | Meaning |
|---|---:|---|
| `missing` | 1 | The file does not exist |
| `unreadable` | 1 | The file cannot be read |
| `not-tvf` | 1 | The file does not start with the TVF signature |
| `unsupported-version` | 1 | A TVF version this build does not read |
| `invalid` | 1 | Structure, CRC, cell, glyph data, references, map integrity or limits |

A valid font may still have warnings: `no-unicode`, `unreachable-glyphs` (in neither the Unicode map nor a legacy map),
`blank-mapped` (a character that is not white space shows a blank glyph), `control-scalars`, `noncharacters` and
`noncanonical-encoding` (saving would write other bytes). `--strict` turns warnings into exit 3. `--require` adds a
coverage check.

### `--coverage` and repertoire files

```shell
svfd --coverage <font.tvf> <repertoire.txt> [--json] [--report FILE]
```

A repertoire file is UTF-8 text (a BOM is allowed, at most 1 MiB). Each line holds tokens separated by white space;
`#` starts a comment.

```text
# Basic Latin capitals and digits
U+0041-U+005A
U+0030..U+0039
U+00B7 U+2219
blank: U+0020 U+00A0
chars: ÁÉÍÓ
```

| Token | Meaning |
|---|---|
| `U+XXXX` | One Unicode scalar, 1 to 6 hex digits |
| `U+XXXX-U+YYYY`, `U+XXXX..U+YYYY` | An inclusive range; surrogates inside a range are skipped |
| `chars: text` | Every character after the colon; white space is ignored and `#` is a character here |
| `blank: U+XXXX ...` | Required, and expected without ink |

A scalar listed twice counts once and is reported in `duplicatesInRepertoire`. A surrogate, a control character in
`chars:`, a token of another form or an unknown directive is an error with its line number (exit 1).

Each required scalar is in one state:

| State | Meaning |
|---|---|
| `covered` | Mapped to a glyph with ink, or to a blank glyph where blank is expected (white space or `blank:`) |
| `missing` | Not in the Unicode map |
| `blank-glyph` | Mapped to a glyph without ink where ink is expected |
| `unexpected-ink` | Expected blank, mapped to a glyph with ink |
| `replacement` | Mapped to the glyph of U+FFFD |

Coverage is structural: it says that a character reaches a glyph of the expected kind, not that the glyph looks right.
Visual acceptance stays a person's work. Exit 3 when anything is not covered.

### `--profile`

```shell
svfd --profile <profile> [--json] [--report FILE]
```

Loads a mapping profile with the strict reader, including `extends` and `transform`, and summarizes it: slots, mapped
positions, aliases, blank, unresolved, control, inverse and reserved positions, and scalars that several codes claim
(`sharedScalars`). A profile argument with a path separator or a `.json` ending is a file; anything else is the ID of
a built-in profile (`printable-ascii`, `cp852`).

### `--map`

```shell
svfd --map <font.tvf> <profile> (<output.tvf> | --dry-run) [options]
```

Applies a mapping profile as the editor's mapping wizard does. Only the Unicode map changes: bitmaps, glyph IDs, legacy
maps and metadata stay as they are.

| Option | Effect |
|---|---|
| `--source glyphs\|map:NAME` | Where profile positions are looked up; by default what the profile declares |
| `--conflicts fail` | Default. A key that already shows another glyph stops the command (exit 3) |
| `--conflicts keep` | Keep the font's entry and report it under `kept` |
| `--conflicts replace` | Repoint the key to the profile's glyph. Several glyphs claiming one key still stop it |
| `--aliases` | Also the profile's optional aliases |
| `--control-pictures` | Also the optional pictures of control codes |
| `--suspects` | Also glyphs whose ink the profile does not expect (blank where ink is expected, or the reverse) |
| `--allow-mismatch` | Go on when the cell, glyph count or legacy map is not what the profile expects; the report lists the mismatches |
| `--dry-run` | Report what would happen; write nothing |
| `--details` | List positions the profile does not describe, instead of only counting them |

The report counts every state of the proposal (conflict, collision, suspect, unresolved, missing, not described,
add, optional, unchanged, control, excluded) and lists `blocking`, `kept`, `applied` and `attention` items, each with
its code, position, scalar, glyph and the profile rule (file, entry and line) it comes from.

### `--edit`

```shell
svfd --edit <font.tvf> <output.tvf> [options]
```

| Option | Effect |
|---|---|
| `--family T`, `--description T`, `--source T`, `--attribution T` | Descriptive metadata |
| `--baseline N` | Rows above the baseline. In the same cell no pixel moves |
| `--cell WxH` | A new cell. Glyphs are padded on the baseline; a cell that would crop ink is refused (exit 1) |
| `--remove-map NAME` | Remove a legacy map (repeatable) |
| `--add-map NAME[:inverse]` | Add an empty legacy map, optionally with codes 80-FF derived by inversion (repeatable) |
| `--inverse NAME:on\|off` | Switch the inversion of a map (repeatable) |

The changes run in this order: metadata, cell and baseline, removed maps, added maps, inversion. Values are checked
by the same rules as the editor's dialogs and the TVF writer. TVF v1 stores family, description, source and
attribution; it has no author or version field, so the command line offers none.

### `--merge`

```shell
svfd --merge <output.tvf> <first.tvf> <next.tvf>... [--conflicts fail|keep] [--allow-padding] [--overwrite]
```

Merges each next font into the result of the ones before it, as Compare / Merge's *Copy Missing* by Unicode does, and
then carries their legacy maps.

* The first font's glyphs, IDs, Unicode entries and legacy map entries never change; its maps only gain codes they
  lack.
* A character the target lacks is added. If another name of the same source glyph already reaches an identical glyph
  in the target, the character becomes an alias of that glyph instead of a copy.
* A character that both fonts have with the same bitmap is reused, not copied.
* New glyphs get IDs after the last; the report's `placements` list where each source glyph went (`copied`, `reused`
  or `alias`).
* Legacy maps are carried code by code: a new map is added, an existing map gains its missing codes.

| Conflict kind | Meaning |
|---|---|
| `unicode-collision` | Both fonts map a character to other bitmaps |
| `legacy-collision` | Both fonts have a code in the same-named map with other bitmaps |
| `legacy-map-policy` | A map's codes 80-FF are derived by inversion in one font and not the other |
| `ambiguous-alias` | A source glyph's names would point at different target glyphs |
| `incompatible-cell` | Another cell or baseline, without `--allow-padding` |
| `crop` | Padding would not hold a glyph's ink (the error code is `incompatible-cell`) |

`--conflicts fail`, the default, stops at the first source with conflicts, exit 3, and writes nothing. `keep` leaves
the earlier font's entry and lists the conflict. Another cell or baseline is merged only with `--allow-padding`, which
pads on the baseline; ink is never cropped or scaled, so a glyph that does not fit stops the merge (exit 3).

### `--compare`

```shell
svfd --compare <first.tvf> <second.tvf> [--json] [--details] [--fail-on-difference] [--report FILE]
```

Compares cell and baseline, metadata, counts, the Unicode map by scalar, each legacy map by code within the
same-named map, and, separately and without character meaning, glyphs by ID.

| State | Meaning |
|---|---|
| `same` | The key shows the same bitmap in both fonts |
| `same-bitmap-other-id` | Same bitmap, another glyph ID: only the numbering or the mapping differs |
| `changed` | The key shows another bitmap |
| `added` | Only in the second font |
| `removed` | Only in the first font |

Bitmaps are never matched by appearance across keys, so a moved glyph is reported where it was and where it is. A
font of another cell is compared after the merge's lossless alignment on the baseline. `--details` also lists the keys
that are the same. Exit 3 with `--fail-on-difference` when the fonts are not identical.

### Glyph construction

These commands change glyphs and mappings, never the TVF format. Each takes the font and an output `.tvf` (or
`--dry-run`, which reports and writes nothing), refuses to overwrite without `--overwrite`, and with
`--provenance FILE.json` also writes the provenance sidecar of the output. The operations, their policies and the
recipe format are described in [Font Designer glyph construction](font-glyph-construction.md).

```shell
svfd --transform <font.tvf> <out.tvf> --glyphs SEL --op STEP [--op STEP]... [--overflow reject|clip] [--cell-pad L,T,R,B]
svfd --compose <font.tvf> <out.tvf> --target CHAR --component SPEC... [--reference NAME=FONT.tvf]... [--on-existing fail|skip|replace] [--alternative] [--overflow reject|clip]
svfd --generate <font.tvf> <out.tvf> --kind box|blocks|shades|symbols|accents [--chars SEL] [--on-existing skip|fail|replace] [kind options]
svfd --recipes <font.tvf> <recipes.json> <out.tvf> [--reference NAME=FONT.tvf]... [--only ID]... [--keep-going]
svfd --complete <font.tvf> <repertoire.txt> (<out.tvf> | --plan) [--reference NAME=FONT.tvf]... [--recipes FILE] [--alias A=B]... [--select SEL] [--accept-unsafe] [--require-complete]
svfd --similar <font.tvf> <glyph> [--in other.tvf] [--shift N] [--top N]
```

* `--transform` applies steps to each selected glyph; ink that would leave the cell is refused (exit 3) unless
  `--overflow clip`, and the lost pixels are reported. `--cell-pad` is the only way here to change the cell.
* `--compose` builds one glyph from components and maps it to `--target`; a mapped target is a `mapping-conflict`
  (exit 3) unless `--on-existing replace` or `--alternative`.
* `--generate` draws a family for the font's cell. Box drawing: `--geometry-from FONT`, `--line ROW,COL`,
  `--thickness ROWS,COLS`, `--gap N`, `--heavy N`. Shades: `--tile ART` (with one character in `--chars`),
  `--phase X,Y`, `--allow-seam`. Symbols: `--margin`, `--stroke`, `--head`. Accents: `--chars czech-slovak` or
  `chars:TEXT`, `--room reject|shift|elide`, `--reference NAME=FONT --mark-font NAME`, `--gap-above N`,
  `--allow-touch`; a letter that cannot be made stops the command (exit 3, nothing written, alternatives listed)
  unless `--skip-refused`, and one that changed its letter needs `--accept-unsafe`.
* `--recipes` runs a recipe file all or nothing; `--keep-going` writes what could be made and exits 3.
* `--complete --plan` classifies each required character and changes nothing; with an output it applies the safe
  proposals, and `--require-complete` exits 3 and writes nothing if characters are still missing.
* `--similar` only reports: no mapping is ever made from similarity.

Error codes of these commands: `missing-source`, `invalid-recipe`, `cyclic-recipe` (exit 1), and `clipping`,
`mapping-conflict`, `incompatible-geometry`, `no-room`, `unsupported` (exit 3). A malformed step, selection or
component is exit 2 before any file is read.

## Batch manifests

```shell
svfd --batch <manifest.json> [--overwrite] [--json] [--report FILE] [--timings]
```

A batch runs ordered steps on named documents held in memory. It stops at the first step that fails, and writes
nothing until every step has succeeded; then all outputs are checked and written together. There is no scripting: a
manifest names operations and their options, and cannot start a program, load code or read anything but the files it
names.

```json
{
  "$schema": "optional, ignored",
  "format": "tsharpvision-font-batch",
  "version": 1,
  "overwrite": false,
  "report": "out/report.json",
  "steps": [
    { "op": "import", "name": "base", "input": "base.bin", "profile": "rows", "shape": "8x8x40", "baseline": 7 },
    { "op": "map", "font": "base", "profile": "base-layout.tvmap.json", "source": "map:raw", "aliases": true, "confidence": "declared" },
    { "op": "edit", "font": "base", "family": "Synthetic Production" },
    { "op": "open", "name": "accents", "input": "accents.tvf" },
    { "op": "merge", "into": "base", "from": ["accents"], "name": "merged", "conflicts": "keep" },
    { "op": "validate", "font": "merged", "require": "required.txt" },
    { "op": "save", "font": "merged", "output": "out/merged.tvf", "provenance": "out/merged.provenance.json" }
  ]
}
```

The complete sample is in [tools/TSharpVision.FontDesigner/Samples/Production](../tools/TSharpVision.FontDesigner/Samples/Production):
every input there is synthetic.

### Top level

| Property | Required | Meaning |
|---|---|---|
| `format` | yes | `"tsharpvision-font-batch"` |
| `version` | yes | `1`. Another version is refused with exit 2 |
| `steps` | yes | 1 to 1000 steps, run in order |
| `overwrite` | no | `true` allows replacing existing outputs, as `--overwrite` does |
| `report` | no | A file for the JSON report, relative to the manifest; written also when the batch fails |
| `$schema` | no | Ignored |

The manifest is read strictly before any step runs: UTF-8, at most 1 MiB and 16 levels deep, no duplicate or unknown
properties, values of the right type. A document is named with 1 to 40 characters `a-z`, `0-9`, `-`, `_` and `.`,
starting with a letter or digit. A name must be defined before it is used and cannot be defined twice, a merge cannot
take its target as a source, and no output path may be named twice. Any of these is exit 2.

### Steps

| `op` | Properties | Does |
|---|---|---|
| `open` | `name`, `input` | Reads a TVF file |
| `import` | `name`, `input`, `profile`, `shape`?, `baseline`? | Imports as `--import <profile>` does |
| `import` | `name`, `input`, `format`, and the format's options by their JSON names (below) | Imports as `--import <format>` does |
| `export` | `font`, `format`, `output` (not `.tvf`), and the format's options by their JSON names | Stages an export as `--export` does; `metadata` adds the sidecar as an output |
| `map` | `font`, `profile`, `source`?, `conflicts`? (`fail`, `keep`, `replace`), `aliases`?, `controlPictures`?, `suspects`?, `allowMismatch`?, `confidence`? | Applies a mapping profile as `--map` does |
| `edit` | `font`, `family`?, `description`?, `source`?, `attribution`?, `baseline`?, `cell`?, `removeMaps`?, `addMaps`?, `inverse`? (object of map name to `true`/`false`) | Edits as `--edit` does; text may hold line breaks |
| `merge` | `into`, `from` (list), `name`?, `conflicts`? (`fail`, `keep`), `allowPadding`? | Merges as `--merge` does. Without `name` the result replaces `into`; with it, `into` stays as it was |
| `validate` | `font`, `strict`?, `require`?, `onFailure`? (`fail`, `report`) | Writes the document, reads it back strictly, reports warnings and coverage |
| `coverage` | `font`, `repertoire`, `onFailure`? (`fail`, `report`) | Coverage as `--coverage` does |
| `compare` | `first`, `second`, `onDifference`? (`report`, `fail`) | Compares two documents |
| `save` | `font`, `output` (`.tvf`), `provenance`? (`.json`) | Stages a TVF file and an optional provenance sidecar |
| `transform` | `font`, `glyphs`, `steps` (list), `overflow`?, `cellPad`? (`"L,T,R,B"`) | As `--transform` |
| `compose` | `font`, `target`, `components` (list), `references`? (document names), `overflow`?, `onExisting`?, `alternative`? | As `--compose` |
| `generate` | `font`, `kind`, `chars`?, `onExisting`?, `geometryFrom`? (a document), `line`?, `thickness`?, `gap`?, `heavy`?, `tile`?, `phase`?, `allowSeam`?, `margin`?, `stroke`?, `head`?, `room`?, `gapAbove`?, `allowTouch`?, `references`?, `markFont`?, `acceptUnsafe`?, `onFailure`? | As `--generate`; with `onFailure` `report` refused accented letters are warnings |
| `recipes` | `font`, `recipes` (a file), `references`?, `only`?, `keepGoing`? | As `--recipes`; the file is listed as an input. A refused recipe stops the batch (exit 3); with `keepGoing` it is a warning, the step is `reported` and the batch goes on |
| `complete` | `font`, `repertoire` (a file), `references`?, `recipes`?, `aliases`? (object), `select`?, `acceptUnsafe`?, `room`?, `useReferences`?, `useAccents`?, `useGenerators`?, `plan`?, `onFailure`? | As `--complete`; incomplete is a check |
| `similar` | `font`, `glyph`, `in`?, `shift`?, `top`? | As `--similar`, report only |

References in construction steps are documents opened earlier in the manifest; a document cannot be its own
reference. Each construction step records how every glyph it made was made, and a later `save` with `provenance`
writes it. The sample in [Samples/Construction](../tools/TSharpVision.FontDesigner/Samples/Construction) builds a
font from an incomplete synthetic one, and its `failures` folder shows each refusal.

A check (`validate`, `coverage`, `compare`, `complete`) that finds a problem stops the batch with exit 3 when its policy is
`fail`, the default for `validate` and `coverage`; with `report`, the default for `compare`, the step's status is
`reported`, a warning is added and the batch goes on.

Interchange options in a manifest use these names: `metadata`, `order`, `repertoire`, `missing`, `layout`,
`bitOrder`, `pad`, `offset`, `cell`, `count`, `columns`, `origin`, `spacing`, `margin`, `scale`, `ink`, `paper`,
`threshold`, `baseline`, `family`, `style`, `version`, `postScriptName`, `uniqueId`, `unitsPerPixel`, `notdef`, and
the switches `dropUnmapped`, `fillCount`, `noUnicodeTable`, `strict` (`true` or `false`); numbers may be JSON numbers.
An import step with `format` cannot also have `profile`, `shape` or a property of another format.

```json
{ "op": "export", "font": "merged", "format": "atlas", "output": "out/merged.png", "metadata": "out/merged.png.json", "scale": 2 },
{ "op": "import", "name": "back", "input": "out/merged.png", "format": "atlas", "metadata": "out/merged.png.json", "strict": true },
{ "op": "compare", "first": "merged", "second": "back", "onDifference": "fail" }
```

A batch cannot read a file that an earlier step of the same batch writes: outputs are written only when the whole
batch has succeeded. Export in one manifest and read back in a second, as the sample in
[Samples/Interop](../tools/TSharpVision.FontDesigner/Samples/Interop) does.

`confidence` is a label of up to 32 characters `a-z`, `0-9` and `-`, chosen by the person who writes the manifest,
such as `verified`, `inferred` or `declared`. The tool does not interpret it: it records it in the provenance of each
Unicode entry that the step applies.

### Outputs and failure

* Paths in a manifest are relative to the manifest's folder, never to the working directory.
* An output that exists is replaced only with `--overwrite` or `"overwrite": true`; an input is never an output.
* When a step fails, the batch stops, the report lists every step run so far with its status and the error, and
  standard output (without `--json`) ends with `nothing was written`. No output of an earlier step is written.
* When all steps succeed, each font is read back by the strict reader, and every output is written as described in
  [Output safety](#output-safety).
* `--timings` writes `timing: step N op X ms` to standard error. Reports never hold times, so they stay comparable.

## Reports

Every report has one envelope:

```json
{
  "format": "tsharpvision-fontdesigner-report",
  "version": 1,
  "operation": "merge",
  "status": "ok",
  "exitCode": 0,
  "inputs": [ { "role": "font", "path": "base.tvf", "bytes": 1241, "sha256": "..." } ],
  "outputs": [ { "role": "font", "path": "merged.tvf", "bytes": 1472, "sha256": "...", "crc32": "C7096156" } ],
  "warnings": [ { "code": "unicode-collision", "message": "..." } ],
  "errors": [],
  "result": { }
}
```

`status` is `ok`, `check-failed`, `failed` or `usage-error`, matching `exitCode`. Paths are written as given, with
`/` as separator. Scalars are written `U+0041`, legacy codes as two hex digits. The `result` depends on the operation:

| Operation | `result` holds |
|---|---|
| `inspect` | `font` (cell, metadata, legacy maps), `statistics`, with `--mappings` also `mappings` |
| `validate` | `valid`, `formatVersion`, `font`, `statistics`, with `--require` also `coverage`; warnings are in the envelope |
| `coverage` | `statistics` and `coverage`: counts per state, `complete`, `problems` (scalar, state, glyph) |
| `profile` | `profile`: id, name, source, completeness, counts, `sharedScalars` |
| `map` | `profile`, `address`, `mismatches`, `counts`, `blocking`, `kept`, `applied`, `attention`, `notDescribed` |
| `edit` | `before` and `after` summaries, `pixelsChanged` |
| `merge` | `conflictPolicy`, `allowPadding`, `target`, `sources` (counts and `placements`), `conflicts`, `result` |
| `compare` | `identical`, `metrics`, `metadata`, `counts`, `unicode`, `legacyMaps`, `byId` (counts per state and `differences`) |
| `import` (format) | `format`, `font`, `statistics`, `conversion` |
| `export` | `format`, `output`, `metadata`, `order`, `conversion` (`direction`, `format`, `lossless`, `items` of `category`, `code`, `message`) |
| `transform`, `compose`, `generate`, `recipes`, `complete` | `dryRun`, `before`, `after`, `changed` (id, pixelsChanged, clipped, construction), `added` (id, scalars, construction), `mappings`, `findings`; `generate --kind accents` adds `proposals`, `recipes` adds `recipes` (id, status), `complete` adds `plan` and `coverage` |
| `complete --plan` | `plan`: counts per class and `items` (scalar, source, selectedByDefault, detail) |
| `similar` | `glyph`, `shiftRadius`, `matches` (id, scalar, identical, hamming, iou, shiftX, shiftY, shiftedHamming) |
| `batch` | `manifest`, `manifestVersion`, `stepsTotal`, `stepsRun`, `steps` (index, op, status, detail), `documents` |

Reports are deterministic: the same inputs give the same bytes.

## Provenance sidecar

TVF v1 has no field for where a glyph or a mapping came from, and this release does not change the format. A batch
`save` step can write that information beside the font instead:

```json
{
  "format": "tsharpvision-font-provenance",
  "version": 1,
  "font": { "path": "out/merged.tvf", "sha256": "...", "family": "Synthetic Production", "glyphs": 47, "unicodeEntries": 45 },
  "glyphs": [ { "id": 40, "origin": "imported", "input": "accents", "sourceId": 0, "operation": "open accents.tvf; merge into base" } ],
  "unicode": [ { "scalar": "U+0041", "glyph": 0, "origin": "profile", "input": "synthetic-base", "operation": "map",
                 "rule": "synthetic-base entries[0], line 12", "confidence": "declared" } ]
}
```

| Field | Values |
|---|---|
| glyph `origin` | `original` (opened from a TVF file), `imported`, `modified` (changed by an edit or a transform), `generated` (drawn from parameters), `constructed` (composed, accented or made by a recipe), `unknown` |
| Unicode `origin` | `original`, `profile`, `alias`, `merged`, `constructed`, `unknown` |
| `construction` | For a constructed glyph: `kind`, `algorithm`, `recipe`, `parameters`, `sources` (font, glyph, scalar); see [glyph construction](font-glyph-construction.md#provenance) |
| `rule` | The mapping profile rule: profile ID, entry and line |
| `confidence` | The manifest's label, when the step had one |

The sidecar names the font's SHA-256: if the font is changed by other means, the sidecar no longer describes it. The
runtime and the editor never read it.

## Output safety

A command or a batch collects every output in memory, checks all of them, and only then writes:

1. Every path is resolved to its full form; `.` and `..` are removed and symbolic links of the file and its folders are
   followed. An output that is an input (by either form) or that is named twice, including sidecars and the report, is
   refused before anything is written.
2. An existing output is refused unless `--overwrite` is given.
3. Each file is written to a hidden temporary file in its own folder.
4. Each temporary file is then moved into place. A file it replaces is first moved aside to a hidden backup beside it.
5. If any move fails, every file already placed is put back: replaced files are restored from their backups, new files
   are removed, folders the command created for its outputs are removed again when they are empty, and the command
   fails with `write-failed`, saying how many files were restored. On success the backups are deleted.

Hard links: an output that is another name (a hard link) of an input is not recognised as that input. It cannot change
the input either: an output is never written into an existing file. Its bytes go to a new temporary file, and the old
name is moved aside and replaced by that file, so the input keeps its content and only the link between the two names
ends. Without `--overwrite` such an output is refused as an existing file.

What this does not cover: a crash or power loss during step 4 can leave a temporary or backup file (named
`.NAME.GUID.tmp` or `.NAME.GUID.bak`) beside the output; each temporary file is flushed to disk before the moves, but
the moves themselves are not, so after a power loss the folder can show either state; and the set of files is not
replaced as one atomic file-system operation, so another program can see some new files and some old ones for a
moment.

## Not in this version

* Automatic mapping by appearance: `--similar` only suggests.
* Outline (vector) construction, proportional fonts and Unicode shaping.
* Provenance or confidence inside the TVF file, author and version metadata: these need a new TVF version.
* Proportional fonts, kerning, and the editor reading provenance sidecars.
* OpenType (CFF) and WOFF export; see [Font interchange formats](font-interchange.md#not-in-this-version).
